using System.IO.Compression;
using System.Text;
using MatBill.Core.Business;
using MatBill.Core.Infrastructure;
using MatBill.Core.Models;

namespace MatBill.Tests;

/// <summary>
/// The services of MatCloud for MatBill (MatDesign docs/CLOUD.md): an invoice by mail through the cloud (or in the mail program without it) and backups of a
/// library with the restore into a new folder library. Against <see cref="FakeCloud"/>; a real (throwaway) cloud by <see cref="RealCloudTests"/>.
/// </summary>
public sealed class CloudServicesTests : IDisposable
{
    private const string Server = "https://cloud.example.com";
    private readonly TestData _data = new();
    private readonly FakeCloud _cloud = new();

    public CloudServicesTests()
    {
        CloudClient.HandlerForTests = () => _cloud;
    }

    public void Dispose() => _data.Dispose();

    private static async Task<BillDocument> IssuedInvoiceAsync()
    {
        await CompanyService.SaveAsync((await TestData.CompanyAsync()) with { Email = "rechnung@test.example" });
        var customer = await CustomerService.SaveAsync((await TestData.CustomerAsync()) with { Email = "buchhaltung@beispiel.example" });
        return await DocumentService.IssueAsync((await TestData.DraftAsync(customer, 100m)).Id);
    }

    [Fact]
    public async Task An_invoice_goes_out_through_MatCloud_with_its_PDF_and_is_noted_as_sent()
    {
        await _data.OpenNewAsync();
        var invoice = await IssuedInvoiceAsync();
        await CloudSyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "Anna-PC");

        var way = await InvoiceMailService.WayAsync();
        Assert.Equal(MailWay.MatCloud, way.Way);
        Assert.Contains("cloud@example.com", way.Text);
        Assert.Contains("rechnung@test.example", way.Text);

        var draft = InvoiceMailService.DraftOf(invoice);
        Assert.Equal("buchhaltung@beispiel.example", draft.To);
        Assert.Equal($"Rechnung {invoice.Number} von Test GmbH", draft.Subject);
        Assert.Contains("119,00 €", draft.Text);

        var sent = await InvoiceMailService.SendAsync(invoice.Id, draft with { Cc = "chef@test.example" });

        var mail = Assert.Single(_cloud.SentMails);
        Assert.Equal(["buchhaltung@beispiel.example"], mail.To);
        Assert.Equal(["chef@test.example"], mail.Cc);
        Assert.Equal("Test GmbH", mail.SenderName);
        Assert.Equal("rechnung@test.example", mail.ReplyTo);
        var attachment = Assert.Single(mail.Attachments!);
        Assert.Equal($"Rechnung {invoice.Number}.pdf", attachment.FileName);
        Assert.Equal("application/pdf", attachment.ContentType);
        Assert.Equal(await DocumentService.PdfAsync(invoice), attachment.Content);
        Assert.NotNull(sent.SentAt);
        Assert.Contains(DocumentService.HistoryOf(invoice.Id), entry => entry.Summary == "Per Mail an buchhaltung@beispiel.example gesendet (MatCloud)");
    }

    [Fact]
    public async Task A_wrong_address_or_a_refusing_cloud_is_said_and_nothing_is_noted()
    {
        await _data.OpenNewAsync();
        var invoice = await IssuedInvoiceAsync();
        await CloudSyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "Anna-PC");
        var draft = InvoiceMailService.DraftOf(invoice);

        var wrong = await Assert.ThrowsAsync<BusinessException>(() => InvoiceMailService.SendAsync(invoice.Id, draft with { To = "kunde, b@x.de" }));
        Assert.Equal("to", wrong.Field);
        Assert.Equal("subject", (await Assert.ThrowsAsync<BusinessException>(() => InvoiceMailService.SendAsync(invoice.Id, draft with { Subject = " " }))).Field);

        _cloud.RefuseMail = "550 Empfänger unbekannt";
        var refused = await Assert.ThrowsAsync<BusinessException>(() => InvoiceMailService.SendAsync(invoice.Id, draft));
        Assert.Contains("550", refused.Message);
        Assert.Null(DocumentService.Find(invoice.Id)!.SentAt);
        Assert.Empty(_cloud.SentMails);

        var draftDocument = await TestData.DraftAsync(await TestData.CustomerAsync("Entwurf AG"));
        await Assert.ThrowsAsync<BusinessException>(() => InvoiceMailService.SendAsync(draftDocument.Id, draft));
    }

    [Fact]
    public async Task Without_MatCloud_the_mail_opens_in_the_mail_program()
    {
        await _data.OpenNewAsync();
        var invoice = await IssuedInvoiceAsync();
        Assert.Equal(MailWay.MailProgram, (await InvoiceMailService.WayAsync()).Way);

        // signed in, but the cloud has no mail server: the mail program too, with the cloud's reason
        await CloudSyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "Anna-PC");
        _cloud.MailStatus = _cloud.MailStatus with { Available = false, Note = "Diese MatCloud versendet keine Mails." };
        var way = await InvoiceMailService.WayAsync();
        Assert.Equal(MailWay.MailProgram, way.Way);
        Assert.StartsWith("Diese MatCloud versendet keine Mails.", way.Text);

        var file = await InvoiceMailService.WriteForMailProgramAsync(invoice.Id, InvoiceMailService.DraftOf(invoice), _data.Path_("mail"));
        var eml = await File.ReadAllTextAsync(file);
        Assert.EndsWith(".eml", file);
        Assert.StartsWith("X-Unsent: 1\r\n", eml);
        Assert.Contains("To: buchhaltung@beispiel.example\r\n", eml);
        Assert.Contains($"Subject: Rechnung {invoice.Number} von Test GmbH\r\n", eml);
        Assert.Contains($"filename=\"Rechnung {invoice.Number}.pdf\"", eml);
        var pdfPart = eml[(eml.LastIndexOf("Content-Transfer-Encoding: base64\r\n\r\n", StringComparison.Ordinal) + 37)..];
        pdfPart = pdfPart[..pdfPart.IndexOf("--matbill-", StringComparison.Ordinal)].Replace("\r\n", "", StringComparison.Ordinal);
        Assert.Equal(await DocumentService.PdfAsync(invoice), Convert.FromBase64String(pdfPart));
        Assert.Null(DocumentService.Find(invoice.Id)!.SentAt);
        Assert.Empty(_cloud.SentMails);
    }

    /// <summary>The real thing, only on request: MATBILL_LIVE_MAIL=1 on a Linux desktop opens an invoice in its mail program (Thunderbird, Evolution, KMail).</summary>
    [Fact]
    public async Task On_request_the_mail_program_of_a_Linux_desktop_opens_an_invoice()
    {
        if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("MATBILL_LIVE_MAIL") != "1")
        {
            return;
        }

        await _data.OpenNewAsync();
        var invoice = await IssuedInvoiceAsync();
        var mail = InvoiceMailService.DraftOf(invoice) with { Cc = "chef@test.example" };
        var file = await InvoiceMailService.WriteForMailProgramAsync(invoice.Id, mail);
        await InvoiceMailService.OpenInMailProgramAsync(file, invoice.Id, mail, _ => Assert.Fail("not the way of Linux"));
    }

    [Fact]
    public async Task A_library_is_backed_up_to_MatCloud_and_restored_into_a_new_folder_on_another_computer()
    {
        var library = await _data.OpenNewAsync();
        var invoice = await IssuedInvoiceAsync();
        await CloudSyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "Anna-PC");

        Assert.False(CloudBackupService.IsDue(library));
        SettingsService.Update(settings => settings with { BackupToCloudDaily = true });
        Assert.True(CloudBackupService.IsDue(library));
        await CloudBackupService.RunDueAsync(library, CancellationToken.None);
        Assert.False(CloudBackupService.IsDue(library));
        var backup = Assert.Single(_cloud.Backups);
        Assert.StartsWith("MatBill Büro ", backup.Info.Name);
        Assert.EndsWith(".zip", backup.Info.Name);
        using (var zip = new ZipArchive(new MemoryStream(backup.Bytes)))
        {
            Assert.Contains(zip.Entries, entry => entry.FullName == ".thixbill/library.json");
            Assert.Contains(zip.Entries, entry => entry.FullName.EndsWith($"{invoice.Number} Beispiel GmbH.pdf", StringComparison.Ordinal));
        }

        // Ben's computer: the backup of Anna's computer, restored into an empty folder as a library of its own with the same invoice
        _data.UseComputer("ben-pc");
        CloudSyncService.ResetForTests();
        await CloudSyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "Ben-Laptop");
        var listed = Assert.Single(await CloudBackupService.ListAsync());
        Assert.Equal("Anna-PC", listed.DeviceName);
        Assert.False(listed.FromThisComputer);

        var occupied = _data.Path_("belegt");
        Directory.CreateDirectory(occupied);
        await File.WriteAllTextAsync(Path.Combine(occupied, "x.txt"), "x");
        Assert.Equal("folder", (await Assert.ThrowsAsync<BusinessException>(() => CloudBackupService.RestoreAsync(listed.Id, occupied, "Büro (Sicherung)"))).Field);

        var target = _data.Path_("zurück", "Büro");
        var restored = await CloudBackupService.RestoreAsync(listed.Id, target, "Büro (Sicherung)");
        Assert.Equal(LibraryKind.Folder, restored.Kind);
        Assert.Equal(Path.GetFullPath(target), restored.FolderPath);
        await LibraryService.OpenAsync(restored.Id);
        await LibraryService.ScanAsync();
        var back = DocumentService.Find(invoice.Id)!;
        Assert.Equal(invoice.Number, back.Number);
        Assert.Equal(invoice.GrossTotal, back.GrossTotal);
        Assert.NotNull(await DocumentService.PdfAsync(back));
    }

    [Fact]
    public async Task A_damaged_or_foreign_backup_is_never_unpacked()
    {
        await _data.OpenNewAsync();
        await IssuedInvoiceAsync();
        await CloudSyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "Anna-PC");
        var backup = await CloudBackupService.BackUpNowAsync();

        _cloud.CorruptDownloads = true;
        var damaged = await Assert.ThrowsAsync<BusinessException>(() => CloudBackupService.RestoreAsync(backup.Id, _data.Path_("a"), "A"));
        Assert.Contains("beschädigt", damaged.Message);
        Assert.False(Directory.Exists(_data.Path_("a")) && Directory.EnumerateFileSystemEntries(_data.Path_("a")).Any());

        // a ZIP with a path that leaves the folder, and one that is no library
        var evil = _data.Path_("evil.zip");
        using (var zip = ZipFile.Open(evil, ZipArchiveMode.Create))
        {
            zip.CreateEntry(".thixbill/library.json").Open().Dispose();
            using var writer = new StreamWriter(zip.CreateEntry("../draußen.txt").Open(), Encoding.UTF8);
            writer.Write("x");
        }

        Assert.Throws<BusinessException>(() => CloudBackupService.Unpack(evil, _data.Path_("b")));
        Assert.False(File.Exists(_data.Path_("draußen.txt")));
        var foreign = _data.Path_("foreign.zip");
        using (var zip = ZipFile.Open(foreign, ZipArchiveMode.Create))
        {
            zip.CreateEntry("notiz.txt").Open().Dispose();
        }

        Assert.Contains("keine Ablage", Assert.Throws<BusinessException>(() => CloudBackupService.Unpack(foreign, _data.Path_("c"))).Message);

        // a MatBill library is backed up by MatBill
        Assert.False(CloudBackupService.CanBackUp(new Library { Kind = LibraryKind.MatBill }));
    }
}
