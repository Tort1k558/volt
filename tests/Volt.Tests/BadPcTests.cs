using Volt.Core.Model;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>PCs with one thing wrong each: the check has to notice exactly that, and must not cry wolf over harmless things.</summary>
public class BadPcTests
{
    private const long GB = 1L << 30;
    private static DiskDetail Disk(Action<DiskDetail>? change = null) { var d = new DiskDetail { Model = "Test drive", Health = "healthy" }; change?.Invoke(d); return d; }
    private static SmartAttribute Smart(int id, long raw, int value = 100, int threshold = 10) => new(id, "A" + id, value, value, threshold, raw);
    private static List<HealthItem> Storage(DiskDetail d, long free = 200 * GB, long total = 500 * GB) { var items = new List<HealthItem>(); HealthCheck.Space(items, "C:", free, total); HealthCheck.Storage(items, [d]); return items; }

    public static TheoryData<string, HealthLevel, Action<DiskDetail>> Drives => new()
    {
        { "healthy", HealthLevel.Ok, _ => { } },
        { "Windows calls it broken", HealthLevel.Problem, d => d.Health = "critical" },
        { "the drive predicts its failure", HealthLevel.Problem, d => d.PredictFailure = true },
        { "an attribute below its limit", HealthLevel.Problem, d => d.Smart = [Smart(5, 900, value: 5)] },
        { "reallocated sectors", HealthLevel.Warning, d => d.Smart = [Smart(5, 8)] },
        { "sectors waiting for reallocation", HealthLevel.Warning, d => d.Smart = [Smart(197, 1)] },
        { "corrections of a Crucial SSD", HealthLevel.Ok, d => (d.Model, d.MediaType, d.Smart) = ("CT500MX500SSD1", "SSD", [Smart(197, 1)]) },
        { "corrections of a Micron SSD", HealthLevel.Ok, d => (d.Model, d.MediaType, d.Smart) = ("Micron_1100_MTFDDAK512TBN", "SSD", [Smart(197, 1)]) },
        { "worn out", HealthLevel.Warning, d => d.WearPercent = 96 },
        { "unreadable data", HealthLevel.Warning, d => d.ReadErrorsUncorrected = 3 },
        { "hot in the past", HealthLevel.Ok, d => d.Smart = [Smart(190, 0, value: 40, threshold: 45)] },
        { "cable timeouts", HealthLevel.Ok, d => d.Smart = [Smart(188, 4295032833)] },
        { "half used", HealthLevel.Ok, d => d.WearPercent = 50 },
    };

    /// <summary>The exception is narrow: other counters of these SSDs, and the same counter of every other drive, still warn.</summary>
    [Theory]
    [InlineData("CT500MX500SSD1", "SSD", 5)]
    [InlineData("CT500MX500SSD1", "SSD", 187)]
    [InlineData("CT500MX500SSD1", "HDD", 197)]
    [InlineData("Samsung SSD 860 EVO", "SSD", 197)]
    [InlineData("ST2000DM008", "HDD", 197)]
    public void Lost_sectors_still_warn(string model, string media, int counter) =>
        Assert.Equal(HealthLevel.Warning, DiskVerdict.Of(Disk(d => (d.Model, d.MediaType, d.Smart) = (model, media, [Smart(counter, 1)]))).Level);

    [Theory]
    [MemberData(nameof(Drives))]
    public void Drives_are_judged(string what, HealthLevel expected, Action<DiskDetail> change)
    {
        var verdict = DiskVerdict.Of(Disk(change));
        Assert.True(expected == verdict.Level, what);
        Assert.Equal(expected == HealthLevel.Ok, verdict.Reasons.Count == 0);
        // The same drive in the check that the start page uses.
        var items = Storage(Disk(change));
        if (expected == HealthLevel.Ok) Assert.Contains(items, i => i.Key == "disk.healthy");
        else { var item = Assert.Single(items, i => i.Level == expected); Assert.Equal("Test drive", item.Args[0]); Assert.NotEmpty(item.Reasons); Assert.DoesNotContain(items, i => i.Key == "disk.healthy"); }
    }

    [Theory]
    [InlineData(9, 500, true)]
    [InlineData(24, 500, true)]
    [InlineData(6, 60, true)]
    [InlineData(60, 500, false)]
    [InlineData(180, 2000, false)] // 9 % of a large drive are plenty
    public void Low_space_is_about_what_windows_needs(long free, long total, bool low) =>
        Assert.Equal(low, Storage(Disk(), free * GB, total * GB).Any(i => i.Key == "disk.lowSpace"));

    [Fact]
    public void The_whole_check_reports_a_dying_drive_and_a_broken_device()
    {
        var items = HealthCheck.Run(new ConfigSnapshot(), [new DriverEntry("Card", "System", "", "", "", true, 43)], [Disk(d => d.PredictFailure = true)]);
        Assert.Contains(items, i => i.Key == "disk.failing" && i.Level == HealthLevel.Problem);
        Assert.Contains(items, i => i.Key == "devices.problems" && i.Level == HealthLevel.Warning);
    }

    [Fact]
    public void A_device_the_user_switched_off_is_no_problem()
    {
        var items = HealthCheck.Run(new ConfigSnapshot(), [new DriverEntry("Adapter", "Net", "", "", "", true, 22)], []);
        Assert.Contains(items, i => i.Key == "devices.ok");
        Assert.DoesNotContain(items, i => i.Area == "devices" && i.Level is not (HealthLevel.Ok or HealthLevel.NotChecked)); // it stands in the list of drivers
    }

    [Fact]
    public void A_check_that_fails_is_said_and_not_swallowed()
    {
        Func<IEnumerable<HealthItem>> broken = () => throw new InvalidOperationException();
        HealthCheck.ExtraChecks.Add(broken);
        try { Assert.Contains(HealthCheck.Run(new ConfigSnapshot(), [], []), i => i is { Key: "failed", Level: HealthLevel.NotChecked }); }
        finally { HealthCheck.ExtraChecks.Remove(broken); }
    }

    [Theory]
    [InlineData(false, 0, true, "pagefile.off")]
    [InlineData(true, 1, true, "pagefile.auto")]
    [InlineData(false, 1, false, "pagefile.manual")]
    public void Page_file(bool automatic, int files, bool systemSized, string key) => Assert.Equal(key, HealthCheck.PageFileItem(automatic, files, systemSized).Key);

    [Theory]
    [InlineData("Power saver", true, "power.saver")]
    [InlineData("Balanced", true, "power.plan")]
    public void Saving_energy_on_mains_power(string plan, bool mains, string key)
    {
        var s = new ConfigSnapshot();
        s.Conditions.PowerPlan = plan;
        s.Conditions.OnAcPower = mains;
        var items = new List<HealthItem>();
        HealthCheck.Power(s, items);
        Assert.Contains(items, i => i.Key == key);
    }

    /// <summary>Home and the page of checks show the same list; before, Home counted crashes on its own.</summary>
    [Fact]
    public void Crashes_are_checks_like_all_others()
    {
        static List<HealthItem> Of(int stops, int blue, int gpu) { var l = new List<HealthItem>(); HealthCheck.Stopped(l, stops, blue, gpu); return l; }
        Assert.Equal(["crash.stops", "crash.blue", "crash.gpu"], Of(2, 1, 3).Select(i => i.Key));
        Assert.Equal(HealthLevel.Ok, Assert.Single(Of(0, 0, 0)).Level);
        Assert.Contains(HealthCheck.Run(new ConfigSnapshot(), [], []), i => i.Area == "crashes");
    }

    [Fact]
    public void A_program_that_keeps_crashing_is_told()
    {
        static List<HealthItem> Of(params (string App, int Times)[] all)
        {
            var l = new List<HealthItem>();
            HealthCheck.Repeated(l, all.SelectMany(x => Enumerable.Range(0, x.Times).Select(_ => new Volt.Windows.Crashes.AppCrash(DateTime.UtcNow, x.App, "a.dll", "c0000005", "private folder"))).ToList());
            return l;
        }
        Assert.Empty(Of(("game.exe", 9)));
        var i = Assert.Single(Of(("script.exe", 7), ("Script.exe", 5), ("game.exe", 2)));
        Assert.Equal(("crash.program", HealthLevel.Warning), (i.Key, i.Level));
        Assert.Equal(["script.exe", "12"], i.Args); // and no folder: reports contain this
        Assert.Equal(2, Of(("a.exe", 30), ("b.exe", 20), ("c.exe", 15)).Count);
    }

    [Fact]
    public void Every_smart_value_has_a_name_in_both_languages()
    {
        foreach (int id in Enumerable.Range(1, 255)) Assert.DoesNotContain("smart.", Volt.Desktop.ViewModels.DiskCard.SmartTitle(DiskDetails.AttributeName(id)));
        Assert.Equal("something else", Volt.Desktop.ViewModels.DiskCard.SmartTitle("something else"));
    }
}
