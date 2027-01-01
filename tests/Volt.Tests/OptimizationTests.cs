using Microsoft.Win32;
using Volt.Windows.Optimization;

namespace Volt.Tests;

public class OptimizationTests
{
    private static string TestKey() => $@"Software\VoltTests\{Guid.NewGuid():N}";

    [Fact]
    public void Registry_tweak_applies_and_restores_previous_values_exactly()
    {
        string path = TestKey();
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(path)) key.SetValue("Existing", 7, RegistryValueKind.DWord);
            var tweak = new RegistryTweak
            {
                Id = "test", Category = "test",
                Values = [new(RegistryHive.CurrentUser, path, "Existing", 0), new(RegistryHive.CurrentUser, path, "New", "100", RegistryValueKind.String)],
            };
            Assert.Equal(TweakState.NotApplied, tweak.Read());
            string backup = tweak.Capture();
            tweak.Apply();
            Assert.Equal(TweakState.Applied, tweak.Read());
            tweak.Restore(backup);
            using var after = Registry.CurrentUser.OpenSubKey(path)!;
            Assert.Equal(7, after.GetValue("Existing"));
            Assert.Null(after.GetValue("New"));
            Assert.Equal(TweakState.NotApplied, tweak.Read());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void DirectX_setting_keeps_other_pairs()
    {
        Assert.Equal("VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;", DirectXSettingTweak.WithPair("VRROptimizeEnable=0;", "SwapEffectUpgradeEnable", "1"));
        Assert.Equal("SwapEffectUpgradeEnable=1;", DirectXSettingTweak.WithPair("SwapEffectUpgradeEnable=0;", "SwapEffectUpgradeEnable", "1"));
        Assert.Equal("A=1;", DirectXSettingTweak.WithPair("", "A", "1"));

        string path = TestKey();
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(path)) key.SetValue(DirectXSettingTweak.ValueName, "VRROptimizeEnable=0;");
            var tweak = new DirectXSettingTweak { Id = "dx", Category = "test", Setting = "SwapEffectUpgradeEnable", Desired = "1", RootPath = path };
            string backup = tweak.Capture();
            tweak.Apply();
            Assert.Equal(TweakState.Applied, tweak.Read());
            tweak.Restore(backup);
            using var after = Registry.CurrentUser.OpenSubKey(path)!;
            Assert.Equal("VRROptimizeEnable=0;", after.GetValue(DirectXSettingTweak.ValueName));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void Startup_approved_format_matches_task_manager()
    {
        var off = StartupManager.Encode(false, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(12, off.Length);
        Assert.Equal(3, off[0]);
        Assert.Equal(2, StartupManager.Encode(true, DateTime.UtcNow)[0]);

        string path = TestKey();
        try
        {
            Assert.True(StartupManager.IsEnabled(RegistryHive.CurrentUser, path, "App")); // absent = enabled
            using (var key = Registry.CurrentUser.CreateSubKey(path)) key.SetValue("App", off, RegistryValueKind.Binary);
            Assert.False(StartupManager.IsEnabled(RegistryHive.CurrentUser, path, "App"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" -silent", "C:\\Program Files\\App\\app.exe")]
    [InlineData("C:\\Tools\\tool.exe --x", "C:\\Tools\\tool.exe")]
    public void Executable_path_is_extracted(string command, string expected) => Assert.Equal(expected, StartupManager.ExecutablePath(command));

    [Theory]
    [InlineData(24576, 0, 12288, 24576)]       // 24 GB RAM, no data: half of RAM
    [InlineData(8192, 16000, 12288, 24576)]    // 8 GB RAM, 16 GB peak commit: 16000 × 1.25 − 8192 = 11808 → 12 GB
    [InlineData(4096, 0, 4096, 8192)]          // minimum 4 GB
    [InlineData(131072, 0, 32768, 65536)]      // capped at 32 GB
    public void Page_file_recommendation_follows_the_documented_rule(long ram, double peak, int initial, int maximum)
    {
        var (i, m) = PageFile.Recommend(ram, peak);
        Assert.Equal(initial, i);
        Assert.Equal(maximum, m);
    }

    [Fact]
    public void Power_plans_are_parsed_in_any_language()
    {
        var plans = PowerPlanTweak.Parse("GUID схемы питания: 9935e61f-1661-40c5-ae2f-8495027d5d5d  (AMD Ryzen™ High Performance) *\nPower Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)");
        Assert.Equal(2, plans.Count);
        Assert.Equal("AMD Ryzen™ High Performance", plans[0].Name);
        Assert.Equal("381b4222-f694-41f0-9685-ff5bb260df2e", plans[1].Guid);
    }

    [Fact]
    public void Journal_keeps_the_first_backup_and_survives_reload()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "journal.json");
        var journal = new OptimizationJournal(file);
        journal.Record("a", "original");
        journal.Record("a", "changed");
        Assert.Equal("original", new OptimizationJournal(file).Find("a")!.Backup);
        journal.Remove("a");
        Assert.Null(new OptimizationJournal(file).Find("a"));
    }

    [Fact]
    public void Catalog_reads_real_state_without_changing_anything()
    {
        foreach (var t in TweakCatalog.Create())
        {
            var state = t.Read();
            Assert.True(Enum.IsDefined(state), t.Id);
        }
        Assert.All(TweakCatalog.Create().GroupBy(t => t.Id), g => Assert.Single(g));
        // A setting without an effect is never recommended; whoever has applied one still finds it.
        Assert.All(TweakCatalog.Create().Where(t => t.Retired), t => Assert.False(t.Recommended));
        Assert.True(TweakCatalog.Create().Single(t => t.Id == "backgroundapps").Retired); // breaks Start search and the Snipping Tool
        // Whoever chooses a setting reads what it costs, and not only what it brings.
        foreach (string l in Volt.Core.Localization.Localizer.Languages)
            Assert.All(TweakCatalog.Create().Where(t => !t.Retired), t => Assert.True(Volt.Core.Localization.Localizer.Load(l).ContainsKey($"opt.{t.Id}.note"), t.Id));
        Assert.Equal(["svc.diagtrack"], TweakCatalog.Create().Where(t => t.Category == "services" && !t.Retired).Select(t => t.Id));
    }

    /// <summary>Nothing stopped anybody from asking for 32 GB on a drive with 10 GB free.</summary>
    [Theory]
    [InlineData("C:", 10, 28)] // 20 GB of the present file come free, 2 GB stay
    [InlineData("c:", 10, 28)]
    [InlineData("D:", 10, 8)]
    [InlineData("D:", 1, 0)]
    public void Room_for_a_page_file_counts_the_present_one(string drive, int freeGB, int roomGB)
    {
        var state = new PageFileState { Usage = [new(@"C:\pagefile.sys", 20 * 1024, 100, 100)] };
        Assert.Equal(roomGB * 1024, PageFile.RoomMB(state, drive, (long)freeGB << 30));
    }
}
