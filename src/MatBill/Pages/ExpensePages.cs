using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using MatDesktop;
using MatBill.Controls;
using MatBill.Domain.Billing;
using MatBill.Core.Business;
using MatBill.Core.Infrastructure;
using MatBill.Core.Models;
using MatBill.Dialogs;

namespace MatBill.Pages;

/// <summary>
/// The expenses: search, year, category and "to check" above; the list; Neu, "Aus Beleg …" (one expense per file – an e-invoice fills itself), Bearbeiten,
/// Beleg öffnen and – apart – Löschen below. Files dropped onto the list become expenses too.
/// </summary>
public sealed class ExpensesPage : UserControl
{
    private readonly PageFrame _frame = new(T("Ausgaben", "Expenses"), T("Belege deiner Lieferanten mit ihren Beträgen. Die Belegdateien liegen lesbar neben jeder Ausgabe in der Bibliothek.", "Your suppliers’ receipts with their amounts. The receipt files sit readable beside each expense in the library."));
    private readonly EntryList<Expense> _list;
    private readonly ComboBox _year;
    private readonly ComboBox _category;
    private readonly Button _new = Ui.Button("plus", T("Neue Ausgabe", "New expense"), "MatButton.Primary");
    private readonly Button _fromFile = Ui.Button("upload", T("Aus Beleg …", "From receipt …"));
    private readonly Button _edit = Ui.Button("edit", T("Bearbeiten", "Edit"));
    private readonly Button _openReceipt = Ui.Button("paperclip", T("Beleg öffnen", "Open receipt"));
    private readonly Button _delete = Ui.Button("trash", T("Löschen", "Delete"), "MatButton.Danger");
    private readonly TextBlock _sum = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
    private IReadOnlyList<int> _years = [];

    public ExpensesPage()
    {
        _list = new EntryList<Expense>(T("Ausgaben suchen", "Search expenses"), T("Ausgaben", "Expenses"), () => ExpenseService.List(Year), (expense, search) =>
            EntryList<Expense>.Has(expense.Supplier, search) || EntryList<Expense>.Has(expense.Description, search) || EntryList<Expense>.Has(expense.Category, search)
            || EntryList<Expense>.Has(expense.ReceiptNumber, search) || EntryList<Expense>.Has(BillCells.Money(expense.GrossAmount), search), expense => expense.Id);
        _year = _list.Toolbar.AddChoice(T("Jahr", "Year"), [T("Alle Jahre", "All years")], 130);
        _category = _list.Toolbar.AddChoice(T("Kategorie", "Category"), [T("Alle Kategorien", "All categories")], 200);
        var review = _list.Toolbar.AddSwitch(T("Nur zu prüfen", "Only to check"));
        var sort = _list.Toolbar.AddChoice(T("Sortierung", "Sort"), [T("Neueste zuerst", "Newest first"), T("Älteste zuerst", "Oldest first"), T("Betrag", "Amount"), T("Lieferant", "Supplier")], 160);
        _list.Arrange = entries =>
        {
            var category = _category.SelectedIndex > 0 ? _category.SelectedItem as string : null;
            var shown = entries.Where(expense => category is null || expense.Category == category).Where(expense => review.IsChecked != true || expense.NeedsReview);
            return sort.SelectedIndex switch
            {
                1 => shown.OrderBy(expense => expense.Date),
                2 => shown.OrderByDescending(expense => expense.GrossAmount),
                3 => shown.OrderBy(expense => expense.Supplier, StringComparer.CurrentCultureIgnoreCase),
                _ => shown,
            };
        };
        _list.Table
            .AddColumn(T("Lieferant", "Supplier"), "3*", expense => new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = expense.Supplier.Length > 0 ? expense.Supplier : expense.Description, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = expense.Supplier.Length > 0 ? expense.Description : "", FontSize = MatTokens.Type.FsXs, TextTrimming = TextTrimming.CharacterEllipsis }.Themed("MatText.Muted"),
                },
            })
            .AddColumn(T("Datum", "Date"), "110", expense => DataTable<Expense>.TextCell(BillCells.Date(expense.Date), "Mat.TextMuted"))
            .AddColumn(T("Kategorie", "Category"), "2*", expense => DataTable<Expense>.TextCell(expense.Category, "Mat.TextMuted"))
            .AddColumn(T("Beleg", "Receipt"), "70", expense => expense.Receipts.Count > 0 ? new MatIcon { Icon = "paperclip", Size = 16, HorizontalAlignment = HorizontalAlignment.Center } : DataTable<Expense>.TextCell("–", "Mat.TextMuted"))
            .AddColumn(T("Brutto", "Gross"), "130", expense => DataTable<Expense>.TextCell(BillCells.Money(expense.GrossAmount), isStrong: true), alignRight: true)
            .AddColumn(T("Zustand", "Status"), "130", expense => BillCells.Pill(expense));
        _list.Table.EmptyText = T("Noch keine Ausgabe – lege eine an oder ziehe Belege hierher.", "No expenses yet – add one or drag receipts here.");
        _list.Table.ItemActivated += (_, expense) => Ui.MainOf(this)?.ShowExpenseForm(expense.Id);
        _list.Table.SelectionChanged += (_, _) => UpdateActions();
        _new.Click += (_, _) => Ui.MainOf(this)?.ShowExpenseForm(null);
        _fromFile.Click += async (_, _) => await FromFilesAsync(await FilePicker.OpenAsync(this, T("Belege wählen", "Choose receipts"), T("Belege", "Receipts"), ExpenseService.ReceiptExtensions, allowMultiple: true));
        _edit.Click += (_, _) =>
        {
            if (_list.Table.SelectedItem is { } expense)
            {
                Ui.MainOf(this)?.ShowExpenseForm(expense.Id);
            }
        };
        _openReceipt.Click += async (_, _) =>
        {
            if (_list.Table.SelectedItem is { Receipts.Count: > 0 } expense)
            {
                await PageActions.RunAsync(_frame.Message, async () => Ui.OpenExternal(await ExpenseService.ReceiptFileAsync(expense.Id, expense.Receipts[0])));
            }
        };
        _delete.Click += async (_, _) =>
        {
            if (_list.Table.SelectedItem is { } expense && await ExpenseForm.ConfirmDeleteAsync(this, expense))
            {
                await PageActions.RunAsync(_frame.Message, () => ExpenseService.DeleteAsync(expense.Id), T("Die Ausgabe liegt mit ihren Belegen im Papierkorb der Bibliothek.", "The expense and its receipts are in the library’s trash."));
                Refresh();
            }
        };
        ActionBar.SetSeparated(_delete, true);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = LibraryService.CanWrite && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            var files = e.DataTransfer.TryGetFiles()?.Select(item => item.TryGetLocalPath()).OfType<string>().ToList() ?? [];
            await FromFilesAsync(files);
        });
        _frame.SetToolbar(_list.Toolbar);
        _frame.Body = _list.Table;
        _frame.SetFooter(new ActionBar { Children = { _new, _fromFile, _edit, _openReceipt, _delete } }, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { _sum, _list.Pager } });
        Content = _frame;
        Ui.WhileShown(this, () => LibraryService.Changed += OnChanged, () => LibraryService.Changed -= OnChanged, Refresh);
    }

    internal DataTable<Expense> Table => _list.Table;

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    public void ShowYear(int? year)
    {
        RefreshChoices();
        _year.SelectedIndex = year is { } chosen && _years.Contains(chosen) ? _years.ToList().IndexOf(chosen) + 1 : 0;
        Refresh();
    }

    public void Choose(Guid id)
    {
        _list.ChosenKey = id;
        Refresh();
    }

    public void Refresh()
    {
        RefreshChoices();
        _list.Refresh();
        var smallBusiness = CompanyService.Get().SmallBusiness;
        _sum.Text = _list.Matching.Count == 0 ? "" : smallBusiness
            ? F("Summe {0}", "Total {0}", BillCells.Money(_list.Matching.Sum(expense => expense.GrossAmount)))
            : F("Netto {0} · Vorsteuer {1}", "Net {0} · Input tax {1}", BillCells.Money(_list.Matching.Sum(expense => expense.NetAmount)), BillCells.Money(_list.Matching.Sum(expense => expense.TaxAmount)));
        UpdateActions();
    }

    internal async Task FromFilesAsync(IReadOnlyList<string> files)
    {
        if (files.Count == 0)
        {
            return;
        }

        var made = 0;
        Expense? last = null;
        foreach (var file in files)
        {
            if (await PageActions.RunAsync(_frame.Message, async () => last = await ExpenseService.CreateFromFileAsync(file)))
            {
                made++;
            }
        }

        if (made > 0 && last is not null)
        {
            Choose(last.Id);
            _frame.Message.Show(made == 1
                ? last.NeedsReview ? F("Ausgabe „{0}“ angelegt – prüfe die Beträge.", "Expense “{0}” added – check the amounts.", last.Supplier) : F("Ausgabe „{0}“ aus der E-Rechnung angelegt.", "Expense “{0}” added from the e-invoice.", last.Supplier)
                : F("{0} Ausgaben angelegt – die markierten prüfst du noch.", "{0} expenses added – check the marked ones.", made), InfoSeverity.Success);
        }
    }

    private int? Year => _year.SelectedIndex > 0 && _year.SelectedIndex <= _years.Count ? _years[_year.SelectedIndex - 1] : null;

    private void RefreshChoices()
    {
        var years = ExpenseService.List().Select(expense => expense.Date.Year).Distinct().OrderDescending().ToList();
        if (!years.SequenceEqual(_years))
        {
            var chosen = Year;
            _years = years;
            _year.ItemsSource = new[] { T("Alle Jahre", "All years") }.Concat(years.Select(year => year.ToString(CultureInfo.InvariantCulture))).ToList();
            _year.SelectedIndex = chosen is { } year && years.Contains(year) ? years.IndexOf(year) + 1 : 0;
        }

        var categories = new[] { T("Alle Kategorien", "All categories") }.Concat(CompanyService.Get().ExpenseCategories.Union(ExpenseService.List().Select(expense => expense.Category).Where(category => category.Length > 0))).ToList();
        if (_category.ItemsSource is not List<string> current || !current.SequenceEqual(categories))
        {
            var chosen = _category.SelectedItem as string;
            _category.ItemsSource = categories;
            _category.SelectedIndex = Math.Max(0, categories.IndexOf(chosen ?? ""));
        }
    }

    private void OnChanged(object? sender, EventArgs e) => Ui.Post(Refresh);

    private void UpdateActions()
    {
        var chosen = _list.Table.SelectedItem;
        var writable = LibraryService.CanWrite;
        _new.IsEnabled = _fromFile.IsEnabled = writable;
        _edit.IsEnabled = chosen is not null;
        _openReceipt.IsEnabled = chosen is { Receipts.Count: > 0 };
        _delete.IsEnabled = chosen is not null && writable && !AccessPolicy.IsDeleteDisabled;
    }
}

/// <summary>An expense in tabs: Beleg (supplier, date, number, category, amounts, payment) and Dateien (the receipt files: add, open).</summary>
public sealed class ExpenseForm : UserControl
{
    private readonly PageFrame _frame = new(T("Neue Ausgabe", "New expense"));
    private readonly FormFields _fields = new();
    private readonly TabControl _tabs = new();
    private readonly TabItem _receiptTab = new() { Header = T("Beleg", "Receipt") };
    private readonly TabItem _filesTab = new() { Header = T("Dateien", "Files") };
    private readonly TextBox _supplier = new();
    private readonly TextBox _description = new();
    private readonly TextBox _date = new() { Watermark = T("TT.MM.JJJJ", "DD.MM.YYYY") };
    private readonly TextBox _receiptNumber = new();
    private readonly ComboBox _category = new() { MinWidth = 260 };
    private readonly TextBox _gross = new();
    private readonly TextBox _taxRate = new();
    private readonly TextBlock _netAndTax = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly MatFormField _taxField;
    private readonly ToggleSwitch _paid = new() { OnContent = "", OffContent = "" };
    private readonly TextBox _paidDate = new() { Watermark = T("TT.MM.JJJJ", "DD.MM.YYYY") };
    private readonly MatFormField _paidDateField;
    /// <summary>The payment methods as they are stored (German, data of the expense); the combo box shows their labels at the same index.</summary>
    private static readonly string[] Methods = ["Überweisung", "Lastschrift", "Karte", "Bar", "PayPal"];
    private readonly ComboBox _method = new() { MinWidth = 200, ItemsSource = new[] { T("Überweisung", "Bank transfer"), T("Lastschrift", "Direct debit"), T("Karte", "Card"), T("Bar", "Cash"), "PayPal" } };
    private readonly ToggleSwitch _reviewed = new() { OnContent = "", OffContent = "" };
    private readonly TextBox _note = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60 };
    private readonly StackPanel _files = new() { Spacing = 6 };
    private readonly Button _addFile = Ui.Button("paperclip", T("Beleg hinzufügen …", "Add receipt …"));
    private readonly Button _save = Ui.Button("save", T("Speichern", "Save"), "MatButton.Primary");
    private readonly Button _back = Ui.Button("back", T("Zurück", "Back"));
    private readonly Button _delete = Ui.Button("trash", T("Löschen", "Delete"), "MatButton.Danger");
    private readonly Button _openInMatBill;
    private Expense _expense = new();

    public ExpenseForm()
    {
        _openInMatBill = OpenInMatBill.Create(() => _expense);
        foreach (var (box, name) in new (Control, string)[] { (_supplier, T("Lieferant", "Supplier")), (_description, T("Beschreibung", "Description")), (_date, T("Datum", "Date")), (_receiptNumber, T("Belegnummer", "Receipt number")), (_category, T("Kategorie", "Category")),
                     (_gross, T("Bruttobetrag", "Gross amount")), (_taxRate, T("Steuersatz", "Tax rate")), (_paid, T("Bezahlt", "Paid")), (_paidDate, T("Bezahlt am", "Paid on")), (_method, T("Zahlungsart", "Payment method")), (_reviewed, T("Geprüft", "Checked")), (_note, T("Notiz", "Note")) })
        {
            AutomationProperties.SetName(box, name);
        }

        _gross.TextChanged += (_, _) => ShowAmounts();
        _taxRate.TextChanged += (_, _) => ShowAmounts();
        _netAndTax.Themed("MatText.Muted");
        _taxField = _fields.Add(nameof(Expense.TaxRate), T("Steuersatz (%)", "Tax rate (%)"), _taxRate, tab: _receiptTab);
        _paidDateField = _fields.Add(nameof(Expense.PaidDate), T("Bezahlt am", "Paid on"), _paidDate, tab: _receiptTab);
        _paid.IsCheckedChanged += (_, _) => _paidDateField.IsVisible = _paid.IsChecked == true;
        _receiptTab.Content = PageFrame.FormBody(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                FormFields.Pair(_fields.Add(nameof(Expense.Supplier), T("Lieferant", "Supplier"), _supplier, tab: _receiptTab), _fields.Add(nameof(Expense.Description), T("Beschreibung", "Description"), _description, tab: _receiptTab)),
                FormFields.Pair(_fields.Add(nameof(Expense.Date), T("Belegdatum", "Receipt date"), _date, tab: _receiptTab), _fields.Add(nameof(Expense.ReceiptNumber), T("Belegnummer", "Receipt number"), _receiptNumber, T("Die Rechnungsnummer des Lieferanten.", "The supplier’s invoice number."), _receiptTab)),
                _fields.Add(nameof(Expense.Category), T("Kategorie", "Category"), _category, tab: _receiptTab),
                FormFields.Section(T("Betrag", "Amount")),
                FormFields.Pair(_fields.Add(nameof(Expense.GrossAmount), T("Bruttobetrag (€)", "Gross amount (€)"), _gross, T("Der Betrag auf dem Beleg.", "The amount on the receipt."), _receiptTab), _taxField),
                _netAndTax,
                FormFields.Section(T("Zahlung", "Payment")),
                FormFields.SwitchRow(T("Bezahlt", "Paid"), null, _paid),
                FormFields.Pair(_paidDateField, _fields.Add(nameof(Expense.PaymentMethod), T("Zahlungsart", "Payment method"), _method, tab: _receiptTab)),
                FormFields.SwitchRow(T("Geprüft", "Checked"), T("Aus einer Datei gelesene Beträge prüfst du einmal – dann verschwindet die Markierung.", "You check amounts read from a file once – then the mark goes away."), _reviewed),
                _fields.Add(nameof(Expense.Note), T("Notiz", "Note"), _note, tab: _receiptTab),
            },
        });
        _addFile.Click += async (_, _) => await AddFilesAsync(await FilePicker.OpenAsync(this, T("Beleg wählen", "Choose receipt"), T("Belege", "Receipts"), ExpenseService.ReceiptExtensions, allowMultiple: true));
        _filesTab.Content = PageFrame.FormBody(new StackPanel { Spacing = 12, Children = { _files, new ActionBar { Children = { _addFile } } } });
        _tabs.Items.Add(_receiptTab);
        _tabs.Items.Add(_filesTab);
        _save.IsDefault = true;
        _save.Click += async (_, _) => await SaveAsync();
        _back.Click += (_, _) => Ui.MainOf(this)?.GoBack();
        _delete.Click += async (_, _) =>
        {
            if (await ConfirmDeleteAsync(this, _expense) && await PageActions.RunAsync(_frame.Message, () => ExpenseService.DeleteAsync(_expense.Id)))
            {
                Closed?.Invoke(null);
            }
        };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) && _expense.Revision > 0 ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, async (_, e) => await AddFilesAsync(e.DataTransfer.TryGetFiles()?.Select(item => item.TryGetLocalPath()).OfType<string>().ToList() ?? []));
        _frame.Body = _tabs;
        _frame.SetFooter(PageFrame.FormActions(_save, _back, _delete, _openInMatBill));
        Content = _frame;
    }

    public Action<Expense?>? Closed { get; set; }

    internal Button OpenInMatBillButton => _openInMatBill;

    internal TextBox SupplierBox => _supplier;

    internal TextBox GrossBox => _gross;

    internal Button SaveButton => _save;

    internal static Task<bool> ConfirmDeleteAsync(Control owner, Expense expense) => ConfirmDialog.AskAsync(Ui.WindowOf(owner), T("Ausgabe löschen?", "Delete expense?"),
        F("„{0}“ über {1} kommt mit den Belegdateien in den Papierkorb der Bibliothek.", "“{0}” for {1} goes to the library’s trash with its receipt files.", expense.Supplier, BillCells.Money(expense.GrossAmount)), T("Löschen", "Delete"), isDestructive: true);

    public void Load(Guid? id)
    {
        _fields.Clear();
        _frame.Message.Hide();
        var company = CompanyService.Get();
        _expense = (id is { } known ? ExpenseService.Find(known) : null) ?? ExpenseService.New();
        var isNew = _expense.Revision == 0;
        _frame.TitleText.Text = isNew ? T("Neue Ausgabe", "New expense") : F("Ausgabe {0}", "Expense {0}", _expense.Supplier);
        _frame.Subtitle = isNew ? "" : $"{BillCells.Date(_expense.Date)} · {BillCells.Money(_expense.GrossAmount)}";
        _supplier.Text = _expense.Supplier;
        _description.Text = _expense.Description;
        _date.Text = BillCells.Date(_expense.Date);
        _receiptNumber.Text = _expense.ReceiptNumber;
        var categories = company.ExpenseCategories.ToList();
        if (_expense.Category.Length > 0 && !categories.Contains(_expense.Category))
        {
            categories.Add(_expense.Category);
        }

        _category.ItemsSource = categories;
        _category.SelectedItem = _expense.Category.Length > 0 ? _expense.Category : null;
        _gross.Text = _expense.GrossAmount == 0 ? "" : BillCells.Edit(_expense.GrossAmount);
        _taxRate.Text = Amount.Quantity(_expense.TaxRate);
        _taxField.IsVisible = !company.SmallBusiness;
        _paid.IsChecked = _expense.Status == ExpenseStatus.Paid;
        _paidDate.Text = BillCells.Date(_expense.PaidDate ?? _expense.Date);
        _paidDateField.IsVisible = _paid.IsChecked == true;
        _method.SelectedIndex = Array.IndexOf(Methods, _expense.PaymentMethod);
        _reviewed.IsChecked = !_expense.NeedsReview;
        _note.Text = _expense.Note;
        ShowFiles();
        _filesTab.Header = _expense.Receipts.Count > 0 ? F("Dateien ({0})", "Files ({0})", _expense.Receipts.Count) : T("Dateien", "Files");
        _delete.IsVisible = !isNew;
        OpenInMatBill.Update(_openInMatBill, _expense);
        _save.IsEnabled = _delete.IsEnabled = _addFile.IsEnabled = LibraryService.CanWrite;
        _tabs.SelectedIndex = 0;
        ShowAmounts();
    }

    private void ShowAmounts()
    {
        var gross = BillCells.Parse(_gross.Text);
        var rate = CompanyService.Get().SmallBusiness ? 0m : BillCells.Parse(_taxRate.Text) ?? 0m;
        if (gross is null)
        {
            _netAndTax.Text = "";
            return;
        }

        var (net, tax, _) = ExpenseService.Amounts(null, gross, rate);
        _netAndTax.Text = CompanyService.Get().SmallBusiness ? T("Als Kleinunternehmer zählt der Bruttobetrag.", "As a small business, the gross amount counts.") : F("Netto {0} · Vorsteuer {1}", "Net {0} · Input tax {1}", BillCells.Money(net), BillCells.Money(tax));
    }

    private void ShowFiles()
    {
        _files.Children.Clear();
        if (_expense.Revision == 0)
        {
            _files.Children.Add(Ui.Text(T("Speichere die Ausgabe, dann kannst du Belegdateien anhängen (oder ziehe sie hierher).", "Save the expense, then you can attach receipt files (or drag them here)."), "MatText.Muted"));
            return;
        }

        if (_expense.Receipts.Count == 0)
        {
            _files.Children.Add(Ui.Text(T("Noch keine Belegdatei – füge eine hinzu oder ziehe sie hierher.", "No receipt file yet – add one or drag it here."), "MatText.Muted"));
        }

        foreach (var receipt in _expense.Receipts)
        {
            var open = Ui.Button("external", T("Öffnen", "Open"));
            var name = receipt;
            open.Click += async (_, _) => await PageActions.RunAsync(_frame.Message, async () => Ui.OpenExternal(await ExpenseService.ReceiptFileAsync(_expense.Id, name)));
            var label = new TextBlock { Text = receipt, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var icon = new MatIcon { Icon = "paperclip", Size = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            _files.Children.Add(Ui.Card(new DockPanel { Children = { Ui.Docked(icon, Dock.Left), Ui.Docked(open, Dock.Right), label } }, new Thickness(14, 10)));
        }
    }

    private async Task AddFilesAsync(IReadOnlyList<string> files)
    {
        if (files.Count == 0)
        {
            return;
        }

        if (_expense.Revision == 0 && !await SaveCoreAsync())
        {
            return;
        }

        foreach (var file in files)
        {
            Expense? saved = null;
            if (await PageActions.RunAsync(_frame.Message, async () => saved = await ExpenseService.AddReceiptAsync(_expense.Id, file)) && saved is not null)
            {
                _expense = saved;
            }
        }

        Load(_expense.Id);
        _tabs.SelectedItem = _filesTab;
        _frame.Message.Show(files.Count == 1 ? T("Der Beleg ist angehängt.", "The receipt is attached.") : F("{0} Belege sind angehängt.", "{0} receipts are attached.", files.Count), InfoSeverity.Success);
    }

    private async Task SaveAsync()
    {
        if (await SaveCoreAsync())
        {
            Closed?.Invoke(_expense);
        }
    }

    private async Task<bool> SaveCoreAsync()
    {
        _fields.Clear();
        if (BillCells.ParseDate(_date.Text) is not { } date)
        {
            _fields.ShowError(nameof(Expense.Date), T("Gib das Datum des Belegs an (TT.MM.JJJJ).", "Enter the date of the receipt (DD.MM.YYYY)."));
            return false;
        }

        if (BillCells.Parse(_gross.Text) is not { } gross)
        {
            _fields.ShowError(nameof(Expense.GrossAmount), T("Gib den Betrag an, z. B. 39,99.", "Enter the amount, e.g. 39.99."));
            return false;
        }

        var smallBusiness = CompanyService.Get().SmallBusiness;
        var rate = smallBusiness ? 0m : BillCells.Parse(_taxRate.Text) ?? -1m;
        if (rate < 0)
        {
            _fields.ShowError(nameof(Expense.TaxRate), T("Gib den Steuersatz an, z. B. 19.", "Enter the tax rate, e.g. 19."));
            return false;
        }

        var paid = _paid.IsChecked == true;
        var paidDate = paid ? BillCells.ParseDate(_paidDate.Text) ?? date : (DateOnly?)null;
        var (net, tax, total) = ExpenseService.Amounts(null, gross, rate);
        var changed = _expense with
        {
            Supplier = _supplier.Text ?? "",
            Description = _description.Text ?? "",
            Date = date,
            ReceiptNumber = _receiptNumber.Text ?? "",
            Category = _category.SelectedItem as string ?? "",
            GrossAmount = total,
            NetAmount = net,
            TaxAmount = tax,
            TaxRate = rate,
            Status = paid ? ExpenseStatus.Paid : ExpenseStatus.Open,
            PaidDate = paidDate,
            PaymentMethod = _method.SelectedIndex >= 0 ? Methods[_method.SelectedIndex] : "Überweisung",
            NeedsReview = _reviewed.IsChecked != true,
            Note = _note.Text ?? "",
        };
        Expense? saved = null;
        if (await PageActions.RunAsync(_frame.Message, async () => saved = await ExpenseService.SaveAsync(changed), fields: _fields) && saved is not null)
        {
            _expense = saved;
            return true;
        }

        return false;
    }
}
