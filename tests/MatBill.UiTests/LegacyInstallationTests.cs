using Avalonia.Headless.XUnit;
using MatDesktop;
using MatBill.Core.Infrastructure;

namespace MatBill.UiTests;

/// <summary>
/// The take-over of ThixBill (LegacyInstallation with MatDesktop's MatLegacyInstall): ThixBill's names, its data folder moved with thixbill.db as matbill.db, a test run never
/// taking anything over, and a secret ThixBill protected read by MatBill. Every place is a folder of the test; nothing real is touched.
/// </summary>
public sealed class LegacyInstallationTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    [AvaloniaFact]
    public void The_old_names_are_thixbills()
    {
        Assert.Equal("ThixBill", LegacyInstallation.Names.OldProduct);
        Assert.Equal("MatBill", LegacyInstallation.Names.NewProduct);
        Assert.Equal("info.schmoldt.thixbill", LegacyInstallation.Names.OldBundleId);
        Assert.Equal("matbill.db", LegacyInstallation.Names.FileRenames["thixbill.db"]);
        Assert.Equal("matbill.db", Path.GetFileName(AppPaths.DatabaseFile));
    }

    [AvaloniaFact]
    public void ThixBills_data_folder_becomes_matbills()
    {
        var places = MatLegacyPlaces.ForTests(LegacyInstallation.Names, Path.Combine(_data.Folder, "legacy"));
        Directory.CreateDirectory(Path.Combine(places.DataDirectory, "libraries", "0f"));
        File.WriteAllText(Path.Combine(places.DataDirectory, "settings.json"), "{}");
        File.WriteAllText(Path.Combine(places.DataDirectory, "thixbill.db"), "db");
        File.WriteAllText(Path.Combine(places.DataDirectory, "thixbill.db-shm"), "shm");
        var target = Path.Combine(_data.Folder, "new-data");

        var legacy = new MatLegacyInstall(LegacyInstallation.Names, target, places);
        Assert.Equal(MatLegacyAdoption.Adopted, legacy.AdoptData(Path.GetFileName(AppPaths.SettingsFile), Path.GetFileName(AppPaths.DatabaseFile)));
        Assert.Equal("db", File.ReadAllText(Path.Combine(target, "matbill.db")));
        Assert.True(File.Exists(Path.Combine(target, "matbill.db-shm")));
        Assert.True(Directory.Exists(Path.Combine(target, "libraries", "0f")));
    }

    [AvaloniaFact]
    public void A_run_with_its_own_data_folder_takes_nothing_over()
    {
        Assert.True(AppPaths.HasOverride);
        Assert.False(LegacyInstallation.AppliesTo(Path.Combine(_data.Folder, "MatBill.exe")));
        Assert.True(LegacyInstallation.TakeOver(Path.Combine(_data.Folder, "MatBill.exe")));
    }

    [AvaloniaFact]
    public void A_secret_thixbill_protected_is_read()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var old = TokenStore.ProtectAsThixBillForTests("geheim");
        Assert.Equal("geheim", TokenStore.UnprotectForTests(old));
    }
}
