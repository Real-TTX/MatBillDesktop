using System.Net.Http.Json;
using System.Text.Json;
using MatBill.Core.Business;
using MatBill.Core.Infrastructure;

namespace MatBill.Tests;

/// <summary>
/// A test against a real MatCloud (a throwaway one, never a live cloud): it runs when <c>MATBILL_TEST_CLOUD</c> is
/// <c>&lt;address&gt;|&lt;user&gt;|&lt;password&gt;</c> and <c>MATBILL_TEST_MAILPIT</c> the address of the Mailpit that catches the cloud's mail; else it is skipped.
/// </summary>
public sealed class RealCloudFactAttribute : FactAttribute
{
    public RealCloudFactAttribute()
    {
        if (RealCloudTests.Cloud is null || RealCloudTests.Mailpit is null)
        {
            Skip = "MATBILL_TEST_CLOUD (address|user|password) and MATBILL_TEST_MAILPIT are not set.";
        }
    }
}

public sealed class RealCloudTests : IDisposable
{
    private readonly TestData _data = new();

    public RealCloudTests()
    {
        CloudClient.HandlerForTests = null;
    }

    internal static string[]? Cloud => Environment.GetEnvironmentVariable("MATBILL_TEST_CLOUD")?.Split('|') is { Length: 3 } parts ? parts : null;

    internal static string? Mailpit => Environment.GetEnvironmentVariable("MATBILL_TEST_MAILPIT");

    public void Dispose() => _data.Dispose();

    [RealCloudFact]
    public async Task An_invoice_by_mail_and_a_backup_with_its_restore_through_a_real_MatCloud()
    {
        var (server, user, password) = (Cloud![0], Cloud[1], Cloud[2]);
        using var mailpit = new HttpClient { BaseAddress = new Uri(Mailpit!.TrimEnd('/') + "/") };
        await mailpit.DeleteAsync("api/v1/messages");

        await _data.OpenNewAsync();
        await CompanyService.SaveAsync((await TestData.CompanyAsync()) with { Email = "rechnung@test.example" });
        var customer = await CustomerService.SaveAsync((await TestData.CustomerAsync()) with { Email = "kunde@beispiel.example" });
        var invoice = await DocumentService.IssueAsync((await TestData.DraftAsync(customer, 250m)).Id);
        await CloudSyncService.ConnectAsync(server, user, password, "MATBILL-TEST");

        // the mail: through the cloud, caught by Mailpit with the PDF
        Assert.Equal(MailWay.MatCloud, (await InvoiceMailService.WayAsync()).Way);
        var sent = await InvoiceMailService.SendAsync(invoice.Id, InvoiceMailService.DraftOf(invoice));
        Assert.NotNull(sent.SentAt);
        var list = await mailpit.GetFromJsonAsync<JsonElement>("api/v1/messages");
        var message = Assert.Single(list.GetProperty("messages").EnumerateArray());
        Assert.Equal($"Rechnung {invoice.Number} von Test GmbH", message.GetProperty("Subject").GetString());
        Assert.Equal("kunde@beispiel.example", message.GetProperty("To")[0].GetProperty("Address").GetString());
        Assert.Equal("Test GmbH", message.GetProperty("From").GetProperty("Name").GetString());
        Assert.Equal(1, message.GetProperty("Attachments").GetInt32());
        var detail = await mailpit.GetFromJsonAsync<JsonElement>($"api/v1/message/{message.GetProperty("ID").GetString()}");
        Assert.Equal("rechnung@test.example", detail.GetProperty("ReplyTo")[0].GetProperty("Address").GetString());
        var attachment = detail.GetProperty("Attachments")[0];
        Assert.Equal($"Rechnung {invoice.Number}.pdf", attachment.GetProperty("FileName").GetString());
        var pdf = await mailpit.GetByteArrayAsync($"api/v1/message/{message.GetProperty("ID").GetString()}/part/{attachment.GetProperty("PartID").GetString()}");
        Assert.Equal(await DocumentService.PdfAsync(invoice), pdf);

        // the backup and its restore into a new folder library
        var backup = await CloudBackupService.BackUpNowAsync();
        Assert.Contains(await CloudBackupService.ListAsync(), b => b.Id == backup.Id && b.FromThisComputer);
        var restored = await CloudBackupService.RestoreAsync(backup.Id, _data.Path_("zurück"), "Büro (Sicherung)");
        await LibraryService.OpenAsync(restored.Id);
        await LibraryService.ScanAsync();
        Assert.Equal(invoice.Number, DocumentService.Find(invoice.Id)!.Number);
        Assert.NotNull(DocumentService.Find(invoice.Id)!.SentAt);

        await CloudSyncService.DisconnectAsync();
    }
}
