using System.Globalization;
using System.Net.Http.Headers;
using MatCloud.Contract;
using MatCloud.Contract.Backups;
using MatCloud.Contract.Mail;

namespace MatBill.Core.Infrastructure;

/// <summary>
/// The HTTP calls of MatBill to MatCloud: a thin wrapper around <see cref="MatCloudClient"/> (the copied contract) for the sign-in, the account
/// and the general sync (<see cref="SyncContract"/>, app <see cref="CloudApps.Bill"/>), mail through the cloud and backups. One instance per server and token. Only
/// <see cref="Business.CloudSyncService"/>, <see cref="Business.InvoiceMailService"/> and <see cref="Business.CloudBackupService"/> use it. Errors are <see cref="CloudException"/> of the contract.
/// </summary>
internal sealed class CloudClient : IDisposable
{
    private readonly MatCloudClient _client;

    private CloudClient(string serverUrl, string? token) =>
        _client = new MatCloudClient(serverUrl, token, UserAgent, HandlerForTests?.Invoke());

    /// <summary>Tests talk to an in-memory server.</summary>
    internal static Func<HttpMessageHandler>? HandlerForTests { get; set; }

    /// <summary>"MatBill/0.1.42-20261115 (Windows)": the cloud shows the version with the device.</summary>
    public static string UserAgent => $"MatBill/{Token(AppInfo.Version)} ({Token(AppInfo.PlatformName)})";

    public static CloudClient Create(string serverUrl, string? token) => new(serverUrl, token);

    public Task<DeviceLoginResponse> LoginAsync(string userName, string password, string deviceName, CancellationToken cancellationToken) =>
        _client.LoginAsync(new DeviceLoginRequest(userName, password, deviceName, AppInfo.PlatformName, AppInfo.Version, CloudApps.Bill), cancellationToken);

    public Task<DeviceLinkStart> StartLinkAsync(string deviceName, CancellationToken cancellationToken) =>
        _client.StartLinkAsync(new DeviceLinkRequest(deviceName, AppInfo.PlatformName, AppInfo.Version, CloudApps.Bill), cancellationToken);

    public Task<DeviceLoginResponse> WaitForLinkAsync(DeviceLinkStart start, CancellationToken cancellationToken) =>
        _client.WaitForLinkAsync(start, cancellationToken);

    public Task<DeviceLoginResponse?> RedeemHandoffAsync(DeviceHandoff handoff, CancellationToken cancellationToken) =>
        _client.RedeemHandoffAsync(handoff, cancellationToken);

    public Task LogoutAsync(CancellationToken cancellationToken) => _client.LogoutAsync(cancellationToken);

    public Task<SyncChangeSet> GetChangesAsync(long since, int limit, CancellationToken cancellationToken) =>
        _client.GetChangesAsync(since, limit, cancellationToken);

    public Task<WaitResult> WaitAsync(long since, int timeoutSeconds, CancellationToken cancellationToken) =>
        _client.WaitAsync(since, timeoutSeconds, cancellationToken);

    public Task<SyncPushResponse> PushAsync(SyncPushRequest request, CancellationToken cancellationToken) =>
        _client.PushAsync(request, cancellationToken);

    public Task<MailStatus> GetMailStatusAsync(CancellationToken cancellationToken) => _client.GetMailStatusAsync(cancellationToken);

    public Task<MailSent> SendMailAsync(MailMessage message, CancellationToken cancellationToken) => _client.SendMailAsync(message, cancellationToken);

    public Task<BackupList> ListBackupsAsync(CancellationToken cancellationToken) => _client.ListBackupsAsync(cancellationToken);

    public Task<BackupInfo> UploadBackupAsync(string name, Stream content, int keep, CancellationToken cancellationToken) =>
        _client.UploadBackupAsync(name, content, cancellationToken, keep);

    public Task DownloadBackupAsync(string id, Stream destination, CancellationToken cancellationToken) =>
        _client.DownloadBackupAsync(id, destination, cancellationToken);

    public Task DeleteBackupAsync(string id, CancellationToken cancellationToken) => _client.DeleteBackupAsync(id, cancellationToken);

    public void Dispose() => _client.Dispose();

    /// <summary>Only what a User-Agent header allows (letters, digits, '.', '-', '_').</summary>
    private static string Token(string text)
    {
        var token = new string(text.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '-').ToArray()).Trim('-');
        return token.Length > 0 ? token : "unknown";
    }
}
