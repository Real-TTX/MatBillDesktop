using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatBill.Controls;
using MatBill.Domain.Billing;
using MatBill.Core.Business;
using MatBill.Core.Infrastructure;
using MatBill.Core.Models;
using MatBill.Dialogs;

namespace MatBill.Pages;

/// <summary>
/// The company of the library (Firma.json, the same on every computer): tabs Firma, Bank und Steuer, Papier (logo, colour, layout, a sample invoice drawn as
/// the PDF), Nummernkreise (with a preview of the next number), Texte, Kategorien. A MatBill library shows MatBill's company read only.
/// </summary>
public sealed class CompanyPage : UserControl
{
    public const string PaperTab = "paper";

    private readonly PageFrame _frame = new(T("Firma", "Company"), T("Wer die Dokumente schreibt. Die Firmendaten liegen in der Bibliothek (Firma.json) – jeder Computer nutzt dieselben.", "Who writes the documents. The company data lives in the library (Firma.json) – every computer uses the same."));
    private readonly FormFields _fields = new();
    private readonly TabControl _tabs = new();
    private readonly TabItem _companyTab = new() { Header = T("Firma", "Company") };
    private readonly TabItem _bankTab = new() { Header = T("Bank und Steuer", "Bank and tax") };
    private readonly TabItem _paperTab = new() { Header = T("Papier", "Paper") };
    private readonly TabItem _numbersTab = new() { Header = T("Nummernkreise", "Number ranges") };
    private readonly TabItem _textsTab = new() { Header = T("Texte", "Texts") };
    private readonly TabItem _categoriesTab = new() { Header = T("Kategorien", "Categories") };
    private readonly Dictionary<string, TextBox> _boxes = [];
    private readonly ToggleSwitch _smallBusiness = new() { OnContent = "", OffContent = "" };
    private readonly ToggleSwitch _zugferd = new() { OnContent = "", OffContent = "" };
    private readonly ComboBox _position = new() { MinWidth = 180, ItemsSource = new[] { T("Links", "Left"), T("Mitte", "Center"), T("Rechts", "Right") } };
    private readonly ComboBox _logoSize = new() { MinWidth = 180, ItemsSource = new[] { T("Klein", "Small"), T("Mittel", "Medium"), T("Groß", "Large") } };
    private readonly ComboBox _design = new() { MinWidth = 180, ItemsSource = new[] { T("Klassisch", "Classic"), T("Linien", "Lines"), T("Akzent", "Accent") } };
    private readonly TextBlock _logoText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _chooseLogo = Ui.Button("image", T("Logo wählen …", "Choose logo …"));
    private readonly Button _removeLogo = Ui.Button("x", T("Logo entfernen", "Remove logo"));
    private readonly PaperView _sample = new() { PageWidth = 520 };
    private readonly TextBlock _numberPreview = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _save = Ui.Button("save", T("Speichern", "Save"), "MatButton.Primary");
    private readonly Button _preview = Ui.Button("eye", T("Vorschau aktualisieren", "Refresh preview"));
    private Company _company = new();

    public CompanyPage()
    {
        _companyTab.Content = Body(
            Pair("Name", nameof(Company.Name), T("Name der Firma", "Company name"), "NameLine2", T("Zweite Zeile", "Second line"), T("z. B. der Name der Inhaberin unter dem Firmennamen.", "e.g. the owner’s name below the company name.")),
            Single(nameof(Company.Manager), T("Inhaber / Geschäftsführer", "Owner / managing director"), T("Eine Zeile der Fußzeile, z. B. „Inhaberin: Erika Mustermann“.", "A line of the footer, e.g. “Inhaberin: Erika Mustermann”."), _companyTab),
            Single(nameof(Company.Street), T("Straße und Hausnummer", "Street and number"), null, _companyTab),
            Pair(nameof(Company.PostalCode), nameof(Company.PostalCode), T("PLZ", "Postal code"), nameof(Company.City), T("Ort", "City"), null),
            Single(nameof(Company.Country), T("Land", "Country"), null, _companyTab),
            Pair(nameof(Company.Email), nameof(Company.Email), T("E-Mail", "Email"), nameof(Company.Phone), T("Telefon", "Phone"), null),
            Single(nameof(Company.Website), "Website", null, _companyTab));
        _bankTab.Content = Body(
            FormFields.Section("Bank", isFirst: true),
            Pair(nameof(Company.BankName), nameof(Company.BankName), "Bank", nameof(Company.AccountHolder), T("Kontoinhaber", "Account holder"), T("Leer: der Name der Firma.", "Empty: the company name.")),
            Pair(nameof(Company.Iban), nameof(Company.Iban), "IBAN", nameof(Company.Bic), "BIC", null),
            FormFields.Section(T("Steuer", "Tax")),
            Pair(nameof(Company.TaxNumber), nameof(Company.TaxNumber), T("Steuernummer", "Tax number"), nameof(Company.VatId), T("USt-IdNr.", "VAT ID"), T("Eine Rechnung braucht eins von beiden.", "An invoice needs one of the two.")),
            Single(nameof(Company.Register), T("Handelsregister", "Commercial register"), T("z. B. „Amtsgericht München, HRB 12345“.", "e.g. “Amtsgericht München, HRB 12345”."), _bankTab),
            FormFields.SwitchRow(T("Kleinunternehmer (§ 19 UStG)", "Small business (§ 19 UStG)"), T("Keine Umsatzsteuer auf den Dokumenten; sie nennen den Grund.", "No VAT on the documents; they state the reason."), _smallBusiness),
            Single(nameof(Company.SmallBusinessNote), T("Hinweis für Kleinunternehmer", "Small business note"), null, _bankTab),
            Single(nameof(Company.DefaultTaxRate), T("Steuersatz für neue Positionen (%)", "Tax rate for new line items (%)"), null, _bankTab),
            FormFields.SwitchRow(T("E-Rechnung im PDF (ZUGFeRD)", "E-invoice in the PDF (ZUGFeRD)"), T("Jede ausgestellte Rechnung ist ein PDF/A-3 mit den strukturierten Daten (EN 16931) darin.", "Every issued invoice is a PDF/A-3 with the structured data (EN 16931) inside."), _zugferd, isLast: true));

        _chooseLogo.Click += async (_, _) =>
        {
            var files = await FilePicker.OpenAsync(this, T("Logo wählen", "Choose logo"), T("Bilder", "Images"), CompanyService.LogoExtensions, allowMultiple: false);
            if (files.Count == 1 && await PageActions.RunAsync(_frame.Message, async () => _company = await CompanyService.SetLogoAsync(files[0]), T("Das Logo ist gespeichert.", "The logo is saved.")))
            {
                ShowLogo();
                await ShowSampleAsync();
            }
        };
        _removeLogo.Click += async (_, _) =>
        {
            if (await PageActions.RunAsync(_frame.Message, async () => _company = await CompanyService.SetLogoAsync(null), T("Das Logo ist entfernt – der Name steht im Kopf.", "The logo is removed – the name is in the header.")))
            {
                ShowLogo();
                await ShowSampleAsync();
            }
        };
        _logoText.Themed("MatText.Muted");
        _preview.Click += async (_, _) => await ShowSampleAsync();
        foreach (var (control, name) in new (Control, string)[] { (_position, T("Position des Logos", "Logo position")), (_logoSize, T("Größe des Logos", "Logo size")), (_design, T("Gestaltung", "Design")), (_smallBusiness, T("Kleinunternehmer", "Small business")), (_zugferd, "ZUGFeRD") })
        {
            AutomationProperties.SetName(control, name);
        }

        var paperSettings = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                FormFields.Section("Logo", isFirst: true),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _chooseLogo, _removeLogo } },
                _logoText,
                _fields.Add(nameof(Company.LogoPosition), "Position", _position, tab: _paperTab),
                _fields.Add(nameof(Company.LogoSize), T("Größe", "Size"), _logoSize, tab: _paperTab),
                FormFields.Section(T("Gestaltung", "Design")),
                _fields.Add(nameof(Company.Design), T("Stil", "Style"), _design, tab: _paperTab),
                Single(nameof(Company.AccentColor), T("Farbe", "Color"), T("Überschriften und Summe, z. B. #1E3A8A.", "Headings and total, e.g. #1E3A8A."), _paperTab),
                Single(nameof(Company.Signature), T("Gruß in Handschrift", "Handwritten greeting"), T("Unter dem Schlusstext, z. B. „Danke!“; leer: keiner.", "Below the closing text, e.g. “Danke!”; empty: none."), _paperTab),
                new ActionBar { Margin = new Thickness(0, 8, 0, 0), Children = { _preview } },
            },
        };
        var settingsScroll = new ScrollViewer { Content = paperSettings, Padding = new Thickness(0, 0, 16, 0), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        _paperTab.Content = new Grid { ColumnDefinitions = new ColumnDefinitions("380,16,*"), Children = { settingsScroll, Ui.Cell(_sample, 0, 2) } };

        _numberPreview.Themed("MatText.Muted");
        _numbersTab.Content = Body(
            Single(nameof(Company.InvoiceNumberPattern), T("Rechnungen", "Invoices"), T("{YYYY} Jahr, {YY} zweistellig, {MM} Monat, {NNNN} Zähler – mit Jahr beginnt er jedes Jahr bei 1.", "{YYYY} year, {YY} two digits, {MM} month, {NNNN} counter – with a year it starts at 1 every year."), _numbersTab),
            Single(nameof(Company.QuoteNumberPattern), T("Angebote", "Quotes"), null, _numbersTab),
            Single(nameof(Company.CustomerNumberPattern), T("Kunden", "Customers"), null, _numbersTab),
            _numberPreview,
            FormFields.Section(T("Fristen", "Deadlines")),
            Pair(nameof(Company.PaymentTermDays), nameof(Company.PaymentTermDays), T("Zahlungsziel (Tage)", "Payment terms (days)"), nameof(Company.QuoteValidityDays), T("Angebote gültig (Tage)", "Quotes valid for (days)"), null));
        foreach (var key in new[] { nameof(Company.InvoiceNumberPattern), nameof(Company.QuoteNumberPattern), nameof(Company.CustomerNumberPattern) })
        {
            _boxes[key].TextChanged += (_, _) => ShowNumberPreview();
        }

        _textsTab.Content = Body(
            FormFields.Section(T("Rechnungen", "Invoices"), isFirst: true),
            Multi(nameof(Company.InvoiceIntroText), T("Einleitung", "Introduction"), null),
            Multi(nameof(Company.InvoiceTerms), T("Zahlungsbedingungen", "Terms of payment"), T("{Days} = Tage des Zahlungsziels, {DueDate} = Fälligkeit.", "{Days} = days of the payment terms, {DueDate} = due date.")),
            Multi(nameof(Company.InvoiceClosingText), T("Schlusstext", "Closing text"), null),
            FormFields.Section(T("Angebote", "Quotes")),
            Multi(nameof(Company.QuoteIntroText), T("Einleitung", "Introduction"), null),
            Multi(nameof(Company.QuoteTerms), T("Bedingungen", "Terms"), T("{ValidUntil} = Gültig bis.", "{ValidUntil} = valid until.")),
            Multi(nameof(Company.QuoteClosingText), T("Schlusstext", "Closing text"), null));
        _categoriesTab.Content = Body(Multi(nameof(Company.ExpenseCategories), T("Kategorien der Ausgaben", "Expense categories"), T("Eine je Zeile.", "One per line.")));

        foreach (var tab in new[] { _companyTab, _bankTab, _paperTab, _numbersTab, _textsTab, _categoriesTab })
        {
            _tabs.Items.Add(tab);
        }

        _tabs.SelectionChanged += async (_, _) =>
        {
            if (_tabs.SelectedItem == _paperTab && _sample.PageCount == 0)
            {
                await ShowSampleAsync();
            }
        };
        _save.IsDefault = true;
        _save.Click += async (_, _) => await SaveAsync();
        _frame.Body = _tabs;
        _frame.SetFooter(new ActionBar { Children = { _save } });
        Content = _frame;
        Ui.WhileShown(this, () => { }, () => { }, Load);
    }

    internal TextBox Box(string key) => _boxes[key];

    internal Button SaveButton => _save;

    internal TabControl Tabs => _tabs;

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    public void SelectTab(string tab) => _tabs.SelectedItem = tab == PaperTab ? _paperTab : _companyTab;

    public void Load()
    {
        _fields.Clear();
        _company = CompanyService.Get();
        foreach (var (key, box) in _boxes)
        {
            box.Text = Value(key);
        }

        _smallBusiness.IsChecked = _company.SmallBusiness;
        _zugferd.IsChecked = _company.ZugferdPdf;
        _position.SelectedIndex = (int)_company.LogoPosition;
        _logoSize.SelectedIndex = (int)_company.LogoSize;
        _design.SelectedIndex = (int)_company.Design;
        ShowLogo();
        ShowNumberPreview();

        // the sample shows the company as it is now: drawn again at once when its tab is open (after a save on it), else when the tab opens
        _sample.Clear();
        if (_tabs.SelectedItem == _paperTab)
        {
            _ = ShowSampleAsync();
        }

        var readOnly = LibraryService.IsServer || !LibraryService.CanWrite;
        _save.IsEnabled = _chooseLogo.IsEnabled = _removeLogo.IsEnabled = !readOnly && LibraryService.Current is not null;
        if (LibraryService.Current is null)
        {
            _frame.Message.Show(T("Es ist keine Bibliothek geöffnet.", "No library is open."), InfoSeverity.Info);
        }
        else if (LibraryService.IsServer)
        {
            _frame.Message.Show(T("Die Firmendaten dieser Bibliothek kommen aus MatBill und werden dort geändert (Einstellungen › Firma).", "The company data of this library comes from MatBill and is changed there (Settings › Company)."), InfoSeverity.Info);
        }
        else if (_company.Missing.Count > 0)
        {
            _frame.Message.Show(F("Zum Ausstellen fehlt noch: {0}.", "Still missing before you can issue: {0}.", string.Join(", ", _company.Missing)), InfoSeverity.Warning);
        }
        else
        {
            _frame.Message.Hide();
        }
    }

    private Company Gather()
    {
        string Text(string key) => (_boxes[key].Text ?? "").Trim();
        int Number(string key, int fallback) => int.TryParse(Text(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
        return _company with
        {
            Name = Text(nameof(Company.Name)),
            NameLine2 = Text("NameLine2"),
            Manager = Text(nameof(Company.Manager)),
            Street = Text(nameof(Company.Street)),
            PostalCode = Text(nameof(Company.PostalCode)),
            City = Text(nameof(Company.City)),
            Country = Text(nameof(Company.Country)),
            Email = Text(nameof(Company.Email)),
            Phone = Text(nameof(Company.Phone)),
            Website = Text(nameof(Company.Website)),
            BankName = Text(nameof(Company.BankName)),
            AccountHolder = Text(nameof(Company.AccountHolder)),
            Iban = Text(nameof(Company.Iban)),
            Bic = Text(nameof(Company.Bic)),
            TaxNumber = Text(nameof(Company.TaxNumber)),
            VatId = Text(nameof(Company.VatId)),
            Register = Text(nameof(Company.Register)),
            SmallBusiness = _smallBusiness.IsChecked == true,
            SmallBusinessNote = Text(nameof(Company.SmallBusinessNote)),
            DefaultTaxRate = BillCells.Parse(Text(nameof(Company.DefaultTaxRate))) ?? -1m,
            ZugferdPdf = _zugferd.IsChecked == true,
            LogoPosition = (LogoPosition)Math.Max(0, _position.SelectedIndex),
            LogoSize = (LogoSize)Math.Max(0, _logoSize.SelectedIndex),
            Design = (DocumentDesign)Math.Max(0, _design.SelectedIndex),
            AccentColor = Text(nameof(Company.AccentColor)),
            Signature = Text(nameof(Company.Signature)),
            InvoiceNumberPattern = Text(nameof(Company.InvoiceNumberPattern)),
            QuoteNumberPattern = Text(nameof(Company.QuoteNumberPattern)),
            CustomerNumberPattern = Text(nameof(Company.CustomerNumberPattern)),
            PaymentTermDays = Number(nameof(Company.PaymentTermDays), -1),
            QuoteValidityDays = Number(nameof(Company.QuoteValidityDays), -1),
            InvoiceIntroText = _boxes[nameof(Company.InvoiceIntroText)].Text ?? "",
            InvoiceTerms = _boxes[nameof(Company.InvoiceTerms)].Text ?? "",
            InvoiceClosingText = _boxes[nameof(Company.InvoiceClosingText)].Text ?? "",
            QuoteIntroText = _boxes[nameof(Company.QuoteIntroText)].Text ?? "",
            QuoteTerms = _boxes[nameof(Company.QuoteTerms)].Text ?? "",
            QuoteClosingText = _boxes[nameof(Company.QuoteClosingText)].Text ?? "",
            ExpenseCategories = [.. (_boxes[nameof(Company.ExpenseCategories)].Text ?? "").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)],
        };
    }

    private async Task SaveAsync()
    {
        if (await PageActions.RunAsync(_frame.Message, async () => _company = await CompanyService.SaveAsync(Gather()), T("Die Firmendaten sind gespeichert.", "The company data is saved."), _fields))
        {
            Load();
            _frame.Message.Show(T("Die Firmendaten sind gespeichert.", "The company data is saved."), InfoSeverity.Success);
        }
    }

    private async Task ShowSampleAsync()
    {
        if (LibraryService.Current is null)
        {
            return;
        }

        var company = Gather();
        if (!InvoicePdfColour(company.AccentColor))
        {
            company = company with { AccentColor = _company.AccentColor };
        }

        await _sample.ShowAsync(() => CompanyService.SamplePagesAsync(company with { DefaultTaxRate = company.DefaultTaxRate < 0 ? 19m : company.DefaultTaxRate, PaymentTermDays = Math.Max(0, company.PaymentTermDays) }));
    }

    private static bool InvoicePdfColour(string value) => MatBill.Core.Documents.InvoicePdf.IsColour(value);

    private void ShowLogo()
    {
        _logoText.Text = _company.LogoFile.Length > 0 ? F("In der Bibliothek: {0}", "In the library: {0}", _company.LogoFile) : T("Kein Logo – der Name der Firma steht im Kopf.", "No logo – the company name is in the header.");
        _removeLogo.IsVisible = _company.LogoFile.Length > 0;
    }

    private void ShowNumberPreview()
    {
        var today = AppClock.Today;
        string Preview(string key)
        {
            var pattern = (_boxes[key].Text ?? "").Trim();
            return NumberPattern.Problem(pattern) is { } problem ? NumberPattern.Describe(problem) : NumberPattern.Format(pattern, today, 1);
        }

        _numberPreview.Text = F("So sehen sie aus: {0} · {1} · {2}", "This is how they look: {0} · {1} · {2}", Preview(nameof(Company.InvoiceNumberPattern)), Preview(nameof(Company.QuoteNumberPattern)), Preview(nameof(Company.CustomerNumberPattern)));
    }

    private string Value(string key) => key switch
    {
        nameof(Company.Name) => _company.Name,
        "NameLine2" => _company.NameLine2,
        nameof(Company.Manager) => _company.Manager,
        nameof(Company.Street) => _company.Street,
        nameof(Company.PostalCode) => _company.PostalCode,
        nameof(Company.City) => _company.City,
        nameof(Company.Country) => _company.Country,
        nameof(Company.Email) => _company.Email,
        nameof(Company.Phone) => _company.Phone,
        nameof(Company.Website) => _company.Website,
        nameof(Company.BankName) => _company.BankName,
        nameof(Company.AccountHolder) => _company.AccountHolder,
        nameof(Company.Iban) => _company.Iban,
        nameof(Company.Bic) => _company.Bic,
        nameof(Company.TaxNumber) => _company.TaxNumber,
        nameof(Company.VatId) => _company.VatId,
        nameof(Company.Register) => _company.Register,
        nameof(Company.SmallBusinessNote) => _company.SmallBusinessNote,
        nameof(Company.DefaultTaxRate) => Amount.Quantity(_company.DefaultTaxRate),
        nameof(Company.AccentColor) => _company.AccentColor,
        nameof(Company.Signature) => _company.Signature,
        nameof(Company.InvoiceNumberPattern) => _company.InvoiceNumberPattern,
        nameof(Company.QuoteNumberPattern) => _company.QuoteNumberPattern,
        nameof(Company.CustomerNumberPattern) => _company.CustomerNumberPattern,
        nameof(Company.PaymentTermDays) => _company.PaymentTermDays.ToString(CultureInfo.InvariantCulture),
        nameof(Company.QuoteValidityDays) => _company.QuoteValidityDays.ToString(CultureInfo.InvariantCulture),
        nameof(Company.InvoiceIntroText) => _company.InvoiceIntroText,
        nameof(Company.InvoiceTerms) => _company.InvoiceTerms,
        nameof(Company.InvoiceClosingText) => _company.InvoiceClosingText,
        nameof(Company.QuoteIntroText) => _company.QuoteIntroText,
        nameof(Company.QuoteTerms) => _company.QuoteTerms,
        nameof(Company.QuoteClosingText) => _company.QuoteClosingText,
        nameof(Company.ExpenseCategories) => string.Join("\n", _company.ExpenseCategories),
        _ => "",
    };

    private TextBox NewBox(string key, string label, bool multiLine = false)
    {
        var box = multiLine ? new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 76 } : new TextBox();
        AutomationProperties.SetName(box, label);
        _boxes[key] = box;
        return box;
    }

    private MatFormField Single(string key, string label, string? hint, TabItem tab) => _fields.Add(key, label, NewBox(key, label), hint, tab);

    private MatFormField Multi(string key, string label, string? hint) => _fields.Add(key, label, NewBox(key, label, multiLine: true), hint, CurrentTab(key));

    private Grid Pair(string _, string left, string leftLabel, string right, string rightLabel, string? rightHint)
    {
        var tab = CurrentTab(left);
        return FormFields.Pair(_fields.Add(left, leftLabel, NewBox(left, leftLabel), tab: tab), _fields.Add(right, rightLabel, NewBox(right, rightLabel), rightHint, tab));
    }

    private TabItem CurrentTab(string key) => key switch
    {
        nameof(Company.BankName) or nameof(Company.Iban) or nameof(Company.TaxNumber) => _bankTab,
        nameof(Company.PaymentTermDays) => _numbersTab,
        nameof(Company.ExpenseCategories) => _categoriesTab,
        _ when key.StartsWith("Invoice", StringComparison.Ordinal) || key.StartsWith("Quote", StringComparison.Ordinal) => _textsTab,
        _ => _companyTab,
    };

    private static ScrollViewer Body(params Control[] children)
    {
        var panel = new StackPanel { Spacing = 4 };
        foreach (var child in children)
        {
            panel.Children.Add(child);
        }

        return PageFrame.FormBody(panel, 860);
    }
}
