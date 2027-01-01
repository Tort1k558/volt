using Volt.Windows.Crashes;

namespace Volt.Tests;

/// <summary>Crash histories of PCs whose fault is known. The wrong answer makes somebody buy the wrong part.</summary>
public class KnownCulpritTests
{
    private static CrashInfo C(uint code, string? driver = null, params ulong[] parameters) =>
        new() { BugCheck = CrashAnalyzer.Normalize(code), TimeUtc = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), ProbableDriver = driver, Parameters = parameters };

    private static string Top(CrashFacts facts, params CrashInfo[] crashes) => CrashInvestigator.Build(crashes, facts).FirstOrDefault()?.Id ?? "nobody";
    private static readonly CrashFacts WithDumps = new() { Dumps = 5 };

    [Fact]
    public void Bad_memory_hits_a_different_driver_every_time()
    {
        CrashInfo[] crashes = [C(0x1A, "nvhda64v.sys"), C(0x3B, "rtwlane.sys"), C(0xD1, "e1d68x64.sys"), C(0x50, "steamstreamingmicrophone.sys"), C(0x139)];
        var suspects = CrashInvestigator.Build(crashes, WithDumps);
        Assert.Equal("memory", suspects[0].Id);
        Assert.Contains(suspects[0].Evidence, e => e.Key == "scattered");
    }

    [Fact]
    public void A_bad_driver_is_named_again_and_again() => Assert.Equal("driver", Top(WithDumps, C(0xD1, "rtwlane.sys"), C(0x139, "rtwlane.sys"), C(0x3B, "rtwlane.sys"), C(0x1A)));

    [Theory]
    [InlineData("nvlddmkm.sys")]
    [InlineData("amdkmdag.sys")]
    public void A_hanging_graphics_driver_is_about_the_graphics_card(string driver)
    {
        Assert.Equal("gpu", Top(WithDumps, C(0x116, driver), C(0x116, driver), C(0x119, driver)));
        Assert.Equal("gpu", Top(WithDumps, C(0xD1, driver), C(0x3B, driver)));
    }

    [Theory]
    [InlineData(0x124u)]
    [InlineData(0x101u)]
    public void Hardware_errors_are_not_blamed_on_whatever_was_running(uint code) => Assert.Equal("cpu", Top(WithDumps, C(code, "somedriver.sys"), C(code, "somedriver.sys")));

    [Theory]
    [InlineData(0x133u)]
    [InlineData(0xC2u)]
    [InlineData(0x7Fu)]
    [InlineData(0x3Du)]
    [InlineData(0x1000007Eu)] // minidumps carry this form of 0x7E
    public void Common_codes_always_have_a_suspect(uint code) => Assert.Equal("driver", Top(WithDumps, C(code)));

    [Fact]
    public void Errors_of_a_core_accuse_the_processor_and_not_the_memory() =>
        Assert.Equal("cpu", Top(new CrashFacts { Dumps = 5, CpuTestErrors = 3 }, C(0x3B), C(0x1E)));

    [Fact]
    public void Parts_of_windows_are_bystanders()
    {
        Assert.True(CrashAnalyzer.IsWindowsPart("win32kfull.sys"));
        Assert.True(CrashAnalyzer.IsWindowsPart("TCPIP.sys"));
        Assert.True(CrashAnalyzer.IsWindowsPart("intelppm.sys"));
        Assert.False(CrashAnalyzer.IsWindowsPart("nvlddmkm.sys"));
        Assert.False(CrashAnalyzer.IsWindowsPart("rtwlane.sys"));
        Assert.False(CrashAnalyzer.IsWindowsPart("ksapi64.sys")); // a tool, only similar to ks.sys
    }

    // ---- what earlier tests say ----
    private static readonly DateTime Day = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private static TestRun Stress(int day, int errors, double seconds, bool memory, string worker = "RAM #0") => new(Day.AddDays(day),
        $$"""{"errors":{{errors}},"durationSeconds":{{seconds}},"cpu":true,"memory":{{(memory ? "true" : "false")}},"recentErrors":[{{(errors > 0 ? $$"""{"Worker":"{{worker}}","Kind":"x"}""" : "")}}]}""");

    [Fact]
    public void A_test_of_five_seconds_proves_nothing()
    {
        Assert.Null(TestHistory.Read([Stress(0, 0, 5, true)], [], null).LastPassUtc);
        Assert.Null(TestHistory.Read([Stress(0, 0, 3600, memory: false)], [], null).LastPassUtc); // the memory was not tested
        Assert.Equal(Day, TestHistory.Read([Stress(0, 0, 900, true)], [], null).LastPassUtc);
        Assert.Equal(Day, TestHistory.Read([], [new(Day, """{"errors":0,"bytesTested":5,"minutes":25}""")], null).LastPassUtc);
    }

    [Fact]
    public void Errors_belong_to_the_part_that_made_them()
    {
        var core = TestHistory.Read([Stress(0, 2, 60, true, "CPU #3")], [], null);
        Assert.Equal((0L, 2L), (core.MemoryErrors, core.CpuErrors));
        var ram = TestHistory.Read([Stress(0, 2, 60, true)], [new(Day, """{"errors":7}""")], null);
        Assert.Equal((9L, 0L), (ram.MemoryErrors, ram.CpuErrors));
    }

    [Fact]
    public void Errors_from_before_the_repair_no_longer_count()
    {
        var before = TestHistory.Read([], [new(Day, """{"errors":7}"""), new(Day.AddDays(5), """{"errors":0,"minutes":40}""")], Day.AddDays(2));
        Assert.Equal((0L, (DateTime?)Day.AddDays(5)), (before.MemoryErrors, before.LastPassUtc));
    }

    [Fact]
    public void Broken_records_are_skipped() => Assert.Equal(0, TestHistory.Read([new(Day, "{"), new(Day, "[]")], [], null).MemoryErrors);

    private static CrashInfo Asked(ulong first, string top, string? driver = null) => new() { BugCheck = 0x139, TimeUtc = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), Parameters = [first, 0xFFFFA00012345678, 0, 0], StackDrivers = [top, "win32k.sys"], ProbableDriver = driver };

    /// <summary>PowerToys, Seelen UI and Windhawk ask monitors for their brightness; Volt sent their users to test the memory.</summary>
    [Fact]
    public void A_question_to_a_monitor_is_not_blamed_on_the_memory()
    {
        var suspects = CrashInvestigator.Build([Asked(2, "win32kfull.sys"), Asked(2, "win32kfull.sys")], WithDumps);
        Assert.Equal(["monitor"], suspects.Select(s => s.Id));
        Assert.Equal("crash.hint.monitor", CrashAnalyzer.HintKey(Asked(2, "win32kfull.sys")));
    }

    /// <summary>Microsoft names drivers as the common cause of damaged lists; the memory is looked at as well.</summary>
    [Fact]
    public void Other_damaged_structures_point_to_a_driver_and_then_to_the_memory()
    {
        Assert.Equal("driver", Top(WithDumps, Asked(3, "win32kfull.sys"))); // a damaged list, not an overrun
        Assert.Equal("driver", Top(WithDumps, Asked(2, "tcpip.sys")));
        Assert.Equal(["driver", "memory"], CrashInvestigator.Build([C(0x139)], WithDumps).Select(s => s.Id));
        Assert.Equal("driver", Top(WithDumps, Asked(2, "win32kfull.sys", "bad.sys")));
        Assert.Equal("crash.hint.overwritten", CrashAnalyzer.HintKey(C(0x139)));
    }
}
