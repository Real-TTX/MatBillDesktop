using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatBill.Controls;
using MatBill.Core.Business;
using MatBill.Core.Infrastructure;
using MatBill.Core.Models;
using MatBill.Dialogs;

namespace MatBill.Pages;

/// <summary>
/// The invoices (with their cancellations) or the quotes of the library: a toolbar with search, state and year above, the list, the actions below from
/// positive to negative (Neu, Öffnen, Duplizieren, PDF speichern … – a draft can be deleted, with a gap), the pages below right.
/// </summary>
public sealed class DocumentsPage : UserControl
{
    private readonly bool _quotes;
    private readonly PageFrame _frame;
    private readonly EntryList<BillDocument> _list;
    private readonly ComboBox _state;
    private readonly ComboBox _year;
    private readonly Button _new;
    private readonly Button _open = Ui.Button("folder-open", T("Öffnen", "Open"));
    private readonly Button _copy = Ui.Button("copy", T("Duplizieren", "Duplicate"));
    private readonly Button _pdf = Ui.Button("download", T("PDF speichern …", "Save PDF …"));
    private readonly Button _delete = Ui.Button("trash", T("Entwurf löschen", "Delete draft"), "MatButton.Danger");
    private readonly DocumentFilter[] _filters;
    private IReadOnlyList<int> _years = [];

    public DocumentsPage(bool quotes)
    {
        _quotes = quotes;
        _frame = new PageFrame(quotes ? T("Angebote", "Quotes") : T("Rechnungen", "Invoices"), quotes
            ? T("Angebote an deine Kunden – ausgestellt, angenommen oder abgelehnt, und mit einem Klick zur Rechnung.",
                "Quotes to your customers – issued, accepted or declined, and turned into an invoice with one click.")
            : T("Deine Rechnungen und Stornorechnungen. Ein Entwurf lässt sich ändern; ausgestellt sind Nummer, Datum und PDF fest.",
                "Your invoices and cancellation invoices. A draft can be changed; once issued, its number, date and PDF are fixed."));
        _new = Ui.Button("plus", quotes ? T("Neues Angebot", "New quote") : T("Neue Rechnung", "New invoice"), "MatButton.Primary");
        _list = new EntryList<BillDocument>(quotes ? T("Angebote suchen", "Search quotes") : T("Rechnungen suchen", "Search invoices"), quotes ? T("Angebote", "Quotes") : T("Rechnungen", "Invoices"),
            () => DocumentService.List(_quotes, Filter, Year), Matches, document => document.Id);
        _filters = quotes
            ? [DocumentFilter.All, DocumentFilter.Drafts, DocumentFilter.Open, DocumentFilter.Accepted, DocumentFilter.Declined]
            : [DocumentFilter.All, DocumentFilter.Drafts, DocumentFilter.Open, DocumentFilter.Overdue, DocumentFilter.Paid, DocumentFilter.Cancelled];
        _state = _list.Toolbar.AddChoice(T("Zustand", "Status"), quotes
            ? [T("Alle Zustände", "All statuses"), T("Entwürfe", "Drafts"), T("Offen", "Open"), T("Angenommen", "Accepted"), T("Abgelehnt", "Declined")]
            : [T("Alle Zustände", "All statuses"), T("Entwürfe", "Drafts"), T("Offen", "Open"), T("Überfällig", "Overdue"), T("Bezahlt", "Paid"), T("Storniert", "Cancelled")], 170);
        _year = _list.Toolbar.AddChoice(T("Jahr", "Year"), [T("Alle Jahre", "All years")], 130);
        var sort = _list.Toolbar.AddChoice(T("Sortierung", "Sort"), [T("Neueste zuerst", "Newest first"), T("Älteste zuerst", "Oldest first"), T("Betrag", "Amount"), T("Kunde", "Customer")], 160);
        _list.Arrange = entries => sort.SelectedIndex switch
        {
            1 => entries.OrderBy(document => document.Date).ThenBy(document => document.Number, StringComparer.Ordinal),
            2 => entries.OrderByDescending(document => document.GrossTotal),
            3 => entries.OrderBy(document => document.Recipient.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => entries,
        };
        _list.Table
            .AddColumn(T("Nummer", "Number"), "160", Number)
            .AddColumn(T("Kunde", "Customer"), "3*", document => DataTable<BillDocument>.TextCell(document.Recipient.Name.Length > 0 ? document.Recipient.Name : "–"))
            .AddColumn(T("Datum", "Date"), "110", document => DataTable<BillDocument>.TextCell(BillCells.Date(document.Date), "Mat.TextMuted"))
            .AddColumn(quotes ? T("Gültig bis", "Valid until") : T("Fällig", "Due"), "110", document => DataTable<BillDocument>.TextCell(BillCells.Date(quotes ? document.ValidUntil : document.DueDate), "Mat.TextMuted"))
            .AddColumn(T("Betrag", "Amount"), "130", document => DataTable<BillDocument>.TextCell(BillCells.Money(document.GrossTotal), isStrong: true), alignRight: true)
            .AddColumn(T("Zustand", "Status"), "170", document => BillCells.Pill(document));
        _list.Table.EmptyText = quotes ? T("Noch kein Angebot – lege eines an.", "No quotes yet – create one.") : T("Noch keine Rechnung – lege eine an.", "No invoices yet – create one.");
        _list.Table.ItemActivated += (_, document) => Ui.MainOf(this)?.ShowDocumentForm(document.Id, null, null);
        _list.Table.SelectionChanged += (_, _) => UpdateActions();
        _new.Click += (_, _) => Ui.MainOf(this)?.ShowDocumentForm(null, _quotes ? DocumentType.Quote : DocumentType.Invoice, null);
        _open.Click += (_, _) =>
        {
            if (_list.Table.SelectedItem is { } document)
            {
                Ui.MainOf(this)?.ShowDocumentForm(document.Id, null, null);
            }
        };
        _copy.Click += (_, _) =>
        {
            if (_list.Table.SelectedItem is { } document)
            {
                Ui.MainOf(this)?.ShowDocumentCopy(DocumentService.CopyOf(document));
            }
        };
        _pdf.Click += async (_, _) =>
        {
            if (_list.Table.SelectedItem is { } document)
            {
                await DocumentForm.SavePdfAsync(this, _frame.Message, document);
            }
        };
        _delete.Click += async (_, _) =>
        {
            if (_list.Table.SelectedItem is { IsDraft: true } document && await DocumentForm.ConfirmDeleteAsync(this, document))
            {
                await PageActions.RunAsync(_frame.Message, () => DocumentService.DeleteDraftAsync(document.Id), T("Der Entwurf liegt im Papierkorb der Bibliothek.", "The draft is in the library’s trash."));
                Refresh();
            }
        };
        ActionBar.SetSeparated(_delete, true);
        _frame.SetToolbar(_list.Toolbar);
        _frame.Body = _list.Table;
        _frame.SetFooter(new ActionBar { Children = { _new, _open, _copy, _pdf, _delete } }, _list.Pager);
        Content = _frame;
        Ui.WhileShown(this, () => LibraryService.Changed += OnChanged, () => LibraryService.Changed -= OnChanged, Refresh);
    }

    internal DataTable<BillDocument> Table => _list.Table;

    internal Button NewButton => _new;

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    /// <summary>Shows one year (from the Ablage of the menu), or every year with null.</summary>
    public void ShowYear(int? year)
    {
        RefreshYears();
        _year.SelectedIndex = year is { } chosen && _years.Contains(chosen) ? _years.ToList().IndexOf(chosen) + 1 : 0;
        Refresh();
    }

    /// <summary>Shows the documents of one state (from the overview), every year.</summary>
    public void ShowFilter(DocumentFilter filter)
    {
        _state.SelectedIndex = Math.Max(0, Array.IndexOf(_filters, filter));
        ShowYear(null);
    }

    /// <summary>Chooses a document in the list (after saving it).</summary>
    public void Choose(Guid id)
    {
        _list.ChosenKey = id;
        Refresh();
    }

    public void Refresh()
    {
        RefreshYears();
        _list.Refresh();
        UpdateActions();
    }

    private DocumentFilter Filter => _filters[Math.Clamp(_state.SelectedIndex, 0, _filters.Length - 1)];

    private int? Year => _year.SelectedIndex > 0 && _year.SelectedIndex <= _years.Count ? _years[_year.SelectedIndex - 1] : null;

    private void RefreshYears()
    {
        var years = DocumentService.Years();
        if (years.SequenceEqual(_years))
        {
            return;
        }

        var chosen = Year;
        _years = years;
        _year.ItemsSource = new[] { T("Alle Jahre", "All years") }.Concat(years.Select(year => year.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
        _year.SelectedIndex = chosen is { } year && years.Contains(year) ? years.ToList().IndexOf(year) + 1 : 0;
    }

    private void OnChanged(object? sender, EventArgs e) => Ui.Post(Refresh);

    private void UpdateActions()
    {
        var chosen = _list.Table.SelectedItem;
        var writable = LibraryService.CanWrite;
        _new.IsEnabled = writable;
        _open.IsEnabled = _pdf.IsEnabled = chosen is not null;
        _copy.IsEnabled = chosen is not null && writable;
        _delete.IsEnabled = chosen is { IsDraft: true } && writable && !AccessPolicy.IsDeleteDisabled;
    }

    private static bool Matches(BillDocument document, string search) =>
        EntryList<BillDocument>.Has(document.Number, search) || EntryList<BillDocument>.Has(document.Recipient.Name, search) || EntryList<BillDocument>.Has(document.Title, search)
        || document.Lines.Any(line => EntryList<BillDocument>.Has(line.Name, search)) || EntryList<BillDocument>.Has(BillCells.Money(document.GrossTotal), search);

    private static Control Number(BillDocument document)
    {
        var number = new TextBlock { Text = BillCells.Title(document), FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        var kind = new TextBlock { Text = document.Type == DocumentType.Cancellation ? F("Storno zu {0}", "Cancels {0}", document.CancelsNumber) : document.Title, FontSize = MatTokens.Type.FsXs, TextTrimming = TextTrimming.CharacterEllipsis }.Themed("MatText.Muted");
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { number, kind } };
    }
}
