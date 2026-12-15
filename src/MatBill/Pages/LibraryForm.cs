using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatBill.Controls;
using MatBill.Core.Business;
using MatBill.Core.Models;
using MatBill.Dialogs;

namespace MatBill.Pages;

/// <summary>
/// Creates or edits a library in tabs: Allgemein (name and kind) and Verbindung (the folder, the share with its account, the folder of a cloud library, or
/// MatBill with the sign-in of this computer in the browser – no key copied by hand). Only the fields of the chosen kind show.
/// </summary>
public sealed class LibraryForm : UserControl
{
    private readonly PageFrame _frame = new(T("Neue Bibliothek", "New library"));
    private readonly FormFields _fields = new();
    private readonly TabControl _tabs = new();
    private readonly TabItem _generalTab = new() { Header = T("Allgemein", "General") };
    private readonly TabItem _connectionTab = new() { Header = T("Verbindung", "Connection") };
    private readonly TextBox _name = new();
    private readonly ChoiceCards _kind = new(T("Art", "Kind"), [
        new CardChoice("cloud", "cloud", "MatCloud", T("Ein Ordner auf diesem Computer, den die MatCloud auf all deinen Geräten gleich hält – auch offline.", "A folder on this computer that MatCloud keeps the same on all your devices – also offline.")),
        new CardChoice("folder", "hard-drive", T("Ordner", "Folder"), T("Ein Ordner auf diesem Computer oder einem Laufwerk, nur hier.", "A folder on this computer or a drive, only here.")),
        new CardChoice("share", "network", T("Netzwerkfreigabe", "Network share"), T("Eine Freigabe auf der NAS (SMB) – mehrere Computer öffnen sie zugleich.", "A share on the NAS (SMB) – several computers open it at the same time.")),
        new CardChoice("matbill", "server", "MatBill", T("Die Rechnungen deines MatBill-Servers – MatBill Desktop arbeitet über dessen API.", "The invoices of your MatBill server – MatBill Desktop works through its API.")),
    ]);
    private readonly StackPanel _folderPart = new();
    private readonly StackPanel _sharePart = new();
    private readonly StackPanel _matBillPart = new();
    private readonly TextBox _folder = new();
    private readonly MatDesktop.MatFormField _folderField;
    private readonly TextBox _share = new() { Watermark = T(@"\\nas\buero  oder  smb://nas/buero", @"\\nas\office  or  smb://nas/office") };
    private readonly TextBox _userName = new();
    private readonly TextBox _password = new() { PasswordChar = '●' };
    private readonly TextBox _serverUrl = new() { Watermark = "https://bill.example.com" };
    private readonly Button _signIn = Ui.Button("globe", T("Im Browser anmelden", "Sign in in the browser"), "MatButton.Primary");
    private readonly Button _openInMatBill = Ui.Button("external", T("In MatBill öffnen", "Open in MatBill"));
    private readonly Border _codeCard = new() { IsVisible = false };
    private readonly TextBlock _code = new() { FontSize = MatTokens.Type.Fs2xl, FontWeight = FontWeight.SemiBold, LetterSpacing = 3 };
    private readonly TextBlock _account = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _save = Ui.Button("save", T("Speichern", "Save"), "MatButton.Primary");
    private readonly Button _back = Ui.Button("back", T("Zurück", "Back"));
    private readonly Button _delete = Ui.Button("trash", T("Entfernen", "Remove"), "MatButton.Danger");
    private string _accountName = "";
    private string? _token;
    private Guid? _id;
    private CancellationTokenSource? _signingIn;

    public LibraryForm()
    {
        foreach (var (box, name) in new (Control, string)[] { (_name, "Name"), (_folder, T("Ordner", "Folder")), (_share, T("Freigabe", "Share")), (_userName, T("Benutzername", "User name")), (_password, T("Passwort", "Password")), (_serverUrl, T("Adresse", "Address")), (_code, T("Code für die Anmeldung", "Sign-in code")) })
        {
            AutomationProperties.SetName(box, name);
        }

        _kind.SelectionChanged += (_, _) => ShowKind();
        var browse = Ui.Button("folder-open", T("Durchsuchen …", "Browse …"));
        browse.Margin = new Thickness(8, 0, 0, 0);
        browse.Click += async (_, _) =>
        {
            if (await FolderPicker.PickAsync(this, T("Ordner der Bibliothek wählen", "Choose the folder of the library"), _folder.Text) is { } folder)
            {
                _folder.Text = folder;
                if (string.IsNullOrWhiteSpace(_name.Text))
                {
                    _name.Text = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                }
            }
        };

        _generalTab.Content = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                _fields.Add(nameof(LibraryInput.Name), "Name", _name, T("So heißt die Bibliothek in dieser App, z. B. „Büro“.", "The name of the library in this app, e.g. “Office”."), _generalTab),
                _fields.Add(nameof(LibraryInput.Kind), T("Art", "Kind"), _kind, tab: _generalTab),
            },
        };

        _folderField = _fields.Add(nameof(LibraryInput.FolderPath), T("Ordner", "Folder"), new DockPanel { Children = { Ui.Docked(browse, Dock.Right), _folder } },
            FolderHint, _connectionTab);
        _folderPart.Children.Add(_folderField);
        _sharePart.Children.Add(_fields.Add(nameof(LibraryInput.ShareAddress), T("Freigabe", "Share"), _share,
            T("Jeder Computer mit derselben Freigabe sieht dieselbe Bibliothek. Eine Datenbank liegt dort nicht – nur lesbare Dateien.", "Every computer with the same share sees the same library. There is no database there – only readable files."), _connectionTab));
        _sharePart.Children.Add(FormFields.Pair(
            _fields.Add(nameof(LibraryInput.UserName), T("Benutzername", "User name"), _userName, T("Leer: die Anmeldung von Windows bzw. macOS.", "Empty: the sign-in of Windows or macOS."), _connectionTab),
            _fields.Add(nameof(LibraryInput.Password), T("Passwort", "Password"), _password, T("Bleibt auf diesem Computer (verschlüsselt), nie in der Cloud.", "Stays on this computer (encrypted), never in the cloud."), _connectionTab)));
        var codeHint = new TextBlock { Text = T("Bestätige diesen Code im Browser. Die App verbindet sich, sobald du dort „Erlauben“ gewählt hast.", "Confirm this code in the browser. The app connects as soon as you have chosen “Allow” there."), TextWrapping = TextWrapping.Wrap }
            .Themed("MatText.Muted");
        var cancelSignIn = Ui.Button("x", T("Abbrechen", "Cancel"));
        cancelSignIn.Click += (_, _) => _signingIn?.Cancel();
        _code.Use(TextBlock.ForegroundProperty, "Mat.AccentText");
        _code.Use(TextBlock.FontFamilyProperty, "Mat.Mono");
        _codeCard.Child = new StackPanel { Spacing = 8, Children = { Ui.Text(T("Dein Code", "Your code"), "MatText.Muted"), _code, codeHint, new ActionBar { Children = { cancelSignIn } } } };
        _codeCard.Themed("MatCard");
        _codeCard.Margin = new Thickness(0, 8, 0, 8);
        _signIn.Click += async (_, _) => await SignInAsync();
        _openInMatBill.Margin = new Thickness(8, 0, 0, 0);
        _openInMatBill.IsEnabled = false;
        _openInMatBill.Click += (_, _) =>
        {
            if (LibraryService.WebUrl(_serverUrl.Text ?? "") is { } url)
            {
                Ui.OpenExternal(url);
            }
        };
        _serverUrl.TextChanged += (_, _) => _openInMatBill.IsEnabled = LibraryService.WebUrl(_serverUrl.Text ?? "") is not null;
        _account.Themed("MatText.Muted");
        _account.Margin = new Thickness(12, 0, 0, 0);
        _matBillPart.Children.Add(_fields.Add(nameof(LibraryInput.ServerUrl), T("Adresse von MatBill", "Address of MatBill"), _serverUrl, tab: _connectionTab));
        _matBillPart.Children.Add(_fields.Add(nameof(LibraryInput.ApiKey), T("Anmeldung", "Sign-in"),
            new DockPanel { Children = { Ui.Docked(_signIn, Dock.Left), Ui.Docked(_openInMatBill, Dock.Left), _account } },
            T("Die App öffnet MatBill im Browser; dort erlaubst du diesen Computer (als Administrator). Er bekommt einen eigenen Schlüssel, der verschlüsselt auf diesem Computer bleibt, nie in der Cloud. " +
            "In MatBill unter Einstellungen › API trennst du ihn wieder.",
                "The app opens MatBill in the browser; there you allow this computer (as an administrator). It gets a key of its own that stays encrypted on this computer, never in the cloud. " +
                "You disconnect it again in MatBill under Settings › API."), _connectionTab));
        _matBillPart.Children.Add(_codeCard);
        _connectionTab.Content = new StackPanel { Spacing = 4, Children = { _folderPart, _sharePart, _matBillPart } };

        _tabs.Items.Add(_generalTab);
        _tabs.Items.Add(_connectionTab);
        _save.IsDefault = true;
        _save.Click += async (_, _) => await SaveAsync();
        _back.Click += (_, _) => Ui.MainOf(this)?.GoBack();
        _delete.Click += async (_, _) =>
        {
            if (_id is { } id && LibraryService.Find(id) is { } library && await ConfirmDeleteAsync(this, library))
            {
                try
                {
                    LibraryService.Delete(id);
                    Closed?.Invoke(null);
                }
                catch (BusinessException exception)
                {
                    _frame.Message.Show(exception.Message, InfoSeverity.Error);
                }
            }
        };
        DetachedFromVisualTree += (_, _) => _signingIn?.Cancel();
        _frame.Body = PageFrame.FormBody(_tabs, 820);
        _frame.SetFooter(PageFrame.FormActions(_save, _back, _delete));
        Content = _frame;
    }

    /// <summary>Called with the saved library (null after removing it).</summary>
    public Action<Library?>? Closed { get; set; }

    internal TextBox NameBox => _name;

    internal TextBox FolderBox => _folder;

    internal ChoiceCards KindCards => _kind;

    internal TabControl Tabs => _tabs;

    internal Button SaveButton => _save;

    internal TextBox ServerUrlBox => _serverUrl;

    internal Button SignInButton => _signIn;

    internal Button OpenInMatBillButton => _openInMatBill;

    internal Border CodeCard => _codeCard;

    internal TextBlock CodeText => _code;

    internal TextBlock AccountText => _account;

    private static string FolderHint => T("Hier legt MatBill lesbare Ordner an: Rechnungen, Angebote, Ausgaben, Kunden, Artikel – und .thixbill für das Änderungsprotokoll.",
        "Here MatBill creates readable folders: invoices, quotes, expenses, customers, products – and .thixbill for the change log.");

    public static string IconOf(LibraryKind kind) => kind switch
    {
        LibraryKind.NetworkShare => "network",
        LibraryKind.MatBill => "server",
        LibraryKind.Cloud => "cloud",
        _ => "hard-drive",
    };

    public static string KindName(LibraryKind kind) => kind switch
    {
        LibraryKind.NetworkShare => T("Netzwerkfreigabe", "Network share"),
        LibraryKind.MatBill => "MatBill",
        LibraryKind.Cloud => "MatCloud",
        _ => T("Ordner", "Folder"),
    };

    internal static Task<bool> ConfirmDeleteAsync(Control owner, Library library) => ConfirmDialog.AskAsync(Ui.WindowOf(owner), F("„{0}“ entfernen?", "Remove “{0}”?", library.Name),
        T("Diese App vergisst die Bibliothek auf diesem Computer (mit der Cloud auf allen). Rechnungen, PDFs und Belege bleiben, wo sie sind – du kannst sie jederzeit wieder als Bibliothek anlegen.",
            "This app forgets the library on this computer (with the cloud on all of them). Invoices, PDFs and receipts stay where they are – you can add them as a library again at any time."),
        T("Entfernen", "Remove"), isDestructive: true);

    public void Load(Guid? id)
    {
        _signingIn?.Cancel();
        _id = id;
        _token = null;
        _fields.Clear();
        _frame.Message.Hide();
        var library = id is { } known ? LibraryService.Find(known) : null;
        _frame.TitleText.Text = library is null ? T("Neue Bibliothek", "New library") : F("Bibliothek „{0}“", "Library “{0}”", library.Name);
        _frame.Subtitle = library is null ? "" : $"{KindName(library.Kind)} · {library.Address}";
        _name.Text = library?.Name ?? "";
        _kind.SelectedKey = library?.Kind switch
        {
            LibraryKind.NetworkShare => "share",
            LibraryKind.MatBill => "matbill",
            LibraryKind.Folder => "folder",
            LibraryKind.Cloud => "cloud",
            _ => CloudSyncService.IsConnected ? "cloud" : "folder",
        };
        _kind.IsEnabled = library is null;
        _folder.Text = library?.FolderPath ?? "";
        _folder.IsEnabled = library is not { Kind: LibraryKind.Cloud };
        _share.Text = library?.ShareAddress ?? "";
        _userName.Text = library?.UserName ?? "";
        _password.Text = "";
        _password.Watermark = library?.HasSecret == true && library.Kind == LibraryKind.NetworkShare ? T("gespeichert – leer lassen, um es zu behalten", "saved – leave empty to keep it") : "";
        _serverUrl.Text = library?.ServerUrl ?? "";
        _accountName = library?.AccountName ?? "";
        var signedIn = library is { HasSecret: true, Kind: LibraryKind.MatBill };
        _account.Text = signedIn ? (_accountName.Length > 0 ? F("Angemeldet als „{0}“.", "Signed in as “{0}”.", _accountName) : T("Angemeldet.", "Signed in.")) : T("Noch nicht angemeldet.", "Not signed in yet.");
        SetSignInLabel(signedIn ? T("Neu anmelden", "Sign in again") : T("Im Browser anmelden", "Sign in in the browser"));
        _delete.IsVisible = library is not null;
        _save.IsEnabled = _delete.IsEnabled = !AccessPolicy.IsConfigurationLocked;
        if (AccessPolicy.IsConfigurationLocked)
        {
            _frame.Message.Show(T("Von deiner Organisation festgelegt: Bibliotheken können nicht geändert werden (Richtlinie LockConfiguration).", "Set by your organization: libraries cannot be changed (policy LockConfiguration)."), InfoSeverity.Info);
        }

        _tabs.SelectedIndex = 0;
        ShowKind();
    }

    private LibraryKind Kind => _kind.SelectedKey switch
    {
        "share" => LibraryKind.NetworkShare,
        "matbill" => LibraryKind.MatBill,
        "cloud" => LibraryKind.Cloud,
        _ => LibraryKind.Folder,
    };

    private void ShowKind()
    {
        _folderPart.IsVisible = Kind is LibraryKind.Folder or LibraryKind.Cloud;
        _sharePart.IsVisible = Kind == LibraryKind.NetworkShare;
        _matBillPart.IsVisible = Kind == LibraryKind.MatBill;
        _folderField.Hint = Kind == LibraryKind.Cloud
            ? T("Leer: Dokumente/MatBill/<Name>. Hier liegt die lesbare Kopie; die MatCloud gleicht sie mit deinen anderen Geräten ab.", "Empty: Documents/MatBill/<name>. The readable copy lives here; MatCloud syncs it with your other devices.")
            : FolderHint;
        if (Kind == LibraryKind.Cloud && !CloudSyncService.IsConnected)
        {
            _frame.Message.Show(T("Für eine Cloud-Bibliothek verbinde MatBill zuerst mit der MatCloud (Einstellungen › MatCloud).", "For a cloud library, first connect MatBill to MatCloud (Settings › MatCloud)."), InfoSeverity.Warning);
        }
        else if (Kind == LibraryKind.MatBill && !AccessPolicy.IsLibraryKindAllowed(LibraryKind.MatBill))
        {
            _frame.Message.Show(T("Von deiner Organisation festgelegt: Bibliotheken in MatBill sind ausgeschaltet (Richtlinie DisableMatBill).", "Set by your organization: libraries in MatBill are turned off (policy DisableMatBill)."), InfoSeverity.Warning);
        }
        else
        {
            _frame.Message.Hide();
        }
    }

    private void SetSignInLabel(string text)
    {
        _signIn.Content = new IconLabel { Icon = "globe", Text = text };
        AutomationProperties.SetName(_signIn, text);
    }

    /// <summary>
    /// The sign-in of this computer: MatBill answers a code, the browser opens MatBill's page to allow it, MatBill asks until the person said yes and then
    /// checks the key it got (the app API answers with it).
    /// </summary>
    private async Task SignInAsync()
    {
        if (_signingIn is not null)
        {
            return;
        }

        _fields.Clear();
        _frame.Message.Hide();
        _signingIn = new CancellationTokenSource();
        _signIn.IsEnabled = false;
        var serverUrl = (_serverUrl.Text ?? "").Trim();
        try
        {
            var start = await LibraryService.StartMatBillSignInAsync(serverUrl, _signingIn.Token);
            _code.Text = start.UserCode;
            _codeCard.IsVisible = true;
            Ui.OpenExternal(start.VerificationUrl);
            var token = await LibraryService.WaitForMatBillSignInAsync(serverUrl, start, _signingIn.Token);
            var info = await LibraryService.CheckMatBillAsync(serverUrl, token.Token, _signingIn.Token);
            _token = token.Token;
            _accountName = info.Client;
            _account.Text = F("Angemeldet bei {0} {1} als „{2}“", "Signed in to {0} {1} as “{2}”", info.Server, info.Version, info.Client) + (string.IsNullOrWhiteSpace(token.AccountName) ? "." : F(", erlaubt von {0}.", ", allowed by {0}.", token.AccountName));
            SetSignInLabel(T("Neu anmelden", "Sign in again"));
            if (string.IsNullOrWhiteSpace(_name.Text))
            {
                _name.Text = "MatBill";
            }

            _frame.Message.Show(T("Angemeldet. Speichere die Bibliothek, um sie zu öffnen.", "Signed in. Save the library to open it."), InfoSeverity.Success);
        }
        catch (OperationCanceledException)
        {
            _frame.Message.Show(T("Die Anmeldung wurde abgebrochen.", "The sign-in was cancelled."), InfoSeverity.Info);
        }
        catch (BusinessException exception)
        {
            if (!_fields.ShowError(exception.Field, exception.Message))
            {
                _frame.Message.Show(exception.Message, InfoSeverity.Error);
            }
        }
        finally
        {
            _codeCard.IsVisible = false;
            _signIn.IsEnabled = true;
            _signingIn.Dispose();
            _signingIn = null;
        }
    }

    private async Task SaveAsync()
    {
        _fields.Clear();
        _frame.Message.Hide();
        var input = new LibraryInput
        {
            Id = _id,
            Name = (_name.Text ?? "").Trim(),
            Kind = Kind,
            FolderPath = (_folder.Text ?? "").Trim(),
            ShareAddress = (_share.Text ?? "").Trim(),
            UserName = (_userName.Text ?? "").Trim(),
            Password = string.IsNullOrEmpty(_password.Text) ? null : _password.Text,
            ServerUrl = (_serverUrl.Text ?? "").Trim(),
            ApiKey = Kind == LibraryKind.MatBill ? _token : null,
            AccountName = _accountName,
        };
        Library? library = null;
        if (!await PageActions.RunAsync(_frame.Message, () =>
            {
                library = LibraryService.Save(input);
                return Task.CompletedTask;
            }, fields: _fields) || library is null)
        {
            return;
        }

        _password.Text = "";
        _token = null;
        if (_id is null || LibraryService.Current?.Id == library.Id)
        {
            if (Ui.MainOf(this) is { } window)
            {
                await window.OpenLibraryAsync(library.Id);
            }
            else
            {
                await LibraryService.OpenAsync(library.Id);
            }
        }

        Closed?.Invoke(library);
    }
}
