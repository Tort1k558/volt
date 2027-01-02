using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Gpu;
using Volt.Windows.Inventory;
using Volt.Windows.Optimization;

namespace Volt.Tests;

/// <summary>Found in the review before beta.40. No real setting, drive or card is touched.</summary>
[Collection(LanguageCollection.Name)]
public class Review40Tests
{
    // ---- settings ----
    private sealed class Refusing : Tweak
    {
        public override TweakState Read() => TweakState.NotApplied;
        public override string Capture() => "now";
        public override void Apply() => throw new TamperProtectionException();
        public override void Restore(string backup) { }
    }

    /// <summary>Applied long ago, switched on again by Windows, and refused the second time: the note of the first time was thrown away, and with it the only way back.</summary>
    [Fact]
    public void A_refused_change_does_not_lose_the_note_of_an_earlier_one()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "j.json");
        var journal = new OptimizationJournal(file);
        var t = new Refusing { Id = "defender", Category = "security" };
        Assert.Throws<TamperProtectionException>(() => TweakNotes.Apply(t, journal));
        Assert.Null(journal.Find("defender")); // nothing was changed, nothing is to be undone
        journal.Record("defender", "before the first time");
        Assert.Throws<TamperProtectionException>(() => TweakNotes.Apply(t, journal));
        Assert.Equal("before the first time", new OptimizationJournal(file).Find("defender")?.Backup);
    }

    // ---- drives ----
    private static readonly DateTime Day = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid One = new("11111111-0000-0000-0000-000000000001"), Two = new("22222222-0000-0000-0000-000000000002");
    private const long Tb = 1_000_204_886_016;
    private static List<DiskError> Errors(int number) => [new(Day.AddDays(1), 7, number), new(Day.AddDays(2), 154, number)];

    /// <summary>An old drive in a case for USB gives its name without the maker, and its twin of the same size is in the PC.</summary>
    [Fact]
    public void A_drive_windows_knows_by_its_whole_name_is_not_the_one_whose_name_ends_alike()
    {
        List<DiskNow> now = [new(0, "Samsung SSD 870 EVO 1TB", Tb)];
        List<DiskSeen> seen = [new(Day, 0, "Samsung SSD 870 EVO 1TB", 11, One, Tb), new(Day, 3, "SSD 870 EVO 1TB", 7, Two, Tb)];
        Assert.Empty(DiskErrors.OfConnected(Errors(3), seen, now));
        Assert.Equal(0, Assert.Single(DiskErrors.OfConnected(Errors(0), seen, now)).Number); // its own errors stay its own
    }

    /// <summary>All sticks of one maker have one name. The small one was pulled out with errors, the large one is new.</summary>
    [Fact]
    public void A_stick_of_another_size_is_not_blamed_for_the_one_that_is_gone()
    {
        List<DiskNow> now = [new(2, "SanDisk Ultra", 2 * Tb)];
        List<DiskSeen> seen = [new(Day, 2, "SanDisk Ultra", 7, One, Tb), new(Day.AddDays(3), 2, "SanDisk Ultra", 7, Two, 2 * Tb)];
        Assert.Empty(DiskErrors.OfConnected(Errors(2), seen, now));
        // Windows has never noted the present one under its size: the two sources may count differently, and silence would be worse.
        Assert.Single(DiskErrors.OfConnected(Errors(2), seen[..1], now));
    }

    /// <summary>"The PC is slow" blamed a third drive of the same name whose size rules it out; "All checks" did not.</summary>
    [Fact]
    public void Slow_and_all_checks_suspect_the_same_drives()
    {
        List<DiskNow> now = [new(0, "X", Tb), new(1, "X", Tb), new(2, "X", 2 * Tb)];
        List<DiskSeen> seen = [new(Day, 0, "X", 11, default, Tb), new(Day, 1, "X", 11, default, Tb), new(Day, 2, "X", 11, default, 2 * Tb)];
        var faults = DiskErrors.OfConnected(Errors(1), seen, now);
        Assert.Equal((2, true), DiskErrors.OfDrive(faults, 0, "X", Tb));
        Assert.Equal((2, true), DiskErrors.OfDrive(faults, 1, "X", Tb));
        Assert.Equal((0, false), DiskErrors.OfDrive(faults, 2, "X", 2 * Tb));
        // Nobody has the size of the log: then all of the name stay under suspicion, in both places.
        var open = DiskErrors.OfConnected(Errors(1), [new(Day, 1, "X", 11, default, 5)], now);
        Assert.Equal((2, true), DiskErrors.OfDrive(open, 2, "X", 2 * Tb));
    }

    [Fact]
    public void Errors_of_a_drive_without_a_name_are_not_kept_silent()
    {
        Assert.Equal(2, DiskErrors.Unassigned(Errors(1), [new(Day, 1, "", 11, One, Tb)]));
        Assert.Equal(0, DiskErrors.Unassigned(Errors(1), [new(Day, 1, "", 15, One, Tb)])); // an image file that was mounted
    }

    // ---- memory ----
    /// <summary>46 is the latency. Read as 4600 MT/s, a healthy PC with the most sold modules was said to run its memory beyond the rating.</summary>
    [Theory]
    [InlineData("CT16G48C40U5", 4800)]
    [InlineData("CT16G52C42U5", 5200)]
    [InlineData("CT16G56C46U5.M8G1", 5600)]
    [InlineData("CT32G56C46S5", 5600)]
    [InlineData("CT16G60C48U5", 6000)]
    [InlineData("CT16G64C52CU5", 6400)]
    public void Crucial_modules_of_the_fifth_generation_are_read_right(string part, int speed)
    {
        Assert.Equal((speed, "crucial-ddr5"), MemoryModules.RatedSpeed(part));
        var items = new List<HealthItem>();
        HealthCheck.Memory(new ConfigSnapshot { RamModules = [.. "AB".Select(c => new RamModule { Slot = "DIMM 0", Bank = "CHANNEL " + c, PartNumber = part, CapacityBytes = 16L << 30, ConfiguredSpeed = speed })] }, items, blueScreens: 2);
        Assert.DoesNotContain(items, i => i.Key.StartsWith("ram.above", StringComparison.Ordinal));
        Assert.Contains(items, i => i.Key == "ram.speed");
    }

    /// <summary>Plain modules for 3200 that stand at 2133 may also be held by a value somebody has entered. Nobody knows, so it is not promised.</summary>
    [Fact]
    public void Slow_plain_modules_come_with_a_way_to_look() => InBoth(l =>
    {
        var row = new HealthRow(new("memory", "ram.limited", HealthLevel.Info, "2133", "3200"));
        Assert.Contains(l == "ru" ? "Чаще всего" : "Mostly", row.Detail);
        Assert.Contains("BIOS", row.Advice);
        Assert.DoesNotContain("XMP", row.Advice);
    });

    // ---- tests that hang ----
    /// <summary>Overclocking is undone in the BIOS, and the note about the BitLocker key goes by that word.</summary>
    [Fact]
    public void After_a_hang_the_way_into_the_bios_is_called_so() => InBoth(_ =>
    {
        foreach (string key in new[] { "stab.v.hung.advice", "mem.answer.unfinished.hung.text" })
        {
            string text = Loc.T(key);
            Assert.Contains("BIOS", text);
            Assert.True(text.IndexOf("Volt", StringComparison.Ordinal) < text.IndexOf("BIOS", StringComparison.Ordinal)); // the cheap step first
        }
    });

    /// <summary>The automatic tuning went on with the next voltage while a call to the driver still hung from the step before.</summary>
    [Fact]
    public void Tuning_loads_no_card_that_still_hangs()
    {
        using var never = new ManualResetEventSlim();
        var stuck = new Thread(never.Wait) { IsBackground = true };
        stuck.Start();
        LostWorkers.Add(stuck);
        try
        {
            bool asked = false;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var run = AmdTunableGpu.Load(GpuDevice.SoftwareAdapter()!, () => { asked = true; return new(100, 50, 60, 1000, 2000); }, TimeSpan.Zero, TimeSpan.FromSeconds(2), false, CancellationToken.None);
            Assert.Equal((TuneOutcome.DriverReset, false), (run.Outcome, asked));
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "it has loaded the card all the same"); // the software adapter is so slow that the answer alone proves nothing
        }
        finally { never.Set(); stuck.Join(); }
        Assert.False(LostWorkers.Any);
    }

    private static void InBoth(Action<string> test)
    {
        string before = Loc.Instance.Language;
        try { foreach (string l in Volt.Core.Localization.Localizer.Languages) { Loc.Instance.SetLanguage(l); test(l); } }
        finally { Loc.Instance.SetLanguage(before); }
    }
}
