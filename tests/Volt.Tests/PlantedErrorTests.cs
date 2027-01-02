using System.Runtime.InteropServices;
using Volt.Bench;
using Volt.Core.Localization;
using Volt.Core.Sampling;
using Volt.Desktop.ViewModels;
using Volt.Gpu;

namespace Volt.Tests;

/// <summary>Errors planted into the buffers of the tests themselves: what a test does not find here it finds on no PC.</summary>
public class PlantedErrorTests
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr CreateFileMappingW(IntPtr file, IntPtr security, uint protect, uint high, uint low, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr MapViewOfFile(IntPtr mapping, uint access, uint high, uint low, nuint size);
    [DllImport("kernel32.dll")] private static extern bool UnmapViewOfFile(IntPtr address);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    private static readonly Func<(long, long)> Plenty = () => (long.MaxValue, long.MaxValue);
    private static MemoryTestOptions Options(int ms = 20) => new() { Passes = 1, Threads = 1, Hold = TimeSpan.FromMilliseconds(ms) };

    /// <summary>A broken address line: two addresses far from each other end in the same cells. Real here, because the same memory is shown twice.</summary>
    [Fact]
    public void Two_addresses_in_one_place_are_noticed_only_when_everything_is_filled_first()
    {
        const int block = 64 << 20;
        IntPtr mapping = CreateFileMappingW(new(-1), 0, 4, 0, block, null);
        Assert.NotEqual(IntPtr.Zero, mapping);
        var views = new List<IntPtr>();
        try
        {
            long before = -1;
            MemoryTest? test = null;
            using (test = new MemoryTest(Options()) { Free = Plenty, Allocate = size => { var v = MapViewOfFile(mapping, 2, 0, 0, size); views.Add(v); return v; }, Resting = () => { if (before < 0) before = test!.Status().Errors; } })
            {
                using var done = new ManualResetEventSlim();
                test.Stopped += _ => done.Set();
                test.Start(165L << 20);
                Assert.Equal(2, test.Blocks.Count(b => b.Bytes == block));
                Assert.True(done.Wait(TimeSpan.FromMinutes(20)));
                var s = test.Status();
                Assert.Equal(0, before); // the six tests before see nothing at all
                Assert.True(s.Errors > 1_000_000);
                Assert.All(s.Recent, e => Assert.Equal("hold", e.Test));
            }
        }
        finally { foreach (var v in views) UnmapViewOfFile(v); CloseHandle(mapping); }
    }

    /// <summary>A cell that loses its charge while nobody touches it.</summary>
    [Fact]
    public unsafe void A_bit_lost_at_rest_is_found_with_its_place()
    {
        MemoryTest? test = null;
        using (test = new MemoryTest(Options()) { Free = Plenty, Resting = () => { var (ptr, _) = test!.Blocks[1]; ((ulong*)ptr)[777] ^= 1UL << 41; } })
        {
            using var done = new ManualResetEventSlim();
            test.Stopped += _ => done.Set();
            test.Start(165L << 20);
            Assert.True(done.Wait(TimeSpan.FromMinutes(4)));
            var s = test.Status();
            Assert.Equal(2, s.Errors); // one in each round, and the second time the bit had the opposite value
            Assert.All(s.Recent, e => Assert.Equal(("hold", test.Blocks[0].Bytes + 777 * 8, 1UL << 41), (e.Test, e.Offset, e.Flipped)));
            Assert.Equal(ulong.MaxValue, s.Recent[0].Expected ^ s.Recent[1].Expected);
            Assert.Equal(1, s.Progress, 6);
        }
    }

    /// <summary>The data may rest, but other programs must not wait for their memory meanwhile.</summary>
    [Fact]
    public void Memory_is_given_back_during_the_rest_too()
    {
        bool tight = false;
        MemoryTest? test = null;
        using (test = new MemoryTest(Options(60_000)) { Free = () => tight ? (0, 0) : (long.MaxValue, long.MaxValue), Resting = () => tight = true })
        {
            test.Start(330L << 20);
            long all = test.AllocatedBytes;
            Assert.True(SpinWait.SpinUntil(() => tight, TimeSpan.FromMinutes(4)));
            Assert.True(SpinWait.SpinUntil(() => test.AllocatedBytes < all, TimeSpan.FromSeconds(10)));
            Assert.Equal(0, test.Status().Errors);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            test.Stop();
            Assert.True(SpinWait.SpinUntil(() => !test.Status().Running, TimeSpan.FromSeconds(10)));
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
        }
    }

    [Theory]
    [InlineData("address")]
    [InlineData("walking ones")]
    [InlineData("random")]
    [InlineData("inverted random")]
    public unsafe void Every_pattern_of_the_stability_check_notices_a_bad_cell(string pattern)
    {
        using var test = new StressTest(new StressOptions { Cpu = false, Threads = 1, StopOnError = false, MemoryReserveBytes = 0, MemoryShare = 0.9, Duration = TimeSpan.FromMinutes(3) });
        test.Start(80L << 20);
        var (ptr, bytes) = Assert.Single(test.Blocks);
        var cell = (long*)ptr + bytes / 8 / 4 * 3 + 5;
        using var stop = new CancellationTokenSource();
        var damage = new Thread(() => { while (!stop.IsCancellationRequested) { long now = Volatile.Read(ref *cell); Interlocked.CompareExchange(ref *cell, now ^ 1L << 37, now); Thread.SpinWait(50); } }) { IsBackground = true };
        damage.Start();
        bool found = SpinWait.SpinUntil(() => test.Status().RecentErrors.Any(e => e.Kind == pattern), TimeSpan.FromMinutes(2));
        stop.Cancel();
        damage.Join(); // before the memory is given back
        var s = test.Status();
        test.Stop();
        Assert.True(found);
        Assert.Equal(s.Errors, s.MemoryErrors);
    }

    // ---- which part was it? ----
    [Theory]
    [InlineData(3, 0, "processorErrors")]
    [InlineData(3, 3, "memoryErrors")]
    [InlineData(3, 1, "cpuErrors")]
    public void The_part_that_was_wrong_is_named(long errors, long ofMemory, string key)
    {
        Assert.Equal(key, StressViewModel.PartKey(errors, ofMemory));
        foreach (string l in new[] { "en", "ru" }) Assert.True(Localizer.Load(l).ContainsKey($"stab.v.{key}.advice") && Localizer.Load(l).ContainsKey("stab.v." + key));
    }

    [Fact]
    public void A_wrong_result_is_no_error_of_the_memory()
    {
        using var test = new StressTest(new StressOptions { Threads = 1, Memory = false, Duration = TimeSpan.FromMinutes(1) }) { DamageReference = 5 };
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        test.Start(0);
        Assert.True(done.Wait(TimeSpan.FromMinutes(1)));
        Assert.Equal((true, 0), (test.Status().Errors > 0, test.Status().MemoryErrors));
    }

    // ---- jumps of the load ----
    [Fact]
    public void Load_and_rest_follow_each_other()
    {
        Assert.Equal((true, 3.0), LoadRhythm.At(0));
        Assert.Equal((false, 0.5), LoadRhythm.At(3.5));
        Assert.Equal((true, 0.25), LoadRhythm.At(LoadRhythm.Cycle * 1000 + 4.25));
        var on = Enumerable.Range(0, 80_000).Select(i => LoadRhythm.At(i / 1000.0).Load).ToList();
        Assert.Equal(LoadRhythm.Share, on.Count(x => x) / 80_000.0, 3);
        Assert.InRange(LoadRhythm.JumpsIn(TimeSpan.FromMinutes(10)), 290, 310);
        Assert.Equal(40, on.Zip(on.Skip(1)).Count(p => !p.First && p.Second) + 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Errors_are_found_while_the_load_jumps(bool damaged)
    {
        using var test = new StressTest(new StressOptions { Threads = 2, Memory = false, Jumps = true, Duration = TimeSpan.FromSeconds(9) });
        if (damaged) test.DamageCore = 0;
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        test.Start(0);
        Assert.True(done.Wait(TimeSpan.FromMinutes(1)));
        var s = test.Status();
        Assert.Equal(damaged ? StressStopReason.Error : StressStopReason.TimeLimit, s.StopReason);
        Assert.True(s.CpuChunks > 0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("compute")]
    public void The_graphics_card_joins_the_jumps(string damage)
    {
        var adapter = GpuDevice.SoftwareAdapter();
        Assert.NotNull(adapter);
        using var test = new GpuStressTest(adapter, new GpuStressOptions { Duration = TimeSpan.FromSeconds(9), Vram = false, Jumps = true }) { Damage = damage, WorkGroups = 16 };
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        test.Start();
        Assert.True(done.Wait(TimeSpan.FromMinutes(2)));
        Assert.Equal(damage.Length == 0 ? GpuStressStop.TimeLimit : GpuStressStop.Error, test.Status().StopReason);
    }

    // ---- a sensor that lies ----
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);
    private static TemperatureGuard Guard() => new(95, S(10), S(60));
    /// <summary>Second after which the load ends; null when it goes on for an hour.</summary>
    private static (GuardAnswer, int)? Ends(Func<int, double?> sensor)
    {
        var g = Guard();
        for (int t = 0; t < 3600; t++) if (g.Check(sensor(t), S(t)) is var a && a != GuardAnswer.GoOn) return (a, t);
        return null;
    }

    [Fact]
    public void A_sensor_that_sticks_ends_the_load()
    {
        Assert.Equal((GuardAnswer.SensorLost, 60), Ends(_ => 41)); // from the beginning: no processor stays as cool as at rest
        Assert.Equal((GuardAnswer.SensorLost, 180), Ends(t => t < 120 ? 50.125 + t / 8.0 : 65.125)); // later, and it is told in fractions
        Assert.Equal((GuardAnswer.SensorLost, 10), Ends(_ => 0)); // there, and says nothing
        Assert.Equal((GuardAnswer.SensorLost, 39), Ends(t => t < 30 ? 60 + t % 5 : 0));
        Assert.Equal((GuardAnswer.TooHot, 20), Ends(t => t < 20 ? 60 + t : 255));
    }

    [Fact]
    public void A_sound_sensor_is_believed()
    {
        Assert.Null(Ends(t => Math.Min(66, 40 + t))); // a graphics card in whole degrees, held by its fans for an hour
        Assert.Null(Ends(t => 70 + Math.Sin(t / 7.0)));
        Assert.Null(Ends(t => t < 5 ? 0 : 60 + t % 3)); // silent for a moment at the start
        Assert.Null(Ends(_ => null)); // none at all: the user has been told before
        // The short steps of the automatic tuning begin and end at the same temperature.
        var g = new TemperatureGuard(95, S(10));
        for (int t = 0; t < 600; t++) Assert.Equal(GuardAnswer.GoOn, g.Check(70, S(t)));
    }

    // ---- what several tests say ----
    private static readonly DateTime Day = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
    private static MemoryTrial Trial(double hours, long errors, int speed, double rounds = 32, params string[] slots) => new(Day.AddHours(hours), errors, rounds, speed, slots.Length == 0 ? ["A2", "B2"] : slots, 16L * Math.Max(1, slots.Length == 0 ? 2 : slots.Length) << 30);

    [Fact]
    public void The_same_modules_slower_and_without_errors_are_not_broken()
    {
        Assert.Equal("speed", MemoryTrials.Conclude([Trial(0, 14, 3600), Trial(3, 0, 2666)]).Key);
        Assert.Equal("", MemoryTrials.Conclude([Trial(0, 14, 3600), Trial(3, 0, 3600)]).Key); // it only did not happen again
        Assert.Equal("", MemoryTrials.Conclude([Trial(0, 14, 3600), Trial(3, 0, 2666, rounds: 8)]).Key); // a quarter of the work proves nothing
        Assert.Equal("", MemoryTrials.Conclude([Trial(0, 14, 3600), Trial(3, 2, 2666)]).Key);
        Assert.Equal("", MemoryTrials.Conclude([Trial(0, 14, 0), Trial(3, 0, 2666)]).Key); // an older version did not note the speed
        Assert.Equal("", MemoryTrials.Conclude([Trial(-24 * 60, 14, 3600), Trial(3, 0, 2666)]).Key);
        Assert.Equal("", MemoryTrials.Conclude([Trial(3, 0, 2666)]).Key);
        Assert.Equal("", MemoryTrials.Conclude([]).Key);
    }

    [Fact]
    public void Fewer_modules_without_errors_lead_to_the_others()
    {
        Assert.Equal("fewer", MemoryTrials.Conclude([Trial(0, 14, 3200), Trial(3, 0, 3200, 32, "A2")]).Key);
        Assert.Equal("", MemoryTrials.Conclude([Trial(0, 14, 3200), Trial(3, 0, 2133, 32, "A2")]).Key); // slower as well: nobody knows which of both helped
    }

    /// <summary>As the tests are stored. Each of these was told "most likely the speed, no need to replace the modules".</summary>
    [Fact]
    public void Only_comparable_tests_are_compared()
    {
        const long GB = 1L << 30;
        static string Of(int errors, double tested, int rounds, int speed, string[] parts, double released = 0) => System.Text.Json.JsonSerializer.Serialize(new { errors, bytesTested = (long)(tested * rounds * GB), minutes = 60, memory = (long)((tested - released) * GB), released = (long)(released * GB), total = 32 * GB, speed, slots = parts.Select((_, i) => "S" + i).ToArray(), parts, installed = 16 * GB * parts.Length });
        static string Key(string bad, string now) => MemoryTrials.Conclude([MemoryViewModel.TrialOf(Day, bad)!, MemoryViewModel.TrialOf(Day.AddHours(3), now)!]).Key;
        string[] kit = ["KIT-A", "KIT-A"], other = ["KIT-B", "KIT-B"], unnamed = ["", ""];
        string bad = Of(14, 26, 32, 3600, kit);
        Assert.Equal("speed", Key(bad, Of(0, 25, 32, 2666, kit)));
        Assert.Equal("", Key(bad, Of(0, 3, 32, 2666, kit))); // 3 of 32 GB
        Assert.Equal("", Key(bad, Of(0, 26, 7, 2666, kit, released: 21))); // a fifth of the work, and most was given back
        Assert.Equal("", Key(bad, Of(0, 26, 32, 2666, other))); // other modules were bought
        Assert.Equal("speed", Key(Of(14, 26, 32, 3600, unnamed), Of(0, 26, 32, 2666, unnamed))); // the board names none
        Assert.Equal("fewer", Key(bad, Of(0, 11, 32, 3600, ["KIT-A"])));
        Assert.Equal("", Key(bad, Of(0, 11, 32, 3600, ["KIT-B"])));
        Assert.Equal("fewer", Key(Of(3, 12, 32, 3200, ["KIT-A", "KIT-B"]), Of(0, 5, 32, 3200, ["KIT-B"])));
        // A test of beta.32 has none of this.
        Assert.Equal("", Key("""{"errors":14,"bytesTested":800000000000,"minutes":42,"memory":25000000000,"locked":25000000000,"released":0,"total":34000000000}""", Of(0, 25, 32, 2666, kit)));
    }

    [Fact]
    public void One_module_cannot_be_tested_alone()
    {
        Assert.DoesNotContain("mem.step.single", MemoryTrials.Steps(1, false));
        Assert.Contains("mem.step.single", MemoryTrials.Steps(2, false));
        Assert.Contains("mem.step.single", MemoryTrials.Steps(0, false)); // not told by Windows
        Assert.Equal("mem.step.speed", MemoryTrials.Steps(2, true)[0]);
        foreach (string l in new[] { "en", "ru" })
            Assert.All(MemoryTrials.Steps(1, false).Concat(MemoryTrials.Steps(2, true)).Concat(["mem.conclude.speed", "mem.conclude.fewer", "stab.profile.jumps", "stab.profile.jumps.desc", "stab.v.ok.advice.jumps", "stab.interrupted.jumps", .. MemoryTest.Tests.Select(t => "oc.mem.test." + t)]), k => Assert.True(Localizer.Load(l).ContainsKey(k), $"{l}: {k}"));
    }
}
