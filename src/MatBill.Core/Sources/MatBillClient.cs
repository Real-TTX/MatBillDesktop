using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatBill.Core.Files;
using MatBill.Core.Infrastructure;
using MatBill.Core.Models;
using MatBill.Core.Platform;

namespace MatBill.Core.Sources;

/// <summary>What <c>GET /info</c> of MatBill's app API answers.</summary>
public sealed record MatBillInfo(string Server, string Version, string Client, bool SmallBusiness);

/// <summary>One deleted record of the change feed.</summary>
public sealed record MatBillDeleted(RecordKind Kind, Guid Id);

/// <summary>The change feed of MatBill (<c>GET /changes?since=</c>): the records changed after the cursor, the deleted ones, whether it is everything.</summary>
public sealed record MatBillChanges
{
    public string Cursor { get; init; } = "";

    public bool Full { get; init; }

    public bool HasMore { get; init; }

    public List<Customer> Customers { get; init; } = [];

    public List<Product> Products { get; init; } = [];

    public List<BillDocument> Documents { get; init; } = [];

    public List<RecurringInvoice> Recurring { get; init; } = [];

    public List<Expense> Expenses { get; init; } = [];

    public List<MatBillDeleted> Deleted { get; init; } = [];
}

/// <summary>The cancellation of an invoice as MatBill answers it.</summary>
public sealed record MatBillCancelResult(BillDocument Cancelled, BillDocument Cancellation);

/// <summary>The start of the sign-in of this computer in the browser (<c>POST device/start</c>): the code the person confirms and where.</summary>
public sealed record MatBillDeviceStart(string DeviceCode, string UserCode, string VerificationUrl, int Interval, int ExpiresIn);

/// <summary>What <c>POST device/poll</c> gives once the person allowed this computer: its own key (<c>mbk_…</c>) and who allowed it.</summary>
public sealed record MatBillDeviceToken(string Token, string? AccountName);

/// <summary>An error of MatBill's API (<c>{ "error": "…", "message": "…", "current": … }</c>).</summary>
internal sealed record MatBillError(string Error, string Message, JsonElement? Current);

/// <summary>MatBill's answer to <c>GET /mail</c>: <see cref="Via"/> is <c>smtp</c>, <c>matcloud</c> or <c>none</c>.</summary>
internal sealed record MatBillMailStatus(bool Available, string Via);

/// <summary>
/// The HTTP client of MatBill's API for apps (<c>/api/app/v1</c>, docs/MATBILL-API.md) with the API key of the library. The JSON is the library format
/// (<see cref="LibraryFiles.Options"/>). An unreachable server is a <see cref="StorageException"/>; what MatBill refuses is a <see cref="BusinessException"/>
/// in German.
/// </summary>
internal sealed class MatBillClient : IDisposable
{
    public const string BasePath = "/api/app/v1";

    private readonly HttpClient _http;

    private MatBillClient(HttpClient http) => _http = http;

    /// <summary>Lets the tests answer in place of a server.</summary>
    internal static Func<HttpMessageHandler>? HandlerForTests { get; set; }

    public static MatBillClient Create(string serverUrl, string? apiKey)
    {
        var http = new HttpClient(HandlerForTests?.Invoke() ?? new HttpClientHandler(), disposeHandler: true)
        {
            BaseAddress = new Uri(serverUrl.TrimEnd('/') + BasePath + "/"),
            Timeout = TimeSpan.FromSeconds(60),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"MatBill/{AppInfo.BuildNumber}");
        if (!string.IsNullOrEmpty(apiKey))
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        return new MatBillClient(http);
    }

    public Task<MatBillInfo> InfoAsync(CancellationToken cancellationToken) => SendAsync<MatBillInfo>(HttpMethod.Get, "info", null, cancellationToken);

    /// <summary>The name of this app in MatBill's list of API clients.</summary>
    public const string ClientId = "thixbill"; // the id the servers know this app by (MatPhoto, MatPaper, MatDo, MatBill, MatGate/MatDesk register it): it stays

    /// <summary>Starts the sign-in of this computer: MatBill answers a code that the person confirms in the browser.</summary>
    public async Task<MatBillDeviceStart> StartDeviceSignInAsync(string deviceName, CancellationToken cancellationToken)
    {
        using var response = await PostDeviceAsync("device/start", new { client = ClientId, deviceName }, cancellationToken);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.Unauthorized)
        {
            // a MatBill from before the sign-in in the browser
            throw new StorageException(StorageErrorKind.Unknown, T("Dieser MatBill kennt die Anmeldung im Browser noch nicht – er braucht ein Update.", "This MatBill doesn’t know sign-in in the browser yet – it needs an update."));
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new StorageException(StorageErrorKind.Unknown, await RefusalAsync(response, cancellationToken) ?? F("MatBill hat die Anmeldung abgelehnt ({0}).", "MatBill refused the sign-in ({0}).", (int)response.StatusCode));
        }

        var start = await ReadAsync<MatBillDeviceStart>(response, cancellationToken);
        return string.IsNullOrEmpty(start.DeviceCode) || string.IsNullOrEmpty(start.VerificationUrl)
            ? throw new StorageException(StorageErrorKind.Unknown, T("Der Server hat etwas geantwortet, das diese App nicht lesen kann (ist es wirklich ein MatBill-Server?).", "The server answered something this app can’t read (is it really a MatBill server?)."))
            : start;
    }

    /// <summary>The key of this computer once the person allowed it in the browser; null while it waits (428).</summary>
    public async Task<MatBillDeviceToken?> PollDeviceSignInAsync(string deviceCode, CancellationToken cancellationToken)
    {
        using var response = await PostDeviceAsync("device/poll", new { deviceCode }, cancellationToken);
        if (response.StatusCode is HttpStatusCode.PreconditionRequired or HttpStatusCode.Accepted)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            var error = await ReadErrorAsync(response, cancellationToken);
            throw new StorageException(StorageErrorKind.Authentication, error?.Error switch
            {
                "access_denied" => T("Die Anmeldung wurde in MatBill abgelehnt.", "The sign-in was refused in MatBill."),
                "expired_token" => T("Die Anmeldung ist abgelaufen oder schon erledigt. Bitte noch einmal.", "The sign-in has expired or is already done. Please try again."),
                _ when !string.IsNullOrWhiteSpace(error?.Message) => $"MatBill: {error.Message}",
                _ => T("Die Anmeldung wurde abgelehnt oder ist abgelaufen. Bitte noch einmal.", "The sign-in was refused or has expired. Please try again."),
            });
        }

        var token = await ReadAsync<MatBillDeviceToken>(response, cancellationToken);
        return token.Token?.StartsWith("mbk_", StringComparison.Ordinal) == true
            ? token
            : throw new StorageException(StorageErrorKind.Unknown, T("MatBill hat keinen gültigen Schlüssel geschickt.", "MatBill didn’t send a valid key."));
    }

    public Task<Company> CompanyAsync(CancellationToken cancellationToken) => SendAsync<Company>(HttpMethod.Get, "company", null, cancellationToken);

    /// <summary>Whether MatBill sends mail now and which way (its own mail server, MatCloud or none): <c>GET /mail</c>.</summary>
    public Task<MatBillMailStatus> MailStatusAsync(CancellationToken cancellationToken) => SendAsync<MatBillMailStatus>(HttpMethod.Get, "mail", null, cancellationToken);

    public Task<MatBillChanges> ChangesAsync(string? cursor, CancellationToken cancellationToken) =>
        SendAsync<MatBillChanges>(HttpMethod.Get, string.IsNullOrEmpty(cursor) ? "changes" : $"changes?since={Uri.EscapeDataString(cursor)}", null, cancellationToken);

    public Task<T> PutAsync<T>(string path, T record, CancellationToken cancellationToken) => SendAsync<T>(HttpMethod.Put, path, record, cancellationToken);

    public Task<T> PostAsync<T>(string path, object? body, CancellationToken cancellationToken) => SendAsync<T>(HttpMethod.Post, path, body ?? new { }, cancellationToken);

    public async Task DeleteAsync(string path, CancellationToken cancellationToken)
    {
        using var response = await SendRawAsync(new HttpRequestMessage(HttpMethod.Delete, path), cancellationToken);
    }

    /// <summary>The bytes of a file (a PDF, the logo, a receipt) and its content type; null when MatBill has none (404).</summary>
    public async Task<(byte[] Bytes, string ContentType)?> GetBytesAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendRawAsync(new HttpRequestMessage(HttpMethod.Get, path), cancellationToken);
            return (await response.Content.ReadAsByteArrayAsync(cancellationToken), response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream");
        }
        catch (MatBillNotFoundException)
        {
            return null;
        }
    }

    public async Task<T> UploadAsync<T>(string path, string file, CancellationToken cancellationToken)
    {
        using var content = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(await File.ReadAllBytesAsync(file, cancellationToken));
        bytes.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(bytes, "file", Path.GetFileName(file));
        using var response = await SendRawAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = content }, cancellationToken);
        return await ReadAsync<T>(response, cancellationToken);
    }

    public void Dispose() => _http.Dispose();

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, body.GetType(), LibraryFiles.Options), Encoding.UTF8, "application/json");
        }

        using var response = await SendRawAsync(request, cancellationToken);
        return await ReadAsync<T>(response, cancellationToken);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            return JsonSerializer.Deserialize<T>(text, LibraryFiles.Options) ?? throw new StorageException(StorageErrorKind.Unknown, CoreLanguage.T("MatBill hat eine leere Antwort geschickt.", "MatBill sent an empty answer."));
        }
        catch (JsonException ex)
        {
            throw new StorageException(StorageErrorKind.Unknown, CoreLanguage.T("Der Server hat etwas geantwortet, das diese App nicht lesen kann (ist es wirklich ein MatBill-Server?).", "The server answered something this app can’t read (is it really a MatBill server?)."), ex);
        }
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            using (request)
            {
                response = await _http.SendAsync(request, cancellationToken);
            }
        }
        catch (HttpRequestException ex)
        {
            throw new StorageException(StorageErrorKind.Unreachable, F("MatBill ist nicht erreichbar ({0}).", "MatBill can’t be reached ({0}).", ex.Message), ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new StorageException(StorageErrorKind.Unreachable, T("MatBill antwortet nicht.", "MatBill isn’t answering."), ex);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            var error = await ReadErrorAsync(response, cancellationToken);
            throw response.StatusCode switch
            {
                HttpStatusCode.NotFound when error?.Error is null or "not_found" => new MatBillNotFoundException(),
                HttpStatusCode.Unauthorized => new StorageException(StorageErrorKind.Authentication, T("MatBill kennt diesen API-Schlüssel nicht (gesperrt oder erneuert?).", "MatBill doesn’t know this API key (blocked or renewed?).")),
                HttpStatusCode.Forbidden when error?.Error == "app_not_allowed" => new StorageException(StorageErrorKind.AccessDenied, T("Der API-Schlüssel darf in MatBill nicht wie ein Programm arbeiten – setze bei dem Client das Recht „Darf wie ein Programm alles lesen und ändern (ThixBill)“.", "The API key may not work like a program in MatBill – give the client the right “Darf wie ein Programm alles lesen und ändern (ThixBill)”.")),
                HttpStatusCode.Forbidden => new StorageException(StorageErrorKind.AccessDenied, error?.Message ?? T("MatBill erlaubt das nicht.", "MatBill doesn’t allow this.")),
                HttpStatusCode.TooManyRequests => new StorageException(StorageErrorKind.Unreachable, T("MatBill bremst: zu viele Anfragen. Gleich noch einmal.", "MatBill is slowing down: too many requests. Try again in a moment.")),
                HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable when error?.Error is "send_failed" or "mail_unavailable" => new BusinessException(German(error)),
                >= HttpStatusCode.InternalServerError => new StorageException(StorageErrorKind.Unreachable, F("MatBill hat einen Fehler ({0}).", "MatBill has an error ({0}).", (int)response.StatusCode)),
                _ => new BusinessException(German(error)),
            };
        }
    }

    private async Task<HttpResponseMessage> PostDeviceAsync(string path, object body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, body.GetType(), LibraryFiles.Options), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = null;
        try
        {
            return await _http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new StorageException(StorageErrorKind.Unreachable, F("MatBill ist nicht erreichbar ({0}).", "MatBill can’t be reached ({0}).", ex.Message), ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new StorageException(StorageErrorKind.Unreachable, T("MatBill antwortet nicht.", "MatBill isn’t answering."), ex);
        }
    }

    private static async Task<string?> RefusalAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        => await ReadErrorAsync(response, cancellationToken) is { Message.Length: > 0 } error ? $"MatBill: {error.Message}" : null;

    private static async Task<MatBillError?> ReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return JsonSerializer.Deserialize<MatBillError>(await response.Content.ReadAsStringAsync(cancellationToken), LibraryFiles.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The refusals MatBill knows in German; any other one as MatBill wrote it.</summary>
    private static string German(MatBillError? error) => error?.Error switch
    {
        "conflict" => T("Das wurde inzwischen in MatBill geändert. Lade es neu und ändere es dann.", "This was changed in MatBill in the meantime. Reload it and then change it."),
        "not_draft" => T("Das ist in MatBill schon ausgestellt und lässt sich nicht mehr ändern.", "This is already issued in MatBill and can no longer be changed."),
        "partial_not_supported" => T("MatBill kennt keine Teilzahlungen: gib den ganzen offenen Betrag an.", "MatBill doesn’t support partial payments: enter the whole outstanding amount."),
        "in_use" => T("Das wird in MatBill noch von einem Entwurf oder einer Serie verwendet.", "This is still used by a draft or a recurring invoice in MatBill."),
        "already_invoiced" => T("Aus diesem Angebot wurde in MatBill schon eine Rechnung.", "This quote has already become an invoice in MatBill."),
        "not_issued" => T("Das Dokument ist in MatBill noch nicht ausgestellt.", "The document isn’t issued in MatBill yet."),
        "no_address" => T("Weder die Mail noch das Dokument in MatBill nennt eine Empfängeradresse.", "Neither the mail nor the document in MatBill names a recipient address."),
        "mail_unavailable" => T("MatBill versendet zurzeit keine Mails (kein Mailserver und keine MatCloud eingerichtet).", "MatBill doesn’t send mail at the moment (no mail server and no MatCloud set up)."),
        "send_failed" => F("MatBill konnte die Mail nicht senden: {0}", "MatBill couldn’t send the mail: {0}", error.Message),
        null => T("MatBill hat das abgelehnt.", "MatBill refused this."),
        _ => $"MatBill: {error.Message}",
    };
}

/// <summary>MatBill does not know the record (404).</summary>
internal sealed class MatBillNotFoundException() : Exception("not found");
