using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Windows.Crashes;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"How to prevent Windows 10 waking from sleep when traveling in bag?" (superuser.com/questions/958109, 955262, 1131231).</summary>
public class SleepReportTests
{
    private static readonly DateTime Day = new(2026, 12, 20, 22, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void What_has_happened_stands_before_what_is_only_set()
    {
        Assert.Empty(SleepReport.Judge(new() { AfterMinutes = 30, KeptBy = [] }));
        Assert.Empty(SleepReport.Judge(new() { AfterMinutes = null, KeptBy = null, Died = 1, Blind = 1 })); // unknown is no fault, and once may be a power failure
        Assert.Equal(["died", "blind", "drain", "wake", "never", "kept"],
            SleepReport.Judge(new() { Died = 2, Blind = 2, Loss = new(3, 8, 0.4), WakerKind = "timer", AfterMinutes = 0, KeptBy = ["chrome.exe"] }));
        // A PC that cannot sleep needs no other reason.
        Assert.Equal(["unable"], SleepReport.Judge(new() { CanSleep = false, AfterMinutes = 0 }));
        Assert.Equal(["driver"], SleepReport.Judge(new() { CanSleep = false, NoGraphicsDriver = true }));
        Assert.DoesNotContain("driver", SleepReport.Judge(new() { NoGraphicsDriver = true }));
    }

    [Fact]
    public void What_the_PC_can_do_is_read_from_the_system()
    {
        static byte[] With(params int[] set) { var c = new byte[128]; foreach (int i in set) c[i] = 1; return c; }
        Assert.False(SleepFacts.CanSleep(With(7, 9))); // the servers of the tests: they can only shut down
        Assert.False(SleepFacts.CanSleep(With(6, 7)));  // hibernation only
        Assert.True(SleepFacts.CanSleep(With(5)));      // S3
        Assert.True(SleepFacts.CanSleep(With(20)));     // modern standby
        Assert.True(SleepFacts.CanSleep([]));           // no answer is no fault
    }

    // ---- the charge lost in the bag ----
    private static (int, Dictionary<string, string>) Begin(int charge) => (506, new() { ["Reason"] = "15", ["BatteryRemainingCapacityOnEnter"] = $"{charge}", ["BatteryFullChargeCapacityOnEnter"] = "50000" });
    private static (int, Dictionary<string, string>) End(int charge, double hours, double rest = 0.95, string mains = "false") => (507, new()
    {
        ["DurationInUs"] = $"{(long)(hours * 3_600_000_000)}", ["DripsResidencyInUs"] = $"{(long)(hours * rest * 3_600_000_000)}", ["PowerStateAc"] = mains,
        ["BatteryRemainingCapacityOnExit"] = $"{charge}", ["BatteryFullChargeCapacityOnExit"] = "50000",
    });

    [Fact]
    public void A_laptop_that_is_empty_in_the_morning_is_recognised()
    {
        // 50 Wh battery, 8 hours in the bag, 32 % gone, at rest for a third of the time.
        var loss = StandbyLoss.Of(SleepFacts.Pair([Begin(45000), End(29000, 8, 0.33)]))!;
        Assert.Equal((4, 8, 0.33), (Math.Round(loss.PerHour, 2), Math.Round(loss.Hours, 2), Math.Round(loss.Rest, 2)));
        Assert.Equal(["drain"], SleepReport.Judge(new() { Loss = loss }));
        var good = StandbyLoss.Of(SleepFacts.Pair([Begin(45000), End(42000, 8)]))!; // 0.75 % an hour
        Assert.Empty(SleepReport.Judge(new() { Loss = good }));
    }

    [Fact]
    public void Times_that_say_nothing_are_left_out()
    {
        Assert.Null(StandbyLoss.Of(SleepFacts.Pair([Begin(45000), End(44000, 0.2), Begin(44000), End(42000, 0.5)]))); // a few minutes each
        Assert.Null(StandbyLoss.Of(SleepFacts.Pair([Begin(45000), End(20000, 8, mains: "true")])));                    // plugged in at the end
        Assert.Null(StandbyLoss.Of(SleepFacts.Pair([Begin(30000), End(45000, 8)])));                                   // charged meanwhile
        Assert.Empty(SleepFacts.Pair([End(30000, 8)]));                                                                // the log begins in between
        Assert.Empty(SleepFacts.Pair([(506, []), (507, new() { ["EnergyDrain"] = "9000", ["DurationInUs"] = "3600000000" })])); // an older Windows notes no charge
        Assert.Empty(SleepFacts.Pair([]));
    }

    // ---- sleep and Fast Startup ----
    /// <summary>With Fast Startup a normal shutdown is written down like a sleep, with the state 6. On the PC this was found on all 149 "sleeps" were shutdowns.</summary>
    [Fact]
    public void A_shutdown_is_no_sleep()
    {
        static SuddenStop Of(params (string, string)[] data) => StopHistory.Classify(Day, data.ToDictionary(d => d.Item1, d => d.Item2))!;
        Assert.True(Of(("SleepInProgress", "4")).Asleep);
        Assert.True(Of(("SleepInProgress", "5"), ("BootAppStatus", "3221225684")).Asleep); // could not come back from hibernation
        Assert.True(Of(("ConnectedStandbyInProgress", "true")).Asleep);
        Assert.False(Of(("SleepInProgress", "6"), ("BootAppStatus", "3221225684")).Asleep);
        Assert.False(Of(("SleepInProgress", "0")).Asleep);
        Assert.False(Of(("SleepInProgress", "4"), ("PowerButtonTimestamp", "133")).Asleep); // somebody has pressed the button

        static WakeUp Wake(int target, double minutes = 0.5) => new(Day, Day.AddMinutes(minutes), "USB Root Hub (USB 3.0)", "") { Target = target };
        Assert.Equal("device", WakeUps.Judge([Wake(4), Wake(4), Wake(4)])?.Kind);
        Assert.Null(WakeUps.Judge([Wake(6), Wake(6), Wake(6)])); // switched off and soon on again
        Assert.Equal([true, true, true, false], new[] { 0, 4, 5, 6 }.Select(t => Wake(t).FromSleep));
        const string xml = "<Event><EventData><Data Name='SleepTime'>2026-12-21T20:49:37Z</Data><Data Name='WakeTime'>2026-12-22T07:23:49Z</Data><Data Name='TargetState'>6</Data></EventData></Event>";
        Assert.Equal(6, WakeUps.Parse(xml)!.Target);
    }

    [Fact]
    public void The_button_right_after_waking_means_a_black_screen()
    {
        static SuddenStop Stop(string kind, double minutes) => new(Day.AddMinutes(minutes + 0.3), kind) { BootUtc = Day.AddMinutes(minutes) };
        DateTime[] woke = [Day, Day.AddDays(1)];
        Assert.Equal(1, SleepFacts.Blind([Stop("button", 3)], woke));
        Assert.Equal(2, SleepFacts.Blind([Stop("button", 3), Stop("button", 24 * 60 + 5)], woke));
        Assert.Equal(0, SleepFacts.Blind([Stop("button", 240), Stop("power", 3), Stop("button", -5)], woke)); // hours later, no button, before it
        Assert.Equal(0, SleepFacts.Blind([Stop("button", 3)], []));
    }

    // ---- languages ----
    /// <summary>The names of the sections as they stand in powercfg.exe.mui of each language. French has a space before the colon, and nothing was ever found there.</summary>
    [Theory]
    [InlineData("DISPLAY:", "SYSTEM:", "AWAYMODE:", "EXECUTION:")]
    [InlineData("DISPLAY:", "SYSTEM:", "AWAYMODE:", "ВЫПОЛНЕНИЕ:")]
    [InlineData("DISPLAY:", "SYSTEM:", "AWAYMODE:", "AUSFÜHRUNG:")]
    [InlineData("DISPLAY :", "SYSTEM :", "AWAYMODE :", "EXÉCUTION :")]
    [InlineData("DISPLAY\u00A0:", "SYSTEM\u00A0:", "AWAYMODE\u00A0:", "EXÉCUTION\u00A0:")]
    [InlineData("DISPLAY:", "SYSTEM:", "AWAYMODE:", "実行:")]
    public void Who_keeps_the_PC_awake_is_found_in_every_language(string display, string system, string away, string execution)
    {
        string text = $"{display}\r\n[PROCESS] \\Device\\HarddiskVolume3\\mpv.exe\r\nLecture vidéo :\r\n\r\n{system}\r\n[DRIVER] Realtek Audio (HDAUDIO\\X)\r\n\r\n{away}\r\nNone.\r\n\r\n{execution}\r\n[PROCESS] \\Device\\HarddiskVolume3\\Store.exe\r\n";
        Assert.Equal(["mpv.exe", "Realtek Audio"], StayAwake.Parse(text));
    }

    [Fact]
    public void Every_answer_has_its_words_in_both_languages()
    {
        foreach (string l in Localizer.Languages)
        {
            var t = Localizer.Load(l);
            foreach (string key in new[] { "driver", "unable", "died", "blind", "drain", "never", "fine" }) { Assert.True(t.ContainsKey($"trouble.sleep.{key}"), key); Assert.True(t.ContainsKey($"trouble.sleep.{key}.text"), key); }
            foreach (string kind in new[] { "timer", "network", "device" }) Assert.True(t.ContainsKey($"health.wake.{kind}.title") && t.ContainsKey($"health.wake.{kind}.advice"));
        }
    }

    [Fact]
    public void The_real_PC_answers() => Assert.NotNull(SleepReport.Judge(SleepFacts.Look(noGraphicsDriver: false)));
}
