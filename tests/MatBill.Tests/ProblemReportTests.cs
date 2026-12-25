using System.Globalization;
using System.Text.RegularExpressions;
using MatBill.Core.Infrastructure;

namespace MatBill.Tests;

/// <summary>The report of a hang: what a person reads before they pass it on.</summary>
public sealed class ProblemReportTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose()
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        _data.Dispose();
    }

    [Fact]
    public void The_note_on_the_dump_names_the_data_of_the_company_and_the_sign_ins()
    {
        Assert.Contains("Daten deiner Firma und Kunden", ProblemReports.DumpNote);
        Assert.Contains("Zugänge", ProblemReports.DumpNote);
        Assert.DoesNotContain("Ordnernamen", ProblemReports.DumpNote);
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        Assert.Contains("data of your company and customers", ProblemReports.DumpNote);
        Assert.Contains("sign-ins", ProblemReports.DumpNote);
    }

    [Fact]
    public void A_report_is_written_in_the_language_of_the_program()
    {
        var german = Hang();
        Assert.StartsWith("MatBill hat 9 Sekunden lang nicht reagiert.", german);
        Assert.Contains("Zeit:     ", german);
        Assert.Contains("Danach reagierte MatBill wieder (nach insgesamt 12 Sekunden).", german);

        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        var english = Hang() + ProblemReports.CrashHeadline + ProblemReports.DumpNote;
        Assert.StartsWith("MatBill did not respond for 9 seconds.", english);
        Assert.Contains("Time:     ", english);
        Assert.Contains("MatBill then responded again (after 12 seconds in all).", english);
        Assert.DoesNotMatch(new Regex(@"[äöüÄÖÜß]|\b(nicht|Zeit|Sekunden|wurde|Danach|Speicher|Gib)\b"), english);
    }

    private static string Hang()
    {
        var path = ProblemReports.WriteHang(TimeSpan.FromSeconds(9), withDump: false)!;
        ProblemReports.AppendRecovery(path, TimeSpan.FromSeconds(12));
        return File.ReadAllText(path);
    }
}
