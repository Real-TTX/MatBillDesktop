using MailAddress = System.Net.Mail.MailAddress;
using System.Text;
using MatBill.Core.Documents;
using MatBill.Core.Infrastructure;
using MatBill.Core.Models;
using MatBill.Core.Platform;
using MatBill.Core.Sources;
using MatCloud.Contract;
using MatCloud.Contract.Mail;

namespace MatBill.Core.Business;

/// <summary>How a document leaves this computer by mail (MatDesign docs/CLOUD.md 3): through MatCloud when this computer is signed in and the cloud can send, else in the mail program.</summary>
public enum MailWay
{
    MatBill,
    MatCloud,
    MailProgram,
}

/// <summary>The way a mail goes and the sentence the dialog shows about it ("Wird über MatCloud gesendet …").</summary>
public sealed record MailWayInfo(MailWay Way, string Text);

/// <summary>A mail with a document as the person writes it in the dialog: addresses separated by commas or semicolons.</summary>
public sealed record InvoiceMail
{
    public string To { get; init; } = "";

    public string Cc { get; init; } = "";

    public string Subject { get; init; } = "";

    public string Text { get; init; } = "";
}

/// <summary>
/// Invoices, cancellation invoices and quotes by mail (MatDesign docs/CLOUD.md 2–3). The PDF of the issued document (with the e-invoice inside) is the
/// attachment. **MatCloud** sends it in the name of the account from the cloud's sender address with the company's name, answers go to the company's
/// address; after it went out the document is noted as sent ("Per Mail an … gesendet (MatCloud)"). Without MatCloud the mail is written as an
/// <c>.eml</c> file that the mail program opens as a new mail (Outlook, Apple Mail, Thunderbird): the person sends it there and notes it as sent here.
/// A MatBill library has no way to send through MatBill yet (its app API has no mail route), so it uses the same ways.
/// </summary>
public static class InvoiceMailService
{
    /// <summary>The proposal of the dialog: the recipient's address, a subject with the number and a short German text with the amount and the due date.</summary>
    public static InvoiceMail DraftOf(BillDocument document)
    {
        var company = LibraryService.RequireSession().Index.Company;
        var name = company.Name.Trim();
        var what = WhatOf(document);
        var subject = name.Length > 0 ? $"{what} {document.Number} von {name}" : $"{what} {document.Number}";
        var greeting = document.Recipient.Contact.Trim() is { Length: > 0 } contact ? $"Guten Tag {contact}," : "Guten Tag,";
        var body = new StringBuilder()
            .AppendLine(greeting)
            .AppendLine()
            .AppendLine(document.Type switch
            {
                DocumentType.Quote => $"anbei erhalten Sie unser Angebot {document.Number} über {DocumentFormat.Money(document.GrossTotal)}"
                    + (document.ValidUntil is { } until ? $", gültig bis {DocumentFormat.Date(until)}." : "."),
                DocumentType.Cancellation => $"anbei erhalten Sie die Stornorechnung {document.Number} zur Rechnung {document.CancelsNumber}.",
                _ => $"anbei erhalten Sie die Rechnung {document.Number} über {DocumentFormat.Money(document.GrossTotal)}"
                    + (document.DueDate is { } due ? $", zahlbar bis {DocumentFormat.Date(due)}." : "."),
            })
            .AppendLine()
            .AppendLine("Mit freundlichen Grüßen")
            .Append(name);
        return new InvoiceMail { To = document.Recipient.Email.Trim(), Subject = subject, Text = body.ToString() };
    }

    /// <summary>Which way a mail would go now: MatCloud when this computer is signed in and the cloud says it can send, else the mail program.</summary>
    public static async Task<MailWayInfo> WayAsync(CancellationToken cancellationToken = default)
    {
        // a MatBill library: MatBill sends it (its mail server or its MatCloud) and keeps it in the document's history
        if (LibraryService.RequireSession().Source is MatBillSource matBill)
        {
            try
            {
                var status = await matBill.MailStatusAsync(cancellationToken);
                if (status.Available)
                {
                    return new MailWayInfo(MailWay.MatBill, status.Via == "matcloud"
                        ? T("Wird über MatBill gesendet (MatBill nutzt dafür seine MatCloud) und steht dort im Verlauf der Rechnung.", "Sent through MatBill (MatBill uses its MatCloud for this) and shown there in the invoice’s history.")
                        : T("Wird über MatBill gesendet (mit dem Mailserver aus MatBills Einstellungen) und steht dort im Verlauf der Rechnung.", "Sent through MatBill (with the mail server from MatBill’s settings) and shown there in the invoice’s history."));
                }
            }
            catch (Exception exception) when (exception is StorageException or BusinessException or HttpRequestException or TaskCanceledException)
            {
                Log.Warning($"MatBill's mail status could not be read: {exception.Message}");
            }
        }

        var replyTo = CompanyAddress();
        using var client = await Task.Run(CloudSyncService.ConnectedClient, cancellationToken);
        if (client is not null)
        {
            try
            {
                var status = await client.GetMailStatusAsync(cancellationToken);
                if (status.Available)
                {
                    return new MailWayInfo(MailWay.MatCloud, F("Wird über MatCloud gesendet: von {0} mit dem Namen der Firma", "Sent through MatCloud: from {0} with the company’s name", status.SenderAddress)
                        + (replyTo is null ? "." : F(", Antworten gehen an {0}.", ", replies go to {0}.", replyTo)) + F(" Heute gesendet: {0} von {1}.", " Sent today: {0} of {1}.", status.SentToday, status.DailyLimit));
                }

                return new MailWayInfo(MailWay.MailProgram, (status.Note ?? T("Diese MatCloud versendet keine Mails.", "This MatCloud doesn’t send mail.")) + T(" Die Mail wird in deinem Mailprogramm geöffnet.", " The mail opens in your mail program."));
            }
            catch (Exception exception) when (exception is CloudException or HttpRequestException or TaskCanceledException)
            {
                return new MailWayInfo(MailWay.MailProgram, T("MatCloud ist gerade nicht erreichbar. Die Mail wird in deinem Mailprogramm geöffnet.", "MatCloud can’t be reached right now. The mail opens in your mail program."));
            }
        }

        return new MailWayInfo(MailWay.MailProgram, T("Die Mail wird in deinem Mailprogramm geöffnet (mit MatCloud verbunden ginge sie direkt hinaus).", "The mail opens in your mail program (connected to MatCloud it would go out directly)."));
    }

    /// <summary>
    /// Sends the document the way the dialog showed (<see cref="WayAsync"/>): through MatBill for a MatBill library, else through MatCloud. A problem a
    /// person can fix comes as <see cref="BusinessException"/> at its field or in the words of MatBill or the cloud.
    /// </summary>
    public static async Task<BillDocument> SendAsync(Guid id, InvoiceMail mail, MailWay way, CancellationToken cancellationToken = default)
    {
        if (way != MailWay.MatBill)
        {
            return await SendAsync(id, mail, cancellationToken);
        }

        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        Issued(id);
        var (to, cc) = Check(mail);
        if (session.Source is not MatBillSource matBill)
        {
            throw new BusinessException(T("Diese Ablage liegt nicht in MatBill.", "This library isn’t in MatBill."));
        }

        var sent = await session.ChangeOneByOneAsync(() => matBill.SendMailAsync(session.Index, id, string.Join(", ", to), string.Join(", ", cc), mail.Subject.Trim(), mail.Text, session.Stopping));
        LibraryService.RaiseChanged();
        return sent;
    }

    /// <summary>
    /// Sends the document through MatCloud and notes it as sent. Errors a person can fix come as <see cref="BusinessException"/> at their field
    /// (<c>to</c>, <c>cc</c>, <c>subject</c>) or with the cloud's German words (a limit, no mail server, a refusing mail server).
    /// </summary>
    public static async Task<BillDocument> SendAsync(Guid id, InvoiceMail mail, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        var document = Issued(id);
        var (to, cc) = Check(mail);
        var pdf = await DocumentService.PdfAsync(document);
        using var client = await Task.Run(CloudSyncService.ConnectedClient, cancellationToken) ?? throw new BusinessException(T("Dieser Computer ist nicht mit MatCloud verbunden (Einstellungen › MatCloud).", "This computer isn’t connected to MatCloud (Settings › MatCloud)."));
        var company = session.Index.Company;
        var message = new MailMessage
        {
            To = to,
            Cc = cc.Count > 0 ? cc : null,
            Subject = mail.Subject.Trim(),
            Text = mail.Text,
            SenderName = company.Name.Trim() is { Length: > 0 } name ? name[..Math.Min(name.Length, MailContract.MaxSenderNameLength)] : null,
            ReplyTo = CompanyAddress(),
            Attachments = [new MailAttachment(FileNameOf(document), "application/pdf", pdf)],
        };
        try
        {
            await client.SendMailAsync(message, cancellationToken);
        }
        catch (CloudException exception)
        {
            throw new BusinessException(exception.Message, exception.Field switch
            {
                { } field when field.StartsWith("to", StringComparison.Ordinal) => "to",
                { } field when field.StartsWith("cc", StringComparison.Ordinal) => "cc",
                "subject" => "subject",
                _ => null,
            });
        }
        catch (HttpRequestException)
        {
            throw new BusinessException(T("MatCloud ist nicht erreichbar. Die Mail wurde nicht gesendet.", "MatCloud can’t be reached. The mail wasn’t sent."));
        }

        return await MarkSentAsync(document, $"Per Mail an {string.Join(", ", to)} gesendet (MatCloud)");
    }

    /// <summary>
    /// Writes the mail with the PDF as an <c>.eml</c> file (marked as not sent yet, so the mail program opens it as a new mail) and returns its path. Nothing is
    /// noted: the person sends it in the mail program and presses "Als versendet vermerken".
    /// </summary>
    public static async Task<string> WriteForMailProgramAsync(Guid id, InvoiceMail mail, string? folder = null)
    {
        LibraryService.RequireSession();
        var document = Issued(id);
        var (to, cc) = Check(mail, needsRecipient: false);
        var pdf = await DocumentService.PdfAsync(document);
        var directory = folder ?? LinuxFiles.TemporaryFolder("MatBill-Mail");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Path.ChangeExtension(FileNameOf(document), ".eml"));
        await File.WriteAllTextAsync(path, Eml(to, cc, mail.Subject.Trim(), mail.Text, FileNameOf(document), pdf), new UTF8Encoding(false));
        return path;
    }

    /// <summary>
    /// Opens the mail that <see cref="WriteForMailProgramAsync"/> wrote. Windows and macOS have a program for the file (<paramref name="open"/>); on Linux the mail programs differ in what they
    /// take, and some need the PDF as a file beside it.
    /// </summary>
    public static async Task OpenInMailProgramAsync(string file, Guid id, InvoiceMail mail, Action<string> open)
    {
        if (!OperatingSystem.IsLinux())
        {
            open(file);
            return;
        }

        var document = Issued(id);
        var (to, cc) = Check(mail, needsRecipient: false);
        var pdf = Path.Combine(Path.GetDirectoryName(file)!, FileNameOf(document));
        await File.WriteAllBytesAsync(pdf, await DocumentService.PdfAsync(document));
        if (!await Task.Run(() => LinuxFiles.OpenMail(file, pdf, to, cc, mail.Subject.Trim(), mail.Text)))
        {
            throw new BusinessException(T("Auf diesem Computer ist kein Mailprogramm eingerichtet. Speichere die PDF und hänge sie an deine Mail.", "No mail program is set up on this computer. Save the PDF and attach it to your email."));
        }
    }

    /// <summary>One plain address (no name, no line break), or false.</summary>
    public static bool IsAddress(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed.Any(c => char.IsWhiteSpace(c) || c is '<' or '>' or ',' or ';') || trimmed.Count(c => c == '@') != 1)
        {
            return false;
        }

        return MailAddress.TryCreate(trimmed, out var address) && address.Address == trimmed && address.Host.Contains('.', StringComparison.Ordinal);
    }

    /// <summary>The addresses of a field: separated by commas or semicolons, empty parts left out.</summary>
    public static IReadOnlyList<string> AddressesOf(string text) =>
        text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The name of the attachment: "Rechnung RE-2026-0042.pdf".</summary>
    public static string FileNameOf(BillDocument document)
    {
        var name = $"{WhatOf(document)} {document.Number}".Trim();
        var safe = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' or ':' ? '-' : c).ToArray());
        return safe + ".pdf";
    }

    private static string WhatOf(BillDocument document) => document.Type switch
    {
        DocumentType.Quote => "Angebot",
        DocumentType.Cancellation => "Stornorechnung",
        _ => "Rechnung",
    };

    private static BillDocument Issued(Guid id)
    {
        var document = DocumentService.Find(id) ?? throw new BusinessException(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."));
        return document.IsDraft ? throw new BusinessException(T("Stelle das Dokument zuerst aus – ein Entwurf wird nicht verschickt.", "Issue the document first – a draft isn’t sent.")) : document;
    }

    private static (IReadOnlyList<string> To, IReadOnlyList<string> Cc) Check(InvoiceMail mail, bool needsRecipient = true)
    {
        var to = AddressesOf(mail.To);
        var cc = AddressesOf(mail.Cc);
        if (needsRecipient && to.Count == 0)
        {
            throw new BusinessException(T("An wen soll die Mail gehen?", "Who should the mail go to?"), "to");
        }

        if (to.FirstOrDefault(address => !IsAddress(address)) is { } wrongTo)
        {
            throw new BusinessException(F("„{0}“ ist keine Mailadresse.", "“{0}” isn’t a mail address.", wrongTo), "to");
        }

        if (cc.FirstOrDefault(address => !IsAddress(address)) is { } wrongCc)
        {
            throw new BusinessException(F("„{0}“ ist keine Mailadresse.", "“{0}” isn’t a mail address.", wrongCc), "cc");
        }

        if (to.Count + cc.Count > MailContract.MaxRecipients)
        {
            throw new BusinessException(F("Höchstens {0} Empfänger.", "At most {0} recipients.", MailContract.MaxRecipients), "to");
        }

        var subject = mail.Subject.Trim();
        if (subject.Length == 0 || subject.Length > MailContract.MaxSubjectLength || subject.Any(char.IsControl))
        {
            throw new BusinessException(F("Der Betreff braucht 1 bis {0} Zeichen in einer Zeile.", "The subject needs 1 to {0} characters on one line.", MailContract.MaxSubjectLength), "subject");
        }

        return (to, cc);
    }

    private static string? CompanyAddress()
    {
        var email = LibraryService.RequireSession().Index.Company.Email.Trim();
        return IsAddress(email) ? email : null;
    }

    private static async Task<BillDocument> MarkSentAsync(BillDocument document, string text)
    {
        var session = LibraryService.RequireSession();
        var saved = await session.ChangeOneByOneAsync(() => session.Source.ApplyAsync(session.Index, document with { SentAt = AppClock.Now },
            new Sources.DocumentAction.MarkSent(text), session.Stopping));
        LibraryService.RaiseChanged();
        return saved;
    }

    /// <summary>A MIME mail (RFC 5322) with a text part and the PDF; <c>X-Unsent: 1</c> makes Outlook open it as a draft to send.</summary>
    internal static string Eml(IReadOnlyList<string> to, IReadOnlyList<string> cc, string subject, string text, string fileName, byte[] pdf)
    {
        var boundary = "matbill-" + Guid.NewGuid().ToString("N");
        var mail = new StringBuilder();
        mail.Append("X-Unsent: 1\r\n");
        if (to.Count > 0)
        {
            mail.Append("To: ").Append(string.Join(", ", to)).Append("\r\n");
        }

        if (cc.Count > 0)
        {
            mail.Append("Cc: ").Append(string.Join(", ", cc)).Append("\r\n");
        }

        mail.Append("Subject: ").Append(Encoded(subject)).Append("\r\n")
            .Append("MIME-Version: 1.0\r\n")
            .Append("Content-Type: multipart/mixed; boundary=\"").Append(boundary).Append("\"\r\n\r\n")
            .Append("--").Append(boundary).Append("\r\n")
            .Append("Content-Type: text/plain; charset=utf-8\r\nContent-Transfer-Encoding: base64\r\n\r\n")
            .Append(Base64Lines(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\r\n"))))
            .Append("--").Append(boundary).Append("\r\n")
            .Append("Content-Type: application/pdf; name=\"").Append(Encoded(fileName)).Append("\"\r\n")
            .Append("Content-Disposition: attachment; filename=\"").Append(Encoded(fileName)).Append("\"\r\n")
            .Append("Content-Transfer-Encoding: base64\r\n\r\n")
            .Append(Base64Lines(pdf))
            .Append("--").Append(boundary).Append("--\r\n");
        return mail.ToString();
    }

    private static string Encoded(string text) =>
        text.All(c => c is >= ' ' and <= '~' && c != '"') ? text : "=?utf-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text)) + "?=";

    private static string Base64Lines(byte[] bytes)
    {
        var base64 = Convert.ToBase64String(bytes);
        var lines = new StringBuilder();
        for (var i = 0; i < base64.Length; i += 76)
        {
            lines.Append(base64.AsSpan(i, Math.Min(76, base64.Length - i))).Append("\r\n");
        }

        return lines.ToString();
    }
}
