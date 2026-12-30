using Volt.Windows.Crashes;
using Volt.Windows.Inventory;

namespace Volt.Tests;

public class CrashInvestigatorTests
{
    private static CrashInfo Crash(uint code, string date = "2026-08-01", string? driver = null, params ulong[] parameters) =>
        new() { BugCheck = code, TimeUtc = DateTime.Parse(date + "T12:00:00Z", null, System.Globalization.DateTimeStyles.AdjustToUniversal), ProbableDriver = driver, Parameters = parameters };

    private static MemoryModule Module(string slot, string part, int configured, int rated) => new(slot, "", part, 8L << 30, configured, rated, "", 4);

    /// <summary>The history of the reference PC.</summary>
    private static readonly CrashInfo[] Real =
    [
        Crash(0x3B, "2026-11-16", null, 0xC0000005, 0xFFFFF80A10372773, 0xFFFF980BBA516AE0, 0), Crash(0x3B, "2026-11-16", null, 0xC0000005, 0xFFFFF80F0A462773, 0xFFFFAB08C4E44AE0, 0),
        Crash(0x3B, "2026-11-16", null, 0xC0000005, 0xFFFFF807BE8B1CAA, 0xFFFF9805343A9A90, 0), Crash(0x4E, "2026-11-16", null, 0x98), Crash(0x4E, "2026-11-16", null, 0x7),
        Crash(0xA0, "2026-08-06", null, 0x10E, 0xA), Crash(0x154, "2026-08-04"), Crash(0x13A, "2026-08-04", null, 0x11), Crash(0x13A, "2026-07-28", null, 0x11),
        Crash(0x154, "2026-07-13"), Crash(0xA0, "2026-07-06", null, 0x10E, 0xA),
    ];

    [Fact]
    public void Damaged_data_and_an_overclocked_module_make_memory_the_main_suspect()
    {
        var facts = new CrashFacts { Memory = [Module("A1", "AX4U320016G16A", 3200, 3200), Module("B1", "CT8G4DFRA266", 3200, 2666)], ToolDrivers = ["AMD Ryzen Master"], HibernationEnabled = true, Dumps = 0 };
        var suspects = CrashInvestigator.Build(Real, facts);
        Assert.Equal(["memory", "driver", "storage"], suspects.Select(s => s.Id));
        Assert.Contains(suspects[0].Evidence, e => e.Key == "aboveRating" && (string)e.Args[0] == "B1");
        Assert.Equal(["mem.test", "mem.rated", "mem.single"], suspects[0].Steps.Select(s => s.Id));
        var spot = Assert.Single(suspects[1].Evidence, e => e.Key == "sameSpot");
        Assert.Equal([2, "773"], spot.Args);
        Assert.Contains(suspects[1].Steps, s => s.Id == "drv.dumps");
        Assert.Contains(suspects[2].Steps, s => s.Id == "hiber.off");
    }

    [Fact]
    public void Configuration_alone_accuses_nobody()
    {
        var facts = new CrashFacts { Memory = [Module("A", "X", 3600, 2666), Module("B", "Y", 3600, 3600)], ToolDrivers = ["RTCore64"], Dumps = 0 };
        Assert.Empty(CrashInvestigator.Build([], facts));
        // A graphics driver reset does not turn odd memory into a suspect.
        Assert.Equal(["gpu"], CrashInvestigator.Build([Crash(0x116)], facts).Select(s => s.Id));
    }

    [Fact]
    public void Errors_of_the_drive_add_to_a_suspicion_but_make_none()
    {
        var facts = new CrashFacts { SystemDriveErrors = new("ARDOR", 3, new DateTime(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc)) };
        Assert.Empty(CrashInvestigator.Build([], facts));
        Assert.DoesNotContain(CrashInvestigator.Build([Crash(0x116)], facts), s => s.Id == "storage");
        int Score(CrashFacts f) => CrashInvestigator.Build(Real, f).Single(s => s.Id == "storage").Score;
        Assert.Equal(2, Score(facts) - Score(new CrashFacts()));
        Assert.Equal(Score(new CrashFacts()), Score(new CrashFacts { SystemDriveErrors = new("ARDOR", 1, DateTime.UtcNow) }));
        var storage = CrashInvestigator.Build(Real, facts).Single(s => s.Id == "storage");
        Assert.Contains(storage.Evidence, e => e.Key == "driveErrors");
        Assert.Equal("disk.copy", storage.Steps[0].Id);
    }

    [Fact]
    public void A_driver_named_by_dumps_leads()
    {
        var suspects = CrashInvestigator.Build([Crash(0xD1, driver: "bad.sys"), Crash(0x3B, driver: "bad.sys"), Crash(0x1A)], new CrashFacts { Dumps = 3 });
        Assert.Equal("driver", suspects[0].Id);
        Assert.Contains(suspects[0].Evidence, e => e.Key == "named" && (string)e.Args[0] == "bad.sys" && (int)e.Args[1] == 2);
        Assert.DoesNotContain(suspects[0].Steps, s => s.Id == "drv.dumps");
    }

    [Theory]
    [InlineData(1, "waiting")]
    [InlineData(29, "waiting")]
    [InlineData(30, "helped")]
    public void A_change_helped_only_after_three_usual_gaps(int daysLater, string expected)
    {
        // Crash days 10 days apart → 30 quiet days are needed.
        DateTime[] crashes = [new(2026, 1, 1), new(2026, 1, 11), new(2026, 1, 21)];
        var changed = new DateTime(2026, 1, 22);
        var outcome = CrashInvestigator.Judge(crashes, changed, changed.AddDays(daysLater));
        Assert.Equal(expected, outcome.Kind);
        Assert.Equal(30, outcome.NeededDays);
    }

    [Fact]
    public void A_crash_after_the_change_means_it_did_not_help()
    {
        var outcome = CrashInvestigator.Judge([new(2026, 1, 1), new(2026, 3, 1)], new(2026, 2, 1), new(2027, 1, 1));
        Assert.Equal(("failed", 1), (outcome.Kind, outcome.NewCrashes));
    }

    [Theory]
    [InlineData("AMDRyzenMasterDriverV31", "AMD Ryzen Master")]
    [InlineData("RTCore64", "MSI Afterburner (RTCore64)")]
    [InlineData("EneIo64", "ENE RGB")]
    [InlineData("energyDrv", null)]
    [InlineData("tcpip", null)]
    public void Tool_drivers_are_recognised_without_false_matches(string service, string? expected) => Assert.Equal(expected, CrashInvestigator.ToolName(service));
}
