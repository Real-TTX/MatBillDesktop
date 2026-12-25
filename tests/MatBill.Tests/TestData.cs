using System.Runtime.CompilerServices;
using MatCloud.Contract;
using MatBill.Core.Business;
using MatBill.Core.Infrastructure;
using MatBill.Core.Models;
using MatBill.Core.Platform;
using MatBill.Core.Sources;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace MatBill.Tests;

/// <summary>
/// A test's own world: a temporary folder, a data folder per "computer" (<see cref="UseComputer"/>: two computers on one share), the token store in memory,
/// no policies, no real cloud, MatBill or file system actions. Tests never touch real data, the Keychain, the registry or LaunchAgents.
/// </summary>
internal sealed class TestData : IDisposable
{
    /// <summary>The data folder outside a test's own world: what comes too late writes here, never into the real MatBill folder of the computer.</summary>
    private static readonly string Outside = Path.Combine(Path.GetTempPath(), "matbill-tests", "outside");

    [ModuleInitializer]
    internal static void StayAwayFromRealData() => AppPaths.UseDirectoryForTests(Outside);

    public TestData()
    {
        Folder = Path.Combine(Path.GetTempPath(), "matbill-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        LibraryService.Close();
        Database.Close();
        TokenStore.UseMemoryForTests(true);
        LauncherLink.Folder = Path.Combine(Folder, "launcher");
        LauncherLink.Forget();
        CloudHandoff.Folder = Path.Combine(Folder, "handoff"); // never the sign-in a real MatLauncher left
        AccessPolicy.UsePolicyReaderForTests(_ => false);
        CloudClient.HandlerForTests = null;
        MatBillClient.HandlerForTests = null;
        FileSystemActions.ForTests = (action, path) => Actions.Add((action, path));
        CloudSyncService.ResetForTests();
        LibraryService.RunsSeriesInBackground = false;
        LibraryService.WatchesInBackground = false;
        CloudSyncService.RunsInBackground = false;
        AppClock.Pin(null);
        UseComputer("anna-pc");
    }

    public string Folder { get; }

    public List<(string Action, string Path)> Actions { get; } = [];

    /// <summary>Another computer: its own data folder (settings, device id, index) – the library folder is the same "share".</summary>
    public void UseComputer(string name)
    {
        LibraryService.Close();
        Database.Close();
        AppPaths.UseDirectoryForTests(Path.Combine(Folder, "computers", name));
        AppInfo.UseMachineNameForTests(name.ToUpperInvariant());
        SettingsStore.Reset();
        SettingsService.Update(settings => settings with { WatchIntervalSeconds = 3600 });
    }

    /// <summary>A new, empty folder library opened on the current computer.</summary>
    public async Task<Library> OpenNewAsync(string name = "Büro")
    {
        var folder = Path.Combine(Folder, name);
        Directory.CreateDirectory(folder);
        return await OpenFolderAsync(folder, name);
    }

    public static async Task<Library> OpenFolderAsync(string folder, string name = "Büro")
    {
        var library = LibraryService.List().FirstOrDefault(item => item.FolderPath == folder)
            ?? LibraryService.Save(new LibraryInput { Name = name, Kind = LibraryKind.Folder, FolderPath = folder });
        await LibraryService.OpenAsync(library.Id);
        await LibraryService.ScanAsync();
        return library;
    }

    /// <summary>The company every issuing test needs (name, address, tax number).</summary>
    public static Task<Company> CompanyAsync(bool smallBusiness = false) => CompanyService.SaveAsync(CompanyService.Get() with
    {
        Name = "Test GmbH",
        Street = "Teststraße 1",
        PostalCode = "12345",
        City = "Teststadt",
        TaxNumber = "12/345/67890",
        Iban = "DE02120300000000202051",
        SmallBusiness = smallBusiness,
    });

    public static async Task<Customer> CustomerAsync(string name = "Beispiel GmbH") =>
        await CustomerService.SaveAsync(new Customer { Name = name, Street = "Hauptstraße 1", PostalCode = "12345", City = "Musterstadt" });

    /// <summary>A saved draft invoice (or quote) for a customer with one position.</summary>
    public static async Task<BillDocument> DraftAsync(Customer customer, decimal price = 100m, DocumentType type = DocumentType.Invoice, decimal quantity = 1m) =>
        await DocumentService.SaveDraftAsync(DocumentService.New(type, customer.Id) with
        {
            Lines = [new DocumentLine { Name = "Beratung", Quantity = quantity, Unit = "Stunde", UnitPrice = price, TaxRate = 19m }],
        });

    public string Path_(params string[] parts) => Path.Combine([Folder, .. parts]);

    public void Dispose()
    {
        CloudSyncService.Stop();
        LibraryService.Close();
        Database.Close();
        CloudClient.HandlerForTests = null;
        MatBillClient.HandlerForTests = null;
        FileSystemActions.ForTests = null;
        AccessPolicy.UsePolicyReaderForTests(null);
        TokenStore.UseMemoryForTests(false);
        CloudHandoff.Folder = CloudHandoff.DefaultFolder();
        LauncherLink.Folder = LauncherLink.DefaultFolder();
        LauncherLink.Forget();
        SettingsStore.Reset();
        AppPaths.UseDirectoryForTests(Outside);
        AppInfo.UseMachineNameForTests(null);
        AppInfo.Pin(null);
        AppClock.Pin(null);
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Where the sources are, for the tests that read them: the folder of MatBill.slnx above the test run.</summary>
internal static class Repository
{
    public static string Root { get; } = Find();

    /// <summary>A file of the repository with LF line ends, whatever git made of them.</summary>
    public static string Read(params string[] path) => File.ReadAllText(Path.Combine([Root, .. path])).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Find()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "MatBill.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("MatBill.slnx was not found above " + AppContext.BaseDirectory);
    }
}
