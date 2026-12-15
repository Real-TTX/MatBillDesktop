using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatBill.Controls;
using MatBill.Core.Business;
using MatBill.Core.Infrastructure;
using MatBill.Dialogs;

namespace MatBill.Pages;

/// <summary>
/// The export for the tax advisor: one year as a ZIP with Rechnungen.csv, Ausgaben.csv, Übersicht.csv (German Excel) and the PDFs and receipts – and the
/// figures of that year beside it.
/// </summary>
public sealed class ExportPage : UserControl
{
    private readonly PageFrame _frame = new(T("Export", "Export"), T("Ein Jahr für die Steuerberatung: Listen als CSV (Excel) und alle Rechnungs-PDFs und Belege in einer ZIP-Datei.",
        "One year for your tax advisor: lists as CSV (Excel) and all invoice PDFs and receipts in one ZIP file."));
    private readonly ComboBox _year = new() { MinWidth = 140 };
    private readonly StatTile _revenue = new("chart-column", T("Umsatz netto", "Net revenue"), isCompact: true);
    private readonly StatTile _expenses = new("currency", T("Ausgaben", "Expenses"), Tone.Muted, isCompact: true);
    private readonly StatTile _result = new("sum", T("Ergebnis", "Result"), Tone.Success, isCompact: true);
    private readonly TextBlock _contents = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _export = Ui.Button("export", T("Jahr exportieren …", "Export year …"), "MatButton.Primary");
    private readonly Button _invoicesCsv = Ui.Button("table", T("Nur Rechnungen (CSV) …", "Invoices only (CSV) …"));
    private readonly Button _expensesCsv = Ui.Button("table", T("Nur Ausgaben (CSV) …", "Expenses only (CSV) …"));
    private IReadOnlyList<int> _years = [];

    public ExportPage()
    {
        AutomationProperties.SetName(_year, T("Jahr", "Year"));
        _year.SelectionChanged += (_, _) => ShowYear();
        _contents.Themed("MatText.Muted");
        var tiles = new UniformGrid { Columns = 3, Children = { Spaced(_revenue), Spaced(_expenses), Spaced(_result) } };
        var body = new StackPanel
        {
            Spacing = 16,
            Children =
            {
                new MatFormField { Label = T("Jahr", "Year"), Content = _year, HorizontalAlignment = HorizontalAlignment.Left },
                tiles,
                Ui.Card(new StackPanel { Spacing = 8, Children = { new TextBlock { Text = T("In der ZIP-Datei", "In the ZIP file"), FontWeight = FontWeight.SemiBold }, _contents } }),
            },
        };
        _export.Click += async (_, _) => await ExportAsync();
        _invoicesCsv.Click += async (_, _) => await CsvAsync(T("Rechnungen speichern", "Save invoices"), "Rechnungen", year => ReportService.InvoicesCsv(DocumentService.List(false, year: year).Where(document => !document.IsDraft).OrderBy(document => document.Number, StringComparer.Ordinal)));
        _expensesCsv.Click += async (_, _) => await CsvAsync(T("Ausgaben speichern", "Save expenses"), "Ausgaben", year => ReportService.ExpensesCsv(ExpenseService.List(year).OrderBy(expense => expense.Date)));
        _frame.Body = PageFrame.FormBody(body, 900);
        _frame.SetFooter(new ActionBar { Children = { _export, _invoicesCsv, _expensesCsv } });
        Content = _frame;
        Ui.WhileShown(this, () => LibraryService.Changed += OnChanged, () => LibraryService.Changed -= OnChanged, Refresh);
    }

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    public void Refresh()
    {
        var years = DocumentService.Years();
        if (!years.SequenceEqual(_years))
        {
            _years = years;
            _year.ItemsSource = years.Select(year => year.ToString(CultureInfo.InvariantCulture)).ToList();
            _year.SelectedIndex = years.Count == 0 ? -1 : years.Contains(AppClock.Today.Year - 1) && AppClock.Today.Month <= 6 ? years.ToList().IndexOf(AppClock.Today.Year - 1) : 0;
        }

        ShowYear();
    }

    private int? Year => _year.SelectedIndex >= 0 && _year.SelectedIndex < _years.Count ? _years[_year.SelectedIndex] : null;

    private void OnChanged(object? sender, EventArgs e) => Ui.Post(Refresh);

    private void ShowYear()
    {
        var has = Year is not null;
        _export.IsEnabled = _invoicesCsv.IsEnabled = _expensesCsv.IsEnabled = has;
        if (Year is not { } year)
        {
            _contents.Text = T("Noch keine Rechnungen oder Ausgaben.", "No invoices or expenses yet.");
            return;
        }

        var overview = ReportService.OverviewOf(year);
        _revenue.Show(BillCells.Money(overview.Revenue));
        _expenses.Show(BillCells.Money(overview.Expenses));
        _result.Show(BillCells.Money(overview.Revenue - overview.Expenses));
        var invoices = DocumentService.List(false, year: year).Count(document => !document.IsDraft);
        var expenses = ExpenseService.List(year);
        var receipts = expenses.Sum(expense => expense.Receipts.Count);
        // the names of the files in the ZIP stay German (ReportService writes them so)
        _contents.Text = (invoices == 1
                             ? T("Rechnungen.csv mit 1 Rechnung und ihre PDFs", "Rechnungen.csv with 1 invoice and its PDF")
                             : F("Rechnungen.csv mit {0} Rechnungen und ihre PDFs", "Rechnungen.csv with {0} invoices and their PDFs", invoices))
                         + (expenses.Count == 1
                             ? T(" · Ausgaben.csv mit 1 Ausgabe ", " · Ausgaben.csv with 1 expense ")
                             : F(" · Ausgaben.csv mit {0} Ausgaben ", " · Ausgaben.csv with {0} expenses ", expenses.Count))
                         + F("und {0} Belegen · Übersicht.csv mit Umsatz, Ausgaben und Ergebnis je Monat.",
                             receipts == 1 ? "and 1 receipt · Übersicht.csv with revenue, expenses and result per month." : "and {0} receipts · Übersicht.csv with revenue, expenses and result per month.", receipts);
    }

    private async Task ExportAsync()
    {
        if (Year is not { } year)
        {
            return;
        }

        var file = await FilePicker.SaveAsync(this, T("Export speichern", "Save export"), $"{AppInfo.DisplayName} {LibraryService.Current?.Name} {year}.zip", T("ZIP-Datei", "ZIP file"), ".zip", SettingsService.Get().ExportFolder);
        if (file is null)
        {
            return;
        }

        _export.IsEnabled = false;
        var count = 0;
        await PageActions.RunAsync(_frame.Message, async () =>
        {
            count = await ReportService.ExportYearAsync(year, file);
            SettingsService.Remember(settings => settings with { ExportFolder = Path.GetDirectoryName(file) ?? "" });
        });
        _export.IsEnabled = true;
        if (count >= 0 && File.Exists(file))
        {
            _frame.Message.Show(F("Exportiert: {0} mit {1} Dateien.", "Exported: {0} with {1} files.", Path.GetFileName(file), count), InfoSeverity.Success);
        }
    }

    /// <summary>One CSV of a year: <paramref name="title"/> for the dialog, <paramref name="name"/> the German file name as in the ZIP.</summary>
    private async Task CsvAsync(string title, string name, Func<int, string> csv)
    {
        if (Year is not { } year)
        {
            return;
        }

        var file = await FilePicker.SaveAsync(this, title, $"{name} {year}.csv", "CSV (Excel)", ".csv", SettingsService.Get().ExportFolder);
        if (file is not null)
        {
            await PageActions.RunAsync(_frame.Message, () => File.WriteAllTextAsync(file, csv(year), new System.Text.UTF8Encoding(true)), F("Gespeichert: {0}", "Saved: {0}", Path.GetFileName(file)));
        }
    }

    private static Control Spaced(Control tile)
    {
        tile.Margin = new Thickness(0, 0, 12, 0);
        return tile;
    }
}
