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
/// One invoice, cancellation or quote. A draft is a form in tabs – Dokument (recipient, dates, positions), Texte, Vorschau (the paper as the PDF draws it) –
/// with Speichern, Ausstellen, Zurück and, apart, Löschen. An issued document is read: its paper, its payments (an invoice), its history, and the actions
/// that are left (PDF, e-invoice, payment, answer of a quote, cancel). Only the fields that matter for the type show.
/// </summary>
public sealed class DocumentForm : UserControl
{
    private readonly PageFrame _frame = new(T("Rechnung", "Invoice"));
    private readonly FormFields _fields = new();
    private readonly TabControl _tabs = new();
    private readonly TabItem _documentTab = new() { Header = T("Dokument", "Document") };
    private readonly TabItem _textsTab = new() { Header = T("Texte", "Texts") };
    private readonly TabItem _previewTab = new() { Header = T("Vorschau", "Preview") };
    private readonly TabItem _paymentsTab = new() { Header = T("Zahlungen", "Payments") };
    private readonly TabItem _historyTab = new() { Header = T("Verlauf", "History") };

    // the draft
    private readonly Button _chooseCustomer = Ui.Button("users", T("Kunde wählen …", "Choose customer …"));
    private readonly TextBlock _customerText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    private readonly TextBox _recipientName = new();
    private readonly TextBox _recipientContact = new();
    private readonly TextBox _recipientStreet = new();
    private readonly TextBox _recipientPostalCode = new();
    private readonly TextBox _recipientCity = new();
    private readonly TextBox _recipientCountry = new();
    private readonly TextBox _recipientEmail = new();
    private readonly TextBox _title = new();
    private readonly TextBox _date = new() { Watermark = T("TT.MM.JJJJ", "DD.MM.YYYY") };
    private readonly TextBox _serviceFrom = new() { Watermark = T("TT.MM.JJJJ", "DD.MM.YYYY") };
    private readonly TextBox _serviceTo = new() { Watermark = T("leer: ein Tag", "empty: one day") };
    private readonly TextBox _paymentTerm = new();
    private readonly TextBox _validUntil = new() { Watermark = T("TT.MM.JJJJ", "DD.MM.YYYY") };
    private readonly TextBox _buyerReference = new();
    private readonly StackPanel _invoiceFields = new() { Spacing = 4 };
    private readonly StackPanel _quoteFields = new() { Spacing = 4 };
    private readonly LineEditor _lines = new();
    private readonly TextBox _intro = MultiLine();
    private readonly TextBox _terms = MultiLine();
    private readonly TextBox _closing = MultiLine();
    private readonly TextBox _note = MultiLine();
    private readonly MatFormField _termsField;
    private readonly PaperView _paper = new();
    private readonly Control _draftBody;

    // the issued document
    private readonly PaperView _issuedPaper = new();
    private readonly InfoBar _issuedNote = new();
    private readonly DockPanel _issuedView;
    private readonly DataTable<Payment> _payments = new(T("Zahlungen", "Payments"));
    private readonly TextBox _paymentDate = new() { Watermark = T("TT.MM.JJJJ", "DD.MM.YYYY") };
    private readonly TextBox _paymentAmount = new();
    private readonly ComboBox _paymentMethod = new() { MinWidth = 170, ItemsSource = PaymentMethods.Select(MethodLabel).ToList(), SelectedIndex = 0 };
    private readonly TextBox _paymentNote = new();

    /// <summary>The ways of a payment as they are stored (German, data of the library); the UI shows them by <see cref="MethodLabel"/>.</summary>
    private static readonly string[] PaymentMethods = ["Überweisung", "Bar", "Lastschrift", "PayPal", "Karte", "Verrechnung"];
    private readonly Button _addPayment = Ui.Button("plus", T("Zahlung erfassen", "Record payment"), "MatButton.Primary");
    private readonly Button _removePayment = Ui.Button("undo", T("Zahlung zurücknehmen", "Undo payment"), "MatButton.Danger");
    private readonly TextBlock _paymentSummary = new() { FontWeight = FontWeight.SemiBold };
    private readonly StackPanel _paymentEntry = new() { Spacing = 4 };
    private readonly StackPanel _history = new() { Spacing = 6 };

    // the actions
    private readonly Button _save = Ui.Button("save", T("Speichern", "Save"), "MatButton.Primary");
    private readonly Button _issue = Ui.Button("check", T("Ausstellen", "Issue"));
    private readonly Button _openPdf = Ui.Button("file-text", T("PDF öffnen", "Open PDF"), "MatButton.Primary");
    private readonly Button _savePdf = Ui.Button("download", T("PDF speichern …", "Save PDF …"));
    private readonly Button _xml = Ui.Button("code", T("E-Rechnung …", "E-invoice …"));
    private readonly Button _mail = Ui.Button("mail", T("Per Mail senden …", "Send by email …"));
    private readonly Button _sent = Ui.Button("check", T("Als versendet", "Mark as sent"));
    private readonly Button _accept = Ui.Button("check-circle", T("Angenommen", "Accepted"));
    private readonly Button _decline = Ui.Button("x-circle", T("Abgelehnt", "Declined"));
    private readonly Button _reopen = Ui.Button("refresh", T("Wieder offen", "Reopen"));
    private readonly Button _toInvoice = Ui.Button("file-text", T("In Rechnung übernehmen", "Turn into invoice"));
    private readonly Button _duplicate = Ui.Button("copy", T("Duplizieren", "Duplicate"));
    private readonly Button _back = Ui.Button("back", T("Zurück", "Back"));
    private readonly Button _delete = Ui.Button("trash", T("Löschen", "Delete"), "MatButton.Danger");
    private readonly Button _cancel = Ui.Button("x-circle", T("Stornieren …", "Cancel invoice …"), "MatButton.Danger");

    private readonly Button _openInMatBill;

    private BillDocument _document = new();

    /// <summary>An action of the form runs: a second click (on the same or another button) waits for nothing and does nothing – it would start from the state before.</summary>
    private bool _busy;
    private bool _isLoading;
    private bool _isDirty;

    public DocumentForm()
    {
        _openInMatBill = OpenInMatBill.Create(() => _document);
        foreach (var (box, name) in new (Control, string)[]
        {
            (_recipientName, T("Empfänger", "Recipient")), (_recipientContact, T("Ansprechpartner", "Contact person")), (_recipientStreet, T("Straße", "Street")),
            (_recipientPostalCode, T("PLZ", "Postal code")), (_recipientCity, T("Ort", "City")), (_recipientCountry, T("Land", "Country")), (_recipientEmail, T("E-Mail", "Email")),
            (_title, T("Titel", "Title")), (_date, T("Datum", "Date")), (_serviceFrom, T("Leistung ab", "Service from")), (_serviceTo, T("Leistung bis", "Service until")),
            (_paymentTerm, T("Zahlungsziel in Tagen", "Payment terms in days")), (_validUntil, T("Gültig bis", "Valid until")), (_buyerReference, T("Ihre Referenz", "Your reference")),
            (_intro, T("Einleitung", "Introduction")), (_terms, T("Bedingungen", "Conditions")), (_closing, T("Schlusstext", "Closing text")), (_note, T("Notiz", "Note")),
            (_paymentDate, T("Datum der Zahlung", "Payment date")), (_paymentAmount, T("Betrag", "Amount")), (_paymentMethod, T("Zahlungsart", "Payment method")),
            (_paymentNote, T("Notiz zur Zahlung", "Payment note")),
        })
        {
            AutomationProperties.SetName(box, name);
            if (box is TextBox text)
            {
                text.TextChanged += (_, _) => MarkDirty();
            }
        }

        _lines.Changed += (_, _) => MarkDirty();
        _lines.ProductsRequested += async (_, _) => await AddProductsAsync();
        _chooseCustomer.Click += async (_, _) => await ChooseCustomerAsync();
        _customerText.Themed("MatText.Muted");

        var customerRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { _chooseCustomer, _customerText }, Margin = new Thickness(0, 0, 0, 8) };
        var recipient = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                FormFields.Section(T("Empfänger", "Recipient"), isFirst: true),
                customerRow,
                FormFields.Pair(_fields.Add("Recipient", T("Name", "Name"), _recipientName, tab: _documentTab), _fields.Add("Contact", T("Ansprechpartner", "Contact person"), _recipientContact, tab: _documentTab)),
                _fields.Add("Street", T("Straße und Hausnummer", "Street and number"), _recipientStreet, tab: _documentTab),
                FormFields.Pair(_fields.Add("PostalCode", T("PLZ", "Postal code"), _recipientPostalCode, tab: _documentTab), _fields.Add("City", T("Ort", "City"), _recipientCity, tab: _documentTab)),
                FormFields.Pair(_fields.Add("Country", T("Land", "Country"), _recipientCountry, tab: _documentTab), _fields.Add("Email", T("E-Mail", "Email"), _recipientEmail, tab: _documentTab)),
            },
        };
        _invoiceFields.Children.Add(FormFields.Pair(
            _fields.Add(nameof(BillDocument.ServiceFrom), T("Leistungsdatum (ab)", "Service date (from)"), _serviceFrom, T("Eine deutsche Rechnung nennt das Datum der Leistung.", "A German invoice states the date of the service."), _documentTab),
            _fields.Add(nameof(BillDocument.ServiceTo), T("Leistung bis", "Service until"), _serviceTo, T("Für einen Leistungszeitraum.", "For a service period."), _documentTab)));
        _invoiceFields.Children.Add(FormFields.Pair(
            _fields.Add(nameof(BillDocument.PaymentTermDays), T("Zahlungsziel (Tage)", "Payment terms (days)"), _paymentTerm, T("0 = sofort fällig.", "0 = due immediately."), _documentTab),
            _fields.Add(nameof(BillDocument.BuyerReference), T("Ihre Referenz / Leitweg-ID", "Your reference / Leitweg-ID"), _buyerReference, T("Steht in der E-Rechnung (BT-10).", "Appears in the e-invoice (BT-10)."), _documentTab)));
        _quoteFields.Children.Add(_fields.Add(nameof(BillDocument.ValidUntil), T("Gültig bis", "Valid until"), _validUntil, tab: _documentTab));
        var facts = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                FormFields.Section(T("Dokument", "Document")),
                FormFields.Pair(_fields.Add(nameof(BillDocument.Title), T("Titel", "Title"), _title, tab: _documentTab), _fields.Add(nameof(BillDocument.Date), T("Datum", "Date"), _date, T("Beim Ausstellen wird es heute.", "Becomes today when issued."), _documentTab)),
                _invoiceFields,
                _quoteFields,
                FormFields.Section(T("Positionen", "Line items")),
                _lines,
            },
        };
        _documentTab.Content = PageFrame.FormBody(new StackPanel { Spacing = 8, Children = { recipient, facts } }, 1100);

        _termsField = _fields.Add(nameof(BillDocument.Terms), T("Zahlungsbedingungen", "Payment conditions"), _terms, T("{Days} = Tage des Zahlungsziels, {DueDate} = Fälligkeit.", "{Days} = days of the payment terms, {DueDate} = due date."), _textsTab);
        _textsTab.Content = PageFrame.FormBody(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                _fields.Add(nameof(BillDocument.IntroText), T("Einleitung", "Introduction"), _intro, tab: _textsTab),
                _termsField,
                _fields.Add(nameof(BillDocument.ClosingText), T("Schlusstext", "Closing text"), _closing, tab: _textsTab),
                _fields.Add(nameof(BillDocument.Note), T("Interne Notiz", "Internal note"), _note, T("Nur für dich und deine Kollegen – steht nie auf dem Papier.", "Only for you and your colleagues – never printed on the document."), _textsTab),
            },
        }, 900);
        _previewTab.Content = _paper;
        _tabs.SelectionChanged += async (_, _) =>
        {
            if (_tabs.SelectedItem == _previewTab && _document.IsDraft)
            {
                await _paper.ShowAsync(() => DocumentService.PreviewAsync(Gather()));
            }
        };

        // the payments of an issued invoice
        _payments
            .AddColumn(T("Datum", "Date"), "120", payment => DataTable<Payment>.TextCell(BillCells.Date(payment.Date)))
            .AddColumn(T("Art", "Method"), "2*", payment => DataTable<Payment>.TextCell(MethodLabel(payment.Method)))
            .AddColumn(T("Notiz", "Note"), "3*", payment => DataTable<Payment>.TextCell(payment.Note, "Mat.TextMuted"))
            .AddColumn(T("Betrag", "Amount"), "140", payment => DataTable<Payment>.TextCell(BillCells.Money(payment.Amount), isStrong: true), alignRight: true);
        _payments.EmptyText = T("Noch keine Zahlung.", "No payments yet.");
        _payments.MinHeight = 140;
        _payments.SelectionChanged += (_, _) => _removePayment.IsEnabled = _payments.SelectedItem is not null && LibraryService.CanWrite;
        _addPayment.Click += async (_, _) => await OnceAsync(AddPaymentAsync);
        _removePayment.Click += async (_, _) => await OnceAsync(RemovePaymentAsync);
        ActionBar.SetSeparated(_removePayment, true);
        _paymentEntry.Children.Add(FormFields.Section(T("Zahlung erfassen", "Record payment")));
        _paymentEntry.Children.Add(FormFields.Pair(_fields.Add(nameof(Payment.Date), T("Datum", "Date"), _paymentDate, tab: _paymentsTab), _fields.Add(nameof(Payment.Amount), T("Betrag (€)", "Amount (€)"), _paymentAmount, tab: _paymentsTab)));
        _paymentEntry.Children.Add(FormFields.Pair(_fields.Add("Method", T("Zahlungsart", "Payment method"), _paymentMethod, tab: _paymentsTab), _fields.Add("PaymentNote", T("Notiz", "Note"), _paymentNote, tab: _paymentsTab)));
        _paymentsTab.Content = PageFrame.FormBody(new StackPanel
        {
            Spacing = 10,
            Children = { _paymentSummary, _payments, new ActionBar { Children = { _addPayment, _removePayment } }, _paymentEntry },
        }, 900);
        _historyTab.Content = PageFrame.FormBody(_history, 900);

        _tabs.Items.Add(_documentTab);
        _tabs.Items.Add(_textsTab);
        _tabs.Items.Add(_previewTab);
        _tabs.Items.Add(_paymentsTab);
        _tabs.Items.Add(_historyTab);
        _draftBody = _tabs;

        _save.IsDefault = true;
        _save.Click += async (_, _) => await OnceAsync(SaveAsync);
        _issue.Click += async (_, _) => await OnceAsync(IssueAsync);
        _openPdf.Click += async (_, _) => await PageActions.RunAsync(_frame.Message, async () => await PageActions.OpenBytesAsync(await DocumentService.PdfAsync(_document), DocumentService.FileNameOf(_document, ".pdf")));
        _savePdf.Click += async (_, _) => await SavePdfAsync(this, _frame.Message, _document);
        _xml.Click += async (_, _) => await SaveXmlAsync();
        _mail.Click += async (_, _) => await OnceAsync(MailAsync);
        _sent.Click += async (_, _) => await OnceAsync(() => ActAsync(() => DocumentService.MarkSentAsync(_document.Id), T("Als versendet vermerkt.", "Marked as sent.")));
        _accept.Click += async (_, _) => await OnceAsync(() => ActAsync(() => DocumentService.SetQuoteStatusAsync(_document.Id, DocumentStatus.Accepted), T("Das Angebot ist angenommen.", "The quote is accepted.")));
        _decline.Click += async (_, _) => await OnceAsync(() => ActAsync(() => DocumentService.SetQuoteStatusAsync(_document.Id, DocumentStatus.Declined), T("Das Angebot ist abgelehnt.", "The quote is declined.")));
        _reopen.Click += async (_, _) => await OnceAsync(() => ActAsync(() => DocumentService.SetQuoteStatusAsync(_document.Id, DocumentStatus.Open), T("Das Angebot ist wieder offen.", "The quote is open again.")));
        _toInvoice.Click += async (_, _) =>
        {
            BillDocument? invoice = null;
            if (await PageActions.RunAsync(_frame.Message, async () => invoice = await DocumentService.InvoiceQuoteAsync(_document.Id)) && invoice is not null)
            {
                Load(invoice.Id, null, null);
                _frame.Message.Show(F("Der Rechnungsentwurf aus Angebot {0} ist angelegt. Prüfe ihn und stelle ihn aus.", "The draft invoice from quote {0} has been created. Check it and issue it.",
                    DocumentService.Find(invoice.QuoteId ?? Guid.Empty)?.Number), InfoSeverity.Success);
            }
        };
        _duplicate.Click += (_, _) => LoadCopy(DocumentService.CopyOf(_document));
        _back.Click += (_, _) => Ui.MainOf(this)?.GoBack();
        _delete.Click += async (_, _) =>
        {
            if (await ConfirmDeleteAsync(this, _document) && await PageActions.RunAsync(_frame.Message, () => DocumentService.DeleteDraftAsync(_document.Id)))
            {
                Closed?.Invoke(null);
            }
        };
        _cancel.Click += async (_, _) => await OnceAsync(CancelAsync);
        ActionBar.SetSeparated(_delete, true);
        ActionBar.SetSeparated(_cancel, true);
        _frame.Body = _draftBody;

        // one row for every state: what does not fit the document shows not (UpdateActions)
        _frame.SetFooter(new ActionBar { Children = { _save, _issue, _openPdf, _savePdf, _xml, _mail, _sent, _accept, _decline, _reopen, _toInvoice, _duplicate, _back, _openInMatBill, _delete, _cancel } });
        _issuedView = new DockPanel { Children = { Ui.Docked(_issuedNote, Dock.Top), _issuedPaper } };
        Content = _frame;
    }

    /// <summary>Called with the saved document (null after deleting it) when the form is done.</summary>
    public Action<BillDocument?>? Closed { get; set; }

    internal BillDocument Document => _document;

    internal LineEditor LineEditor => _lines;

    internal TabControl Tabs => _tabs;

    internal TextBox RecipientBox => _recipientName;

    internal TextBox CityBox => _recipientCity;

    internal Button SaveButton => _save;

    internal Button IssueButton => _issue;

    internal Button AddPaymentButton => _addPayment;

    internal TextBox PaymentAmountBox => _paymentAmount;

    internal Button CancelButton => _cancel;

    internal Button OpenInMatBillButton => _openInMatBill;

    internal InfoBar Message => _frame.Message;

    /// <summary>An action of the form is under way (tests wait for its end).</summary>
    internal bool IsBusy => _busy;

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    /// <summary>A document (null: a new one of <paramref name="type"/>, for <paramref name="customerId"/> when given).</summary>
    public void Load(Guid? id, DocumentType? type, Guid? customerId)
    {
        var document = id is { } known ? DocumentService.Find(known) : null;
        Show(document ?? DocumentService.New(type ?? DocumentType.Invoice, customerId));
    }

    /// <summary>A new draft with the content of another document (Duplizieren).</summary>
    public void LoadCopy(BillDocument copy)
    {
        Show(copy);
        _frame.Message.Show(T("Eine Kopie als neuer Entwurf – noch nicht gespeichert.", "A copy as a new draft – not saved yet."), InfoSeverity.Info);
    }

    /// <summary>Whether the draft has changes that are not saved.</summary>
    public bool IsDirty => _isDirty;

    private void Show(BillDocument document)
    {
        _isLoading = true;
        _document = document;
        _fields.Clear();
        _frame.Message.Hide();
        var noun = document.Type switch { DocumentType.Quote => T("Angebot", "Quote"), DocumentType.Cancellation => T("Stornorechnung", "Cancellation invoice"), _ => T("Rechnung", "Invoice") };
        var newTitle = document.Type switch
        {
            DocumentType.Quote => T("Neues Angebot", "New quote"),
            DocumentType.Cancellation => T("Neue Stornorechnung", "New cancellation invoice"),
            _ => T("Neue Rechnung", "New invoice"),
        };
        _frame.TitleText.Text = document.IsDraft ? (document.Revision == 0 ? newTitle : F("{0} (Entwurf)", "{0} (draft)", noun)) : $"{noun} {document.Number}";
        _frame.Subtitle = document.IsDraft
            ? document.Recipient.Name.Length > 0 ? F("an {0}", "to {0}", document.Recipient.Name) : ""
            : $"{document.Recipient.Name} · {BillCells.Date(document.Date)} · {BillCells.Money(document.GrossTotal)} · {BillCells.StateOf(document).Text}";
        if (document.IsDraft)
        {
            ShowDraft(document);
        }
        else
        {
            ShowIssued(document);
        }

        _isLoading = false;
        _isDirty = false;
        UpdateActions();
    }

    private void ShowDraft(BillDocument document)
    {
        var company = CompanyService.Get();
        _frame.Body = _draftBody;
        _previewTab.Header = T("Vorschau", "Preview");
        _previewTab.Content = _paper;
        _documentTab.IsVisible = _textsTab.IsVisible = _previewTab.IsVisible = true;
        _paymentsTab.IsVisible = false;
        _historyTab.IsVisible = document.Revision > 0;
        if (document.Revision > 0)
        {
            ShowHistory(document);
        }

        _customerText.Text = document.CustomerId is { } id && CustomerService.Find(id) is { } customer ? $"{customer.Number} {customer.Name}".Trim() : T("Kein Kunde gewählt – oder trage den Empfänger ein.", "No customer chosen – or enter the recipient.");
        _recipientName.Text = document.Recipient.Name;
        _recipientContact.Text = document.Recipient.Contact;
        _recipientStreet.Text = document.Recipient.Street;
        _recipientPostalCode.Text = document.Recipient.PostalCode;
        _recipientCity.Text = document.Recipient.City;
        _recipientCountry.Text = document.Recipient.Country;
        _recipientEmail.Text = document.Recipient.Email;
        _title.Text = document.Title;
        _date.Text = BillCells.Date(document.Date);
        _serviceFrom.Text = document.ServiceFrom is { } from ? BillCells.Date(from) : "";
        _serviceTo.Text = document.ServiceTo is { } to ? BillCells.Date(to) : "";
        _paymentTerm.Text = document.PaymentTermDays.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _validUntil.Text = document.ValidUntil is { } valid ? BillCells.Date(valid) : "";
        _buyerReference.Text = document.BuyerReference;
        _invoiceFields.IsVisible = !document.IsQuote;
        _quoteFields.IsVisible = document.IsQuote;
        _termsField.Label = document.IsQuote ? T("Bedingungen", "Conditions") : T("Zahlungsbedingungen", "Payment conditions");
        _termsField.Hint = document.IsQuote ? T("{ValidUntil} = Gültig bis.", "{ValidUntil} = valid until.") : T("{Days} = Tage des Zahlungsziels, {DueDate} = Fälligkeit.", "{Days} = days of the payment terms, {DueDate} = due date.");
        _lines.TaxExempt = company.SmallBusiness;
        _lines.DefaultTaxRate = company.DefaultTaxRate;
        _lines.IsReadOnly = false;
        _lines.SetLines(document.Lines);
        _intro.Text = document.IntroText;
        _terms.Text = document.Terms;
        _closing.Text = document.ClosingText;
        _note.Text = document.Note;
        _paper.Clear();
        _tabs.SelectedItem = _documentTab;
        if (!LibraryService.CanWrite)
        {
            _frame.Message.Show(T("Diese Bibliothek kann nur gelesen werden.", "This library is read only."), InfoSeverity.Info);
        }
        else if (company.Missing.Count > 0 && !LibraryService.IsServer)
        {
            _frame.Message.Show(F("Zum Ausstellen fehlt in den Firmendaten noch: {0} (Firma).", "To issue, the company data still lacks: {0} (Company).", string.Join(", ", company.Missing)), InfoSeverity.Warning);
        }
    }

    private void ShowIssued(BillDocument document)
    {
        _frame.Body = _tabs;
        _documentTab.IsVisible = _textsTab.IsVisible = false;
        _paymentsTab.IsVisible = document.Type == DocumentType.Invoice;
        _historyTab.IsVisible = true;
        _previewTab.IsVisible = true;
        _previewTab.Header = T("Dokument", "Document");
        _previewTab.Content = _issuedView;
        _issuedNote.Show(document.Status == DocumentStatus.Cancelled
            ? F("Storniert am {0}{1}. Die Stornorechnung steht in der Liste.", "Cancelled on {0}{1}. The cancellation invoice is in the list.",
                document.CancelledAt is { } cancelledAt ? BillCells.Date(DateOnly.FromDateTime(cancelledAt.ToLocalTime().DateTime)) : "",
                document.CancelReason.Length > 0 ? $" – {document.CancelReason}" : "")
            : T("So wurde das Dokument ausgestellt. „PDF öffnen“ zeigt das gespeicherte PDF, wie es der Kunde bekommt.",
                "This is how the document was issued. “Open PDF” shows the saved PDF as the customer gets it."), document.Status == DocumentStatus.Cancelled ? InfoSeverity.Warning : InfoSeverity.Info);
        _ = _issuedPaper.ShowAsync(() => DocumentService.PreviewAsync(document));
        ShowPayments(document);
        ShowHistory(document);
        _tabs.SelectedItem = _previewTab;
    }

    private void ShowPayments(BillDocument document)
    {
        _payments.SetItems(document.Payments, payment => payment.Id, selectFirst: false);
        _paymentSummary.Text = document.Status == DocumentStatus.Paid
            ? F("Bezahlt am {0} – {1}", "Paid on {0} – {1}", BillCells.Date(document.PaidDate), BillCells.Money(document.PaidAmount))
            : F("Bezahlt {0} von {1} · offen {2}", "Paid {0} of {1} · {2} outstanding", BillCells.Money(document.PaidAmount), BillCells.Money(document.GrossTotal), BillCells.Money(document.OpenAmount));
        _paymentEntry.IsVisible = _addPayment.IsVisible = document.Status == DocumentStatus.Open && LibraryService.CanWrite;
        _paymentDate.Text = BillCells.Date(AppClock.Today);
        _paymentAmount.Text = BillCells.Edit(document.OpenAmount);
        _paymentNote.Text = "";
        _removePayment.IsVisible = document.Payments.Count > 0 && document.Status != DocumentStatus.Cancelled;
        _removePayment.IsEnabled = false;
    }

    private void ShowHistory(BillDocument document)
    {
        _history.Children.Clear();
        var entries = DocumentService.HistoryOf(document.Id);
        if (entries.Count == 0)
        {
            _history.Children.Add(Ui.Text(LibraryService.IsServer ? T("Den Verlauf führt MatBill (Aktivitätsprotokoll).", "MatBill keeps the history (activity log).") : T("Noch kein Eintrag.", "No entries yet."), "MatText.Muted"));
            return;
        }

        foreach (var entry in entries.Reverse())
        {
            var when = new TextBlock { Text = Formats.When(entry.Time), Width = 170 }.Themed("MatText.Muted");
            var what = new TextBlock { Text = entry.Summary ?? entry.Change.ToString(), FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap };
            var who = new TextBlock { Text = entry.Device ?? "", Margin = new Thickness(12, 0, 0, 0) }.Themed("MatText.Muted");
            _history.Children.Add(new DockPanel { Children = { Ui.Docked(when, Dock.Left), Ui.Docked(who, Dock.Right), what } });
        }
    }

    private void UpdateActions()
    {
        var writable = LibraryService.CanWrite;
        var document = _document;
        var draft = document.IsDraft;
        var invoice = document.Type == DocumentType.Invoice;
        var quote = document.IsQuote;
        _save.IsVisible = _issue.IsVisible = draft;
        _save.IsEnabled = _issue.IsEnabled = writable;
        _delete.IsVisible = draft && document.Revision > 0;
        _delete.IsEnabled = writable && !AccessPolicy.IsDeleteDisabled;
        _openPdf.IsVisible = _savePdf.IsVisible = !draft;
        _xml.IsVisible = !draft && document.IsInvoice;
        _sent.IsVisible = !draft && document.SentAt is null && document.Status is not DocumentStatus.Cancelled;
        _mail.IsVisible = !draft && document.Status is not DocumentStatus.Cancelled;
        _accept.IsVisible = quote && !draft && document.Status is DocumentStatus.Open or DocumentStatus.Declined;
        _decline.IsVisible = quote && !draft && document.Status is DocumentStatus.Open or DocumentStatus.Accepted;
        _reopen.IsVisible = quote && !draft && document.Status is DocumentStatus.Accepted or DocumentStatus.Declined;
        _toInvoice.IsVisible = quote && !draft && document.Status is DocumentStatus.Open or DocumentStatus.Accepted;
        _duplicate.IsVisible = document.Revision > 0;
        _cancel.IsVisible = invoice && document.Status is DocumentStatus.Open or DocumentStatus.Paid;
        OpenInMatBill.Update(_openInMatBill, document);
        foreach (var button in new[] { _mail, _sent, _accept, _decline, _reopen, _toInvoice, _duplicate, _cancel })
        {
            button.IsEnabled = writable;
        }

    }

    private void MarkDirty()
    {
        if (!_isLoading)
        {
            _isDirty = true;
        }
    }

    /// <summary>The draft as the form shows it (fields that cannot be read are reported by <see cref="ReadDates"/>).</summary>
    private BillDocument Gather()
    {
        var (date, from, to, valid, _) = ReadDates(report: false);
        return _document with
        {
            Recipient = _document.Recipient with
            {
                Name = _recipientName.Text ?? "",
                Contact = _recipientContact.Text ?? "",
                Street = _recipientStreet.Text ?? "",
                PostalCode = _recipientPostalCode.Text ?? "",
                City = _recipientCity.Text ?? "",
                Country = _recipientCountry.Text ?? "",
                Email = _recipientEmail.Text ?? "",
            },
            Title = _title.Text ?? "",
            Date = date ?? _document.Date,
            ServiceFrom = from,
            ServiceTo = to,
            ValidUntil = _document.IsQuote ? valid : null,
            PaymentTermDays = int.TryParse(_paymentTerm.Text, out var days) ? days : _document.PaymentTermDays,
            BuyerReference = _buyerReference.Text ?? "",
            Lines = _lines.Lines,
            IntroText = _intro.Text ?? "",
            Terms = _terms.Text ?? "",
            ClosingText = _closing.Text ?? "",
            Note = _note.Text ?? "",
        };
    }

    private (DateOnly? Date, DateOnly? From, DateOnly? To, DateOnly? Valid, bool Ok) ReadDates(bool report)
    {
        var ok = true;
        DateOnly? Read(TextBox box, string field, bool required)
        {
            var text = (box.Text ?? "").Trim();
            if (text.Length == 0)
            {
                if (required && report)
                {
                    _fields.ShowError(field, T("Gib ein Datum an (TT.MM.JJJJ).", "Enter a date (DD.MM.YYYY)."));
                    ok = false;
                }

                return null;
            }

            if (BillCells.ParseDate(text) is { } date)
            {
                return date;
            }

            if (report)
            {
                _fields.ShowError(field, T("Dieses Datum lässt sich nicht lesen (TT.MM.JJJJ).", "This date can’t be read (DD.MM.YYYY)."));
            }

            ok = false;
            return null;
        }

        var date = Read(_date, nameof(BillDocument.Date), true);
        var from = _document.IsQuote ? null : Read(_serviceFrom, nameof(BillDocument.ServiceFrom), false);
        var to = _document.IsQuote ? null : Read(_serviceTo, nameof(BillDocument.ServiceTo), false);
        var valid = _document.IsQuote ? Read(_validUntil, nameof(BillDocument.ValidUntil), false) : null;
        if (!_document.IsQuote && !int.TryParse(_paymentTerm.Text, out _))
        {
            if (report)
            {
                _fields.ShowError(nameof(BillDocument.PaymentTermDays), T("Gib die Tage als ganze Zahl an (0 = sofort).", "Enter the days as a whole number (0 = immediately)."));
            }

            ok = false;
        }

        return (date, from, to, valid, ok);
    }

    private async Task OnceAsync(Func<Task> action)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            await action();
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task<bool> SaveAsync()
    {
        _fields.Clear();
        _frame.Message.Hide();
        if (!ReadDates(report: true).Ok)
        {
            _tabs.SelectedItem = _documentTab;
            return false;
        }

        BillDocument? saved = null;
        if (await PageActions.RunAsync(_frame.Message, async () => saved = await DocumentService.SaveDraftAsync(Gather()), fields: _fields) && saved is not null)
        {
            Show(saved);
            _frame.Message.Show(T("Der Entwurf ist gespeichert.", "The draft is saved."), InfoSeverity.Success);
            return true;
        }

        return false;
    }

    private async Task IssueAsync()
    {
        if (_isDirty || _document.Revision == 0)
        {
            if (!await SaveAsync())
            {
                return;
            }
        }

        var problems = DocumentService.ProblemsOf(_document, CompanyService.Get());
        if (problems.Count > 0 && !LibraryService.IsServer)
        {
            _frame.Message.Show(string.Join(" ", problems), InfoSeverity.Error);
            return;
        }

        var quote = _document.IsQuote;
        if (!await ConfirmDialog.AskAsync(Ui.WindowOf(this), quote ? T("Angebot ausstellen?", "Issue quote?") : T("Rechnung ausstellen?", "Issue invoice?"),
                quote
                    ? F("Danach sind Nummer, Datum ({0}) und PDF fest – das Angebot lässt sich nicht mehr ändern. Betrag: {1}.",
                        "Then the number, date ({0}) and PDF are fixed – the quote can no longer be changed. Amount: {1}.", BillCells.Date(AppClock.Today), BillCells.Money(_document.GrossTotal))
                    : F("Danach sind Nummer, Datum ({0}) und PDF fest – die Rechnung lässt sich nicht mehr ändern, nur noch stornieren. Betrag: {1}.",
                        "Then the number, date ({0}) and PDF are fixed – the invoice can no longer be changed, only cancelled. Amount: {1}.", BillCells.Date(AppClock.Today), BillCells.Money(_document.GrossTotal)),
                T("Ausstellen", "Issue")))
        {
            return;
        }

        BillDocument? issued = null;
        if (await PageActions.RunAsync(_frame.Message, async () => issued = await DocumentService.IssueAsync(_document.Id)) && issued is not null)
        {
            Show(issued);
            _frame.Message.Show(F("Ausgestellt als {0}. Das PDF liegt in der Bibliothek.", "Issued as {0}. The PDF is in the library.", issued.Number), InfoSeverity.Success);
        }
    }

    private async Task CancelAsync()
    {
        var reason = await AskTextDialog.AskAsync(Ui.WindowOf(this), F("Rechnung {0} stornieren?", "Cancel invoice {0}?", _document.Number),
            T("MatBill stellt eine Stornorechnung mit eigener Nummer und negativen Beträgen aus. Die Rechnung bleibt, wie sie ist, und gilt als storniert.",
                "MatBill issues a cancellation invoice with its own number and negative amounts. The invoice stays as it is and counts as cancelled."),
            T("Grund (optional, z. B. „falscher Betrag“)", "Reason (optional, e.g. “wrong amount”)"), T("Stornieren", "Cancel invoice"), isDestructive: true);
        if (reason is null)
        {
            return;
        }

        BillDocument? cancellation = null;
        if (await PageActions.RunAsync(_frame.Message, async () => cancellation = await DocumentService.CancelAsync(_document.Id, reason)) && cancellation is not null)
        {
            Show(DocumentService.Find(_document.Id) ?? _document);
            _frame.Message.Show(F("Storniert mit der Stornorechnung {0}.", "Cancelled with cancellation invoice {0}.", cancellation.Number), InfoSeverity.Success);
        }
    }

    private async Task AddPaymentAsync()
    {
        _fields.Clear();
        var date = BillCells.ParseDate(_paymentDate.Text);
        if (date is null)
        {
            _fields.ShowError(nameof(Payment.Date), T("Gib das Datum an (TT.MM.JJJJ).", "Enter the date (DD.MM.YYYY)."));
            return;
        }

        if (BillCells.Parse(_paymentAmount.Text) is not { } amount)
        {
            _fields.ShowError(nameof(Payment.Amount), T("Gib den Betrag an, z. B. 119,00.", "Enter the amount, e.g. 119.00."));
            return;
        }

        BillDocument? saved = null;
        if (await PageActions.RunAsync(_frame.Message, async () => saved = await DocumentService.AddPaymentAsync(_document.Id, date.Value, amount, _paymentMethod.SelectedIndex >= 0 ? PaymentMethods[_paymentMethod.SelectedIndex] : "", _paymentNote.Text ?? ""), fields: _fields)
            && saved is not null)
        {
            Show(saved);
            _tabs.SelectedItem = _paymentsTab;
            _frame.Message.Show(saved.Status == DocumentStatus.Paid ? T("Die Rechnung ist bezahlt.", "The invoice is paid.")
                : F("Zahlung erfasst – offen sind noch {0}.", "Payment recorded – {0} still outstanding.", BillCells.Money(saved.OpenAmount)), InfoSeverity.Success);
        }
    }

    private async Task RemovePaymentAsync()
    {
        if (_payments.SelectedItem is not { } payment
            || !await ConfirmDialog.AskAsync(Ui.WindowOf(this), T("Zahlung zurücknehmen?", "Undo payment?"),
                F("Die Zahlung über {0} vom {1} wird entfernt; die Rechnung ist wieder offen.", "The payment of {0} from {1} is removed; the invoice is open again.", BillCells.Money(payment.Amount), BillCells.Date(payment.Date)),
                T("Zurücknehmen", "Undo"), isDestructive: true))
        {
            return;
        }

        BillDocument? saved = null;
        if (await PageActions.RunAsync(_frame.Message, async () => saved = await DocumentService.RemovePaymentAsync(_document.Id, payment.Id)) && saved is not null)
        {
            Show(saved);
            _tabs.SelectedItem = _paymentsTab;
            _frame.Message.Show(T("Die Zahlung ist zurückgenommen.", "The payment has been undone."), InfoSeverity.Success);
        }
    }

    /// <summary>"Per Mail senden": through MatCloud when it can send (then noted as sent), else as a new mail in the mail program.</summary>
    private async Task MailAsync()
    {
        MailWayInfo? way = null;
        InvoiceMail? draft = null;
        if (!await PageActions.RunAsync(_frame.Message, async () =>
            {
                way = await InvoiceMailService.WayAsync();
                draft = InvoiceMailService.DraftOf(_document);
            }) || way is null || draft is null)
        {
            return;
        }

        var id = _document.Id;
        BillDocument? sent = null;
        string? file = null;
        var written = draft;
        var done = await MailDialog.ShowAsync(Ui.WindowOf(this), _document, draft, way, async mail =>
        {
            written = mail;
            if (way.Way != MailWay.MailProgram)
            {
                sent = await InvoiceMailService.SendAsync(id, mail, way.Way);
            }
            else
            {
                file = await InvoiceMailService.WriteForMailProgramAsync(id, mail);
            }
        });
        if (!done)
        {
            return;
        }

        if (sent is not null)
        {
            Show(sent);
            _frame.Message.Show(F("Die Mail ist über {0} hinausgegangen und das Dokument als versendet vermerkt.", "The email went out through {0} and the document is marked as sent.",
                way.Way == MailWay.MatBill ? "MatBill" : "MatCloud"), InfoSeverity.Success);
        }
        else if (file is not null && await PageActions.RunAsync(_frame.Message, () => InvoiceMailService.OpenInMailProgramAsync(file, id, written, Ui.OpenExternal)))
        {
            _frame.Message.Show(T("Die Mail ist in deinem Mailprogramm geöffnet. Nach dem Senden hier „Als versendet“ drücken.", "The email is open in your mail program. After sending it, click “Mark as sent” here."), InfoSeverity.Info);
        }
    }

    private async Task ActAsync(Func<Task<BillDocument>> action, string success)
    {
        BillDocument? saved = null;
        if (await PageActions.RunAsync(_frame.Message, async () => saved = await action()) && saved is not null)
        {
            Show(saved);
            _frame.Message.Show(success, InfoSeverity.Success);
        }
    }

    private async Task SaveXmlAsync()
    {
        var file = await FilePicker.SaveAsync(this, T("E-Rechnung speichern", "Save e-invoice"), DocumentService.FileNameOf(_document, ".xml"), T("E-Rechnung (XML)", "E-invoice (XML)"), ".xml", SettingsService.Get().ExportFolder);
        if (file is null)
        {
            return;
        }

        var xrechnung = _document.BuyerReference.Length > 0 && await ConfirmDialog.AskAsync(Ui.WindowOf(this), T("Als XRechnung?", "As XRechnung?"),
            T("Die Rechnung hat eine Referenz (Leitweg-ID?). Für eine Behörde schreibt MatBill sie als XRechnung, sonst als ZUGFeRD (EN 16931).",
                "The invoice has a reference (Leitweg-ID?). For a public authority MatBill writes it as XRechnung, otherwise as ZUGFeRD (EN 16931)."), "XRechnung");
        await PageActions.RunAsync(_frame.Message, async () =>
        {
            await File.WriteAllBytesAsync(file, DocumentService.Xml(_document, xrechnung));
            SettingsService.Remember(settings => settings with { ExportFolder = Path.GetDirectoryName(file) ?? "" });
        }, F("Gespeichert: {0}", "Saved: {0}", Path.GetFileName(file)));
    }

    internal static async Task SavePdfAsync(Control owner, InfoBar message, BillDocument document)
    {
        var file = await FilePicker.SaveAsync(owner, T("PDF speichern", "Save PDF"), DocumentService.FileNameOf(document, ".pdf"), "PDF", ".pdf", SettingsService.Get().ExportFolder);
        if (file is null)
        {
            return;
        }

        await PageActions.RunAsync(message, async () =>
        {
            await File.WriteAllBytesAsync(file, await DocumentService.PdfAsync(document));
            SettingsService.Remember(settings => settings with { ExportFolder = Path.GetDirectoryName(file) ?? "" });
        }, F("Gespeichert: {0}", "Saved: {0}", Path.GetFileName(file)));
    }

    internal static Task<bool> ConfirmDeleteAsync(Control owner, BillDocument document) => ConfirmDialog.AskAsync(Ui.WindowOf(owner), T("Entwurf löschen?", "Delete draft?"),
        document.Recipient.Name.Length > 0
            ? F("Der Entwurf an {0} über {1} kommt in den Papierkorb der Bibliothek.", "The draft to {0} for {1} goes to the library’s trash.", document.Recipient.Name, BillCells.Money(document.GrossTotal))
            : F("Der Entwurf über {0} kommt in den Papierkorb der Bibliothek.", "The draft for {0} goes to the library’s trash.", BillCells.Money(document.GrossTotal)),
        T("Löschen", "Delete"), isDestructive: true);

    private async Task ChooseCustomerAsync()
    {
        var entries = CustomerService.List(withArchived: false)
            .Select(customer => new ChoiceEntry(customer.Id.ToString("D"), customer.Kind == CustomerKind.Person ? "user" : "briefcase", $"{customer.Name}", $"{customer.Number} · {customer.AddressLine}".Trim(' ', '·')))
            .ToList();
        if (entries.Count == 0)
        {
            _frame.Message.Show(T("Noch kein Kunde – lege unter „Kunden“ einen an oder trage den Empfänger direkt ein.", "No customers yet – add one under “Customers” or enter the recipient directly."), InfoSeverity.Info);
            return;
        }

        if (await ChooseDialog.ShowAsync(Ui.WindowOf(this), T("Kunde wählen", "Choose customer"), T("Wählen", "Choose"), entries, _document.CustomerId?.ToString("D")) is not { } key
            || CustomerService.Find(Guid.Parse(key)) is not { } customer)
        {
            return;
        }

        var current = Gather();
        _document = current with
        {
            CustomerId = customer.Id,
            Recipient = customer.ToRecipient(),
            PaymentTermDays = current.IsQuote ? current.PaymentTermDays : customer.PaymentTermDays ?? CompanyService.Get().PaymentTermDays,
            BuyerReference = customer.BuyerReference.Length > 0 ? customer.BuyerReference : current.BuyerReference,
        };
        _isLoading = true;
        ShowDraft(_document);
        _isLoading = false;
        _isDirty = true;
    }

    private async Task AddProductsAsync()
    {
        var entries = ProductService.List(onlyActive: true)
            .Select(product => new ChoiceEntry(product.Id.ToString("D"), product.Kind == ProductKind.Product ? "box" : "briefcase", product.Name,
                $"{BillCells.Money(product.UnitPrice)}{(product.Unit.Length > 0 ? " / " + product.Unit : "")}{(product.Number.Length > 0 ? " · " + product.Number : "")}"))
            .ToList();
        if (entries.Count == 0)
        {
            _frame.Message.Show(T("Noch kein Artikel – lege unter „Artikel“ deine Leistungen und Produkte an.", "No products yet – add your services and products under “Products”."), InfoSeverity.Info);
            return;
        }

        if (await ChooseDialog.ShowAsync(Ui.WindowOf(this), T("Artikel wählen", "Choose product"), T("Hinzufügen", "Add"), entries) is { } key && ProductService.Find(Guid.Parse(key)) is { } product)
        {
            _lines.AddLine(ProductService.LineOf(product, CompanyService.Get().SmallBusiness));
        }
    }

    /// <summary>A stored payment method (<see cref="PaymentMethods"/>) as the UI shows it; one it does not know as it is.</summary>
    private static string MethodLabel(string method) => method switch
    {
        "Überweisung" => T("Überweisung", "Bank transfer"),
        "Bar" => T("Bar", "Cash"),
        "Lastschrift" => T("Lastschrift", "Direct debit"),
        "Karte" => T("Karte", "Card"),
        "Verrechnung" => T("Verrechnung", "Offset"),
        _ => method,
    };

    private static TextBox MultiLine() => new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 76 };
}
