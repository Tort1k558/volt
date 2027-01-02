using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Windows.Crashes;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>What is said after a test: never "passed" for one that did not end, and never "the PC went down" for one that was closed.</summary>
[Collection(LanguageCollection.Name)]
public class StabilityAnswerTests
{
    private static readonly DateTime Day = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Volt closed during a check, Windows restarted in the evening: "The PC went down during the check", and a point against the PC on Crashes.</summary>
    [Theory]
    [InlineData(null, false)] // Volt had ended properly
    [InlineData("shutdown", false)]
    [InlineData("killed", false)]
    [InlineData("crashed", false)]
    [InlineData("pc", true)]
    [InlineData("unknown", true)]
    public void Only_a_PC_that_went_down_went_down(string? kind, bool down) => Assert.Equal(down, RunEnd.PcWentDown(kind is null ? null : new(kind)));

    /// <summary>A check stopped by heat after a quarter of an hour stood as "the last thorough memory test".</summary>
    [Theory]
    [InlineData("""{"errors":0,"durationSeconds":900,"memory":true,"stopReason":"TimeLimit"}""", true)]
    [InlineData("""{"errors":0,"durationSeconds":900,"memory":true,"stopReason":"Temperature"}""", false)]
    [InlineData("""{"errors":0,"durationSeconds":900,"memory":true,"stopReason":"User"}""", false)]
    [InlineData("""{"errors":0,"durationSeconds":900,"memory":true,"stopReason":"TimeLimit","memoryCovered":5,"memoryTotal":32}""", false)]
    public void Only_a_check_that_ended_is_a_thorough_one(string json, bool pass) => Assert.Equal(pass ? Day : null, TestHistory.Read([new(Day, json)], [], null).LastPassUtc);

    [Fact]
    public void A_memory_test_of_a_small_part_is_not_thorough()
    {
        Assert.Null(TestHistory.Read([], [new(Day, """{"errors":0,"minutes":40,"memory":8,"total":32}""")], null).LastPassUtc);
        Assert.Equal(Day, TestHistory.Read([], [new(Day, """{"errors":0,"minutes":40,"memory":26,"total":32}""")], null).LastPassUtc);
        Assert.Equal(7, TestHistory.Read([], [new(Day, """{"errors":7,"minutes":1,"memory":8,"total":32}""")], null).MemoryErrors); // errors always count
    }

    [Fact]
    public void Every_way_into_the_BIOS_after_a_test_knows_of_the_key()
    {
        string before = Loc.Instance.Language;
        try
        {
            DriveEncryption.Assumed = true;
            foreach (string l in Localizer.Languages)
            {
                Loc.Instance.SetLanguage(l);
                foreach (string key in new[] { "stab.v.memoryErrors.advice", "stab.v.processorErrors.advice", "stab.v.cores.advice", "mem.answer.cut.text" }) Assert.EndsWith(Loc.T("bios.bitlocker"), BiosNote.With(Loc.T(key)));
                Assert.Equal(Loc.T("stab.v.hot.advice"), BiosNote.With(Loc.T("stab.v.hot.advice")));
                Assert.Contains("32", StressViewModel.MemoryText(12L << 30, 32L << 30));
            }
        }
        finally { DriveEncryption.Assumed = null; Loc.Instance.SetLanguage(before); }
    }

    // ---- days on which the PC ran ----
    [Fact]
    public void Days_on_which_the_PC_was_off_are_no_quiet_days()
    {
        DateTime[] crashes = [Day.AddDays(-9), Day.AddDays(-6), Day.AddDays(-3)]; // every three days: nine quiet ones are needed
        var now = Day.AddDays(20);
        Assert.Equal("helped", CrashInvestigator.Judge(crashes, Day, now).Kind);
        DateTime[] signs = [Day.AddDays(1), Day.AddDays(1).AddHours(3), Day.AddDays(2), Day.AddDays(19)];
        var outcome = CrashInvestigator.Judge(crashes, Day, now, from => RunDays.Since(signs, Day.AddDays(-30), from));
        Assert.Equal(("waiting", 3, 9), (outcome.Kind, outcome.QuietDays, outcome.NeededDays));
        // Where the log does not reach back, every day counts as before.
        Assert.Null(RunDays.Since(signs, Day.AddDays(1), Day));
        Assert.Equal("helped", CrashInvestigator.Judge(crashes, Day, now, from => RunDays.Since(signs, Day.AddDays(1), from)).Kind);
    }

    [Fact]
    public void The_log_of_this_PC_can_be_asked() => Assert.True(RunDays.Read()(DateTime.UtcNow.AddHours(-1)) is null or >= 0);
}
