using System.Text.RegularExpressions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using MatDesktop;
using MatBill.Core.Business;
using MatBill.Core.Infrastructure;
using MatBill.Core.Models;
using MatBill.Dialogs;
using MatBill.Pages;

namespace MatBill.UiTests;

/// <summary>The tests that switch the language of the process run alone: every other test reads the German texts.</summary>
[CollectionDefinition(nameof(LanguageCollection), DisableParallelization = true)]
public sealed class LanguageCollection;

/// <summary>
/// MatBill in English (MatDesign docs/LANGUAGES.md, section 6): every page, tab and form of the main window, opened with the sample library, shows no German text, nor does the dialog after a crash or a hang with its report:
/// no ä, ö, ü or ß and none of the German words of <see cref="GermanWord"/>. The texts read are what a person reads or hears: the text of a text block, the content and header of a
/// control, a watermark, a tooltip, the name for a screen reader, the title, description, label and hint of MatDesktop's rows and fields. The samples themselves and every business document
/// (an invoice is German whatever the program speaks) are data of the library and stay as they are: <see cref="IsData"/>.
/// </summary>
[Collection(nameof(LanguageCollection))]
public sealed partial class LanguageTests : IDisposable
{
    /// <summary>Texts that are German on purpose: the name of a language in itself.</summary>
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "Deutsch" };

    /// <summary>Parts of a text that are German on purpose: the real names of files of a library and of the export, and an example of what is printed on a document.</summary>
    private static readonly string[] AllowedParts = ["Firma.json", "Rechnungen.csv", "Ausgaben.csv", "Übersicht.csv", "Amtsgericht München, HRB 12345"];

    private readonly TestData _data;

    public LanguageTests()
    {
        // English before the test data, so what the fresh data folder makes is made in the language of the program
        App.ApplyLanguage("en");
        _data = new TestData();
    }

    public void Dispose()
    {
        App.ApplyLanguage("de");
        _data.Dispose();
    }

    [GeneratedRegex(@"[äöüÄÖÜß]|\b(?:und|oder|nicht|kein|keine|keinen|mit|ohne|für|bei|auf|von|vom|zum|zur|der|die|das|den|dem|des|ist|sind|wird|werden|alle|Rechnung|Rechnungen|Angebot|Angebote|Gutschrift|Kunde|Kunden|Ausgabe|Ausgaben|Serie|Serien|Positionen|Menge|Einheit|Netto|Brutto|Summe|Bezahlt|Offen|Entwurf|Firma|Bibliothek|Einstellungen|Speichern|Zurück|Abbrechen|Ordner|Datei|Dateien|Neu|Strg|Uhr|Anmelden|Trennen|Verbindungen?|wurde|Zeit|Sekunden|Danach)\b")]
    private static partial Regex GermanWord();

    [AvaloniaFact]
    public async Task Every_page_and_form_speak_english()
    {
        Assert.False(MatLanguage.IsGerman);
        await _data.OpenSampleAsync();
        var data = DataTexts();
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var window = await TestData.WindowAsync();

        async Task Look(string where, int rounds = 2, Window? at = null)
        {
            await TestData.SettleAsync(rounds);
            foreach (var text in TextsOf(at ?? window))
            {
                if (!Allowed.Contains(text) && !IsData(text, data) && GermanWord().IsMatch(AllowedParts.Aggregate(text, (rest, part) => rest.Replace(part, "", StringComparison.Ordinal))))
                {
                    found.Add($"{where}: {text}");
                }
            }
        }

        window.ShowOverview();
        await Look("Overview", 4);
        foreach (var quotes in new[] { false, true })
        {
            window.ShowDocuments(quotes);
            await Look(quotes ? "Quotes" : "Invoices", 4);
        }

        var invoice = DocumentService.List(false).FirstOrDefault();
        if (invoice is not null)
        {
            window.ShowDocumentForm(invoice.Id, null, null);
            await Look("Invoice form", 4);
        }

        window.ShowDocumentForm(null, DocumentType.Invoice, null);
        await Look("New invoice");
        window.ShowDocumentForm(null, DocumentType.Quote, null);
        await Look("New quote");
        window.ShowRecurring();
        await Look("Recurring");
        window.ShowRecurringForm(null);
        await Look("Recurring form");
        window.ShowExpenses(null);
        await Look("Expenses");
        window.ShowExpenseForm(null);
        await Look("Expense form");
        window.ShowCustomers();
        await Look("Customers");
        window.ShowCustomerForm(null);
        await Look("Customer form");
        window.ShowProducts();
        await Look("Products");
        window.ShowProductForm(null);
        await Look("Product form");
        window.ShowExport();
        await Look("Export");
        window.ShowLibraries();
        await Look("Libraries");
        window.ShowLibraryForm(null);
        await Look("Library form");
        window.ShowCompany();
        await Look("Company", 4);
        foreach (var tab in new[] { SettingsPage.GeneralTab, SettingsPage.LibraryTab, SettingsPage.CloudTab, SettingsPage.UpdatesTab, SettingsPage.AdvancedTab })
        {
            window.ShowSettings(tab);
            await Look($"Settings, {tab}");
        }

        window.ShowAbout();
        await Look("About");

        // MatBill hung last time: the dialog shows the whole report
        var report = ProblemReports.WriteHang(TimeSpan.FromSeconds(9), withDump: false)!;
        ProblemReports.AppendRecovery(report, TimeSpan.FromSeconds(12));
        var dialog = ProblemReportDialog.ShowUnseen()!;
        await TestData.SettleAsync(4);
        Assert.Contains(TextsOf(dialog), text => text.Contains("MatBill did not respond for 9 seconds.", StringComparison.Ordinal));
        await Look("Problem report", at: dialog);
        dialog.Close();
        WindowTests.Close(window);
        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    [AvaloniaFact]
    public void The_setting_row_offers_the_system_deutsch_and_english_in_english()
    {
        var page = new SettingsPage();
        var row = page.FindControl<MatLanguageRow>("LanguageRow")!;
        Assert.Equal(["Deutsch", "English"], row.Choice.Items.OfType<MatLanguageChoice>().Skip(1).Select(choice => choice.Label));
        Assert.StartsWith("Like the system", row.Choice.Items.OfType<MatLanguageChoice>().First().Label, StringComparison.Ordinal);
    }

    /// <summary>
    /// The words of the sample library: every text of its documents (their titles, line items, intro and closing texts – a business document is German whatever the program speaks),
    /// customers, products, series, expenses and the company, and the library's name: data, not texts of the program.
    /// </summary>
    private static HashSet<string> DataTexts()
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Add(string? part)
        {
            if (string.IsNullOrWhiteSpace(part))
            {
                return;
            }

            words.Add(part);
            foreach (var piece in part.Split('/', ' ', '.', '-', '_', ',', '\n'))
            {
                if (piece.Length > 2)
                {
                    words.Add(piece);
                }
            }
        }

        void Walk(object? item, int depth)
        {
            if (item is null || depth > 4)
            {
                return;
            }

            if (item is string text)
            {
                Add(text);
                return;
            }

            if (item.GetType().IsValueType || !seen.Add(item))
            {
                return;
            }

            if (item is System.Collections.IEnumerable list)
            {
                foreach (var each in list)
                {
                    Walk(each, depth + 1);
                }

                return;
            }

            foreach (var property in item.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length == 0 && (property.PropertyType == typeof(string) || !property.PropertyType.IsValueType))
                {
                    Walk(property.GetValue(item), depth + 1);
                }
            }
        }

        Walk(DocumentService.List(false), 0);
        Walk(DocumentService.List(true), 0);
        Walk(CustomerService.List(), 0);
        Walk(ProductService.List(), 0);
        Walk(RecurringService.List(), 0);
        Walk(ExpenseService.List(), 0);
        Walk(CompanyService.Get(), 0);
        Add(LibraryService.Current?.Name);
        return words;
    }

    private static bool IsData(string text, HashSet<string> data) =>
        data.Contains(text) || GermanWord().Matches(text).All(match => data.Any(word => word.Contains(match.Value, StringComparison.Ordinal) && text.Contains(word, StringComparison.Ordinal)));

    /// <summary>What a person reads or hears in a window, as it is drawn now.</summary>
    private static IEnumerable<string> TextsOf(Window window)
    {
        var controls = window.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible)
            .Concat(window.GetLogicalDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible))
            .Distinct();
        foreach (var control in controls)
        {
            foreach (var text in TextsOf(control))
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    yield return text.Trim();
                }
            }
        }
    }

    private static IEnumerable<string?> TextsOf(Control control)
    {
        yield return AutomationProperties.GetName(control);
        yield return ToolTip.GetTip(control) as string;
        switch (control)
        {
            case TextBlock block:
                yield return block.Text;
                break;
            case TextBox box:
                yield return box.Watermark;
                yield return box.IsReadOnly ? box.Text : null; // a text of the program, not of the person
                break;
            case MatSettingRow row:
                yield return row.Title;
                yield return row.Description;
                break;
            case MatFormField field:
                yield return field.Label;
                yield return field.Hint;
                break;
            case Avalonia.Controls.Primitives.HeaderedContentControl headered:
                yield return headered.Header as string;
                yield return headered.Content as string;
                break;
            case ContentControl content:
                yield return content.Content as string;
                break;
        }
    }
}
