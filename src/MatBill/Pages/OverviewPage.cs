using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatBill.Controls;
using MatBill.Core.Business;
using MatBill.Core.Infrastructure;
using MatBill.Core.Models;

namespace MatBill.Pages;

/// <summary>
/// The start page: what waits (open and overdue invoices, drafts, quotes, receipts to check, series due), the year in figures (revenue and expenses per month
/// on one axis, a legend and a tooltip per bar), the overdue invoices and what was issued last. Quick actions in one row.
/// </summary>
public sealed class OverviewPage : UserControl
{
    private readonly PageFrame _frame = new(T("Übersicht", "Overview"));
    private readonly StatTile _revenue = new("chart-column", T("Umsatz netto", "Net revenue"));
    private readonly StatTile _open = new("clock", T("Offen", "Outstanding"), Tone.Accent);
    private readonly StatTile _overdue = new("alert", T("Überfällig", "Overdue"), Tone.Danger);
    private readonly StatTile _expenses = new("currency", T("Ausgaben", "Expenses"), Tone.Muted);
    private readonly ComboBox _year = new() { MinWidth = 120 };
    private readonly Grid _chart = new() { Height = 200 };
    private readonly StackPanel _todo = new() { Spacing = 6 };
    private readonly DataTable<BillDocument> _overdueList = new(T("Überfällige Rechnungen", "Overdue invoices"));
    private readonly DataTable<BillDocument> _recent = new(T("Zuletzt ausgestellt", "Recently issued"));
    private readonly Button _newInvoice = Ui.Button("file-text", T("Neue Rechnung", "New invoice"), "MatButton.Primary");
    private readonly Button _newQuote = Ui.Button("file", T("Neues Angebot", "New quote"));
    private readonly Button _newExpense = Ui.Button("currency", T("Ausgabe erfassen", "Add expense"));
    private readonly Button _company = Ui.Button("briefcase", T("Firmendaten", "Company data"));
    private IReadOnlyList<int> _years = [];

    public OverviewPage()
    {
        AutomationProperties.SetName(_year, T("Jahr", "Year"));
        _year.SelectionChanged += (_, _) => Refresh();
        _frame.AddHeaderButton(_year);
        foreach (var table in new[] { _overdueList, _recent })
        {
            table
                .AddColumn(T("Nummer", "Number"), "150", document => DataTable<BillDocument>.TextCell(BillCells.Title(document), isStrong: true))
                .AddColumn(T("Kunde", "Customer"), "2*", document => DataTable<BillDocument>.TextCell(document.Recipient.Name))
                .AddColumn(table == _overdueList ? T("Fällig", "Due") : T("Datum", "Date"), "110", document => DataTable<BillDocument>.TextCell(BillCells.Date(table == _overdueList ? document.DueDate : document.Date), "Mat.TextMuted"))
                .AddColumn(T("Betrag", "Amount"), "120", document => DataTable<BillDocument>.TextCell(BillCells.Money(table == _overdueList ? document.OpenAmount : document.GrossTotal)), alignRight: true);
            table.MinHeight = 120;
            table.ItemActivated += (_, document) => Ui.MainOf(this)?.ShowDocumentForm(document.Id, null, null);
        }

        _overdueList.EmptyText = T("Nichts ist überfällig.", "Nothing is overdue.");
        _recent.EmptyText = T("Noch nichts ausgestellt.", "Nothing issued yet.");
        _newInvoice.Click += (_, _) => Ui.MainOf(this)?.ShowDocumentForm(null, DocumentType.Invoice, null);
        _newQuote.Click += (_, _) => Ui.MainOf(this)?.ShowDocumentForm(null, DocumentType.Quote, null);
        _newExpense.Click += (_, _) => Ui.MainOf(this)?.ShowExpenseForm(null);
        _company.Click += (_, _) => Ui.MainOf(this)?.ShowCompany();

        var tiles = new UniformGrid { Columns = 4, Children = { Spaced(_revenue), Spaced(_open), Spaced(_overdue), Spaced(_expenses) } };
        var chartCard = Ui.Card(new StackPanel
        {
            Spacing = 10,
            Children = { Heading(T("Umsatz und Ausgaben je Monat", "Revenue and expenses per month")), Legend(), _chart },
        });
        var lists = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,16,*"),
            Children =
            {
                Ui.Card(new StackPanel { Spacing = 8, Children = { Heading(T("Überfällig", "Overdue")), _overdueList } }),
                Ui.Cell(Ui.Card(new StackPanel { Spacing = 8, Children = { Heading(T("Zuletzt ausgestellt", "Recently issued")), _recent } }), 0, 2),
            },
        };
        var body = new StackPanel
        {
            Spacing = 16,
            Margin = new Thickness(0, 0, 0, 16),
            Children = { tiles, Ui.Card(new StackPanel { Spacing = 8, Children = { Heading(T("Zu tun", "To do")), _todo } }), chartCard, lists },
        };
        _frame.Body = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        _frame.SetFooter(new ActionBar { Children = { _newInvoice, _newQuote, _newExpense, _company } });
        Content = _frame;
        Ui.WhileShown(this, () => LibraryService.Changed += OnChanged, () => LibraryService.Changed -= OnChanged, Refresh);
    }

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    public void Refresh()
    {
        var years = DocumentService.Years().Append(AppClock.Today.Year).Distinct().OrderDescending().ToList();
        if (!years.SequenceEqual(_years))
        {
            var chosen = Year;
            _years = years;
            _year.ItemsSource = years.Select(year => year.ToString(CultureInfo.InvariantCulture)).ToList();
            _year.SelectedIndex = Math.Max(0, years.IndexOf(chosen));
            return; // the selection draws again
        }

        var overview = ReportService.OverviewOf(Year);
        var company = CompanyService.Get();
        _frame.Subtitle = LibraryService.Current is { } library ? $"{(company.Name.Length > 0 ? company.Name : library.Name)} · {Year}" : T("Keine Bibliothek geöffnet", "No library open");
        _revenue.Show(BillCells.Money(overview.Revenue), F("im Jahr {0}", "in {0}", Year));
        _open.Show(BillCells.Money(overview.OpenAmount), overview.OpenCount == 1 ? T("1 Rechnung", "1 invoice") : F("{0} Rechnungen", "{0} invoices", overview.OpenCount));
        _overdue.Show(BillCells.Money(overview.OverdueAmount), overview.OverdueCount == 1 ? T("1 Rechnung", "1 invoice") : F("{0} Rechnungen", "{0} invoices", overview.OverdueCount));
        _expenses.Show(BillCells.Money(overview.Expenses), company.SmallBusiness ? T("brutto", "gross") : T("netto", "net"));
        ShowTodo(overview, company);
        DrawChart(overview);
        _overdueList.SetItems(overview.Overdue, document => document.Id, selectFirst: false);
        _recent.SetItems(overview.Recent, document => document.Id, selectFirst: false);
        var writable = LibraryService.CanWrite;
        _newInvoice.IsEnabled = _newQuote.IsEnabled = _newExpense.IsEnabled = writable;
    }

    private int Year => _year.SelectedIndex >= 0 && _year.SelectedIndex < _years.Count ? _years[_year.SelectedIndex] : AppClock.Today.Year;

    private void OnChanged(object? sender, EventArgs e) => Ui.Post(Refresh);

    private void ShowTodo(Overview overview, Company company)
    {
        _todo.Children.Clear();
        if (LibraryService.Current is null)
        {
            _todo.Children.Add(TodoRow("database", T("Lege eine Bibliothek an – einen Ordner, eine Freigabe der NAS, die MatCloud oder MatBill.", "Create a library – a folder, a share on the NAS, MatCloud or MatBill."), T("Bibliothek anlegen", "Create library"), () => Ui.MainOf(this)?.ShowLibraryForm(null)));
            return;
        }

        if (company.Missing.Count > 0 && !LibraryService.IsServer)
        {
            _todo.Children.Add(TodoRow("briefcase", F("In den Firmendaten fehlt noch: {0}.", "Still missing in the company data: {0}.", string.Join(", ", company.Missing)), T("Firmendaten", "Company data"), () => Ui.MainOf(this)?.ShowCompany()));
        }

        if (overview.OverdueCount > 0)
        {
            _todo.Children.Add(TodoRow("alert", overview.OverdueCount == 1 ? F("{0} Rechnung ist überfällig ({1}).", "{0} invoice is overdue ({1}).", overview.OverdueCount, BillCells.Money(overview.OverdueAmount)) : F("{0} Rechnungen sind überfällig ({1}).", "{0} invoices are overdue ({1}).", overview.OverdueCount, BillCells.Money(overview.OverdueAmount)), T("Ansehen", "View"), () => Ui.MainOf(this)?.ShowDocuments(false, DocumentFilter.Overdue)));
        }

        if (overview.DraftCount > 0)
        {
            _todo.Children.Add(TodoRow("edit", overview.DraftCount == 1 ? F("{0} Entwurf wartet aufs Ausstellen.", "{0} draft is waiting to be issued.", overview.DraftCount) : F("{0} Entwürfe warten aufs Ausstellen.", "{0} drafts are waiting to be issued.", overview.DraftCount), T("Ansehen", "View"), () => Ui.MainOf(this)?.ShowDocuments(false, DocumentFilter.Drafts)));
        }

        if (overview.OpenQuoteCount > 0)
        {
            _todo.Children.Add(TodoRow("file", overview.OpenQuoteCount == 1 ? F("{0} Angebot wartet auf eine Antwort ({1}).", "{0} quote is waiting for an answer ({1}).", overview.OpenQuoteCount, BillCells.Money(overview.OpenQuoteAmount)) : F("{0} Angebote warten auf eine Antwort ({1}).", "{0} quotes are waiting for an answer ({1}).", overview.OpenQuoteCount, BillCells.Money(overview.OpenQuoteAmount)), T("Ansehen", "View"), () => Ui.MainOf(this)?.ShowDocuments(true, DocumentFilter.Open)));
        }

        if (overview.ReviewCount > 0)
        {
            _todo.Children.Add(TodoRow("paperclip", overview.ReviewCount == 1 ? F("{0} Ausgabe aus Belegen ist noch zu prüfen.", "{0} expense from receipts still needs checking.", overview.ReviewCount) : F("{0} Ausgaben aus Belegen sind noch zu prüfen.", "{0} expenses from receipts still need checking.", overview.ReviewCount), T("Ansehen", "View"), () => Ui.MainOf(this)?.ShowExpenses(null)));
        }

        if (overview.DueSeriesCount > 0)
        {
            _todo.Children.Add(TodoRow("refresh", overview.DueSeriesCount == 1 ? F("{0} Serie wird in den nächsten 7 Tagen fällig.", "{0} recurring invoice is due in the next 7 days.", overview.DueSeriesCount) : F("{0} Serien werden in den nächsten 7 Tagen fällig.", "{0} recurring invoices are due in the next 7 days.", overview.DueSeriesCount), T("Serien", "Recurring invoices"), () => Ui.MainOf(this)?.ShowRecurring()));
        }

        if (_todo.Children.Count == 0)
        {
            _todo.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { new MatIcon { Icon = "check-circle", Size = 16 }.Use(MatIcon.ForegroundProperty, "Mat.SuccessText"), Ui.Text(T("Alles erledigt.", "All done."), "MatText.Muted") },
            });
        }
    }

    /// <summary>Two bars per month on one axis (revenue in the accent, expenses in the faint ink), a value line at the top, a tooltip per bar.</summary>
    private void DrawChart(Overview overview)
    {
        _chart.Children.Clear();
        _chart.ColumnDefinitions.Clear();
        _chart.RowDefinitions = new RowDefinitions("*,Auto");
        var highest = Math.Max(1m, overview.Months.Max(month => Math.Max(month.Revenue, month.Expenses)));
        const double barHeight = 170;
        var culture = CultureInfo.CurrentCulture;
        for (var index = 0; index < 12; index++)
        {
            _chart.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var month = overview.Months[index];
            var name = culture.DateTimeFormat.GetAbbreviatedMonthName(month.Month).TrimEnd('.');
            var bars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
            bars.Children.Add(Bar(month.Revenue, highest, barHeight, "Mat.Accent", F("{0}: Umsatz {1}", "{0}: revenue {1}", name, BillCells.Money(month.Revenue))));
            bars.Children.Add(Bar(month.Expenses, highest, barHeight, "Mat.TextFaint", F("{0}: Ausgaben {1}", "{0}: expenses {1}", name, BillCells.Money(month.Expenses))));
            _chart.Children.Add(Ui.Cell(bars, 0, index));
            var label = new TextBlock { Text = name, FontSize = MatTokens.Type.FsXs, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) }.Themed("MatText.Muted");
            _chart.Children.Add(Ui.Cell(label, 1, index));
        }

        var baseline = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom }.Use(Border.BackgroundProperty, "Mat.Border");
        Grid.SetColumnSpan(baseline, 12);
        _chart.Children.Add(baseline);
        AutomationProperties.SetName(_chart, F("Umsatz {0}, Ausgaben {1} im Jahr {2}", "Revenue {0}, expenses {1} in {2}", BillCells.Money(overview.Revenue), BillCells.Money(overview.Expenses), overview.Year));
    }

    private static Control Bar(decimal value, decimal highest, double maxHeight, string brush, string tip)
    {
        var height = value <= 0 ? 0 : Math.Max(3, (double)(value / highest) * maxHeight);
        var bar = new Border { Width = 14, Height = height, CornerRadius = new CornerRadius(4, 4, 0, 0), VerticalAlignment = VerticalAlignment.Bottom }.Use(Border.BackgroundProperty, brush);

        // the hit target is the whole column of the bar, not only the bar
        var target = new Panel { Width = 16, Height = maxHeight, Background = Brushes.Transparent, Children = { bar } };
        ToolTip.SetTip(target, tip);
        ToolTip.SetShowDelay(target, 100);
        return target;
    }

    private static Control Legend()
    {
        static Control Entry(string brush, string text) => new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, VerticalAlignment = VerticalAlignment.Center }.Use(Shape.FillProperty, brush), Ui.Text(text, "MatText.Muted", MatTokens.Type.FsSm) },
        };

        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, Children = { Entry("Mat.Accent", T("Umsatz netto", "Net revenue")), Entry("Mat.TextFaint", T("Ausgaben", "Expenses")) } };
    }

    private Control TodoRow(string icon, string text, string action, Action go)
    {
        var button = Ui.Button("chevron-right", action);
        button.Click += (_, _) => go();
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var symbol = new MatIcon { Icon = icon, Size = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        return new DockPanel { Children = { Ui.Docked(symbol, Dock.Left), Ui.Docked(button, Dock.Right), label } };
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, FontSize = MatTokens.Type.FsMd };

    private static Control Spaced(Control tile)
    {
        tile.Margin = new Thickness(0, 0, 12, 0);
        return tile;
    }
}
