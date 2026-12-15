using System.Globalization;
using Avalonia.Controls;
using MatBill.Domain.Billing;
using MatBill.Core.Business;
using MatBill.Core.Infrastructure;
using MatBill.Core.Models;

namespace MatBill.Controls;

/// <summary>Money, dates and states of records as the pages show them (in the culture of the program's language; the documents stay German).</summary>
public static class BillCells
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static string Money(decimal amount) => amount.ToString("N2", CultureInfo.CurrentCulture) + " €";

    public static string Date(DateOnly? date) => date?.ToString("d", CultureInfo.CurrentCulture) ?? "–";

    /// <summary>An amount for a field: "1.200,00".</summary>
    public static string Edit(decimal amount, int decimals = 2) => Amount.Edit(amount, decimals);

    /// <summary>Reads an amount typed in a field ("1.200,50", "12.5"); null when it is not one.</summary>
    public static decimal? Parse(string? text) => Amount.TryParse(text, out var value) ? value : null;

    public static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact((text ?? "").Trim(), ["dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd", "d.M.yy"], German, DateTimeStyles.None, out var date) ? date
        : DateOnly.TryParse((text ?? "").Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out var shown) ? shown : null;

    public static string Title(BillDocument document) => document.Number.Length > 0 ? document.Number : T("Entwurf", "Draft");

    public static (string Text, string Icon, Tone Tone) StateOf(BillDocument document) => document.Status switch
    {
        DocumentStatus.Draft => (T("Entwurf", "Draft"), "edit", Tone.Muted),
        DocumentStatus.Open when document.Type == DocumentType.Cancellation => (T("Storno", "Cancellation"), "x-circle", Tone.Muted),
        DocumentStatus.Open when document.IsQuote => (T("Offen", "Open"), "clock", Tone.Accent),
        DocumentStatus.Open when document.IsOverdue(AppClock.Today) => (T("Überfällig", "Overdue"), "alert", Tone.Danger),
        DocumentStatus.Open when document.PaidAmount > 0 => (T("Teilweise bezahlt", "Partly paid"), "clock", Tone.Warning),
        DocumentStatus.Open => (T("Offen", "Open"), "clock", Tone.Accent),
        DocumentStatus.Paid => (T("Bezahlt", "Paid"), "check-circle", Tone.Success),
        DocumentStatus.Cancelled => (T("Storniert", "Canceled"), "x-circle", Tone.Muted),
        DocumentStatus.Accepted => (T("Angenommen", "Accepted"), "check-circle", Tone.Success),
        DocumentStatus.Declined => (T("Abgelehnt", "Declined"), "x-circle", Tone.Danger),
        DocumentStatus.Invoiced => (T("In Rechnung", "Invoiced"), "file-text", Tone.Success),
        _ => (ReportService.StatusText(document), "info", Tone.Muted),
    };

    public static StatePill Pill(BillDocument document)
    {
        var (text, icon, tone) = StateOf(document);
        return new StatePill(text, icon, tone);
    }

    public static StatePill Pill(Expense expense) => expense.NeedsReview
        ? new StatePill(T("Prüfen", "Review"), "alert", Tone.Warning)
        : expense.Status == ExpenseStatus.Paid ? new StatePill(T("Bezahlt", "Paid"), "check-circle", Tone.Success) : new StatePill(T("Offen", "Open"), "clock", Tone.Accent);

    public static StatePill Pill(RecurringInvoice series) => series.LastError.Length > 0
        ? new StatePill(T("Fehler", "Error"), "alert", Tone.Danger)
        : series.Status switch
        {
            RecurringStatus.Active => new StatePill(T("Aktiv", "Active"), "play", Tone.Success),
            RecurringStatus.Paused => new StatePill(T("Pausiert", "Paused"), "pause", Tone.Warning),
            _ => new StatePill(T("Beendet", "Ended"), "stop", Tone.Muted),
        };

    /// <summary>A text cell with an amount, right aligned in its column.</summary>
    public static TextBlock MoneyCell(decimal amount, bool isStrong = false) => DataTable<object>.TextCell(Money(amount), isStrong: isStrong);

    public static string IntervalText(RecurrenceInterval interval) => interval switch
    {
        RecurrenceInterval.Weekly => T("Wöchentlich", "Weekly"),
        RecurrenceInterval.Monthly => T("Monatlich", "Monthly"),
        RecurrenceInterval.Quarterly => T("Vierteljährlich", "Quarterly"),
        RecurrenceInterval.HalfYearly => T("Halbjährlich", "Every six months"),
        _ => T("Jährlich", "Yearly"),
    };
}
