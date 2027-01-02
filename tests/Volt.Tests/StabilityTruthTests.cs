using System.Diagnostics;
using System.Runtime.InteropServices;
using Volt.Bench;
using Xunit.Abstractions;

namespace Volt.Tests;

/// <summary>
/// Faults of known truth: each is planted, and the test has to find it, in time and by its right name. A sound PC must pass. Every case
/// writes one line of the table ("TRUTH …"). With VOLT_STABILITY_MINUTES set, the sound ones run that long.
/// </summary>
public class StabilityTruthTests(ITestOutputHelper output)
{
    private static readonly double Minutes = double.TryParse(Environment.GetEnvironmentVariable("VOLT_STABILITY_MINUTES"), out double m) ? m : 0;
    private void Tell(string truth, string answer, double seconds) => output.WriteLine($"TRUTH {truth} | {answer} | {seconds:0.0} s");

    private static (MemoryTestStatus Status, string Reason, double Seconds) Memory(MemoryTest test, Action? started = null, int seconds = 120)
    {
        using var done = new ManualResetEventSlim();
        string reason = "";
        test.Stopped += r => { reason = r; done.Set(); };
        var clock = Stopwatch.StartNew();
        test.Start(192L << 20);
        started?.Invoke();
        Assert.True(done.Wait(TimeSpan.FromSeconds(seconds)), "the test did not end");
        return (test.Status(), reason, clock.Elapsed.TotalSeconds);
    }
    private static MemoryTestOptions Small(int passes = 3) => new() { Share = 0.9, Passes = passes, Threads = 2, Hold = TimeSpan.FromMilliseconds(300) };

    /// <summary>The very last word, and only after a while, as when it gets warm.</summary>
    [Fact]
    public unsafe void A_cell_at_the_very_end_that_fails_only_when_warm()
    {
        MemoryTest test = null!;
        bool stop = false;
        Thread heat = null!;
        using (test = new MemoryTest(Small(6)))
        {
            long end = 0;
            var (s, _, seconds) = Memory(test, () =>
            {
                var (ptr, bytes) = test.Blocks[^1];
                end = test.Blocks.Sum(b => b.Bytes) - 8;
                long cell = ptr + (nint)bytes - 8;
                heat = new Thread(() => { Thread.Sleep(1500); while (!Volatile.Read(ref stop)) { *(ulong*)cell ^= 1UL << 37; Thread.Sleep(3); } });
                heat.Start();
            });
            Volatile.Write(ref stop, true);
            heat.Join();
            Tell("memory: last cell, only when warm (after 1.5 s)", $"{s.Errors} errors, bit {string.Join(",", s.BitCounts.Keys)}", seconds);
            Assert.True(s.Errors > 0);
            Assert.All(s.Recent, e => Assert.Equal(end, e.Offset));
            Assert.Equal([37], s.BitCounts.Keys);
        }
    }

    [Fact]
    public unsafe void A_bit_that_falls_over_once_while_the_data_rests()
    {
        MemoryTest test = null!;
        int turn = 0;
        using (test = new MemoryTest(Small(2)) { Resting = () => { if (turn++ == 0) { var (p, _) = test.Blocks[0]; *((ulong*)p + 4711) ^= 1UL << 5; } } })
        {
            var (s, _, seconds) = Memory(test);
            Tell("memory: one bit, one time, while the data rests", $"{s.Errors} error(s) in \"{s.Recent.FirstOrDefault()?.Test}\", bit {string.Join(",", s.BitCounts.Keys)}", seconds);
            Assert.Equal((1, "hold", 4711L * 8), ((int)s.Errors, s.Recent[0].Test, s.Recent[0].Offset));
        }
    }

    /// <summary>One line of the address is dead: two places far from each other are the same one.</summary>
    [Fact]
    public void Two_addresses_that_lead_to_the_same_cell()
    {
        IntPtr section = CreateFileMappingW(-1, 0, 4, 0, 64 << 20, null);
        Assert.NotEqual(0, section);
        var views = new List<IntPtr>();
        try
        {
            using var test = new MemoryTest(Small(1)) { Allocate = size => { var p = MapViewOfFile(section, 0xF001F, 0, 0, size); views.Add(p); return p; } };
            var (s, _, seconds) = Memory(test);
            Tell("memory: a dead address line (two blocks are one)", $"{s.Errors:N0} errors, first in \"{s.Recent.FirstOrDefault()?.Test}\"", seconds);
            Assert.True(s.Errors > 1000);
        }
        finally { foreach (var v in views) UnmapViewOfFile(v); CloseHandle(section); }
    }

    /// <summary>It said "done", and that was filed as passed.</summary>
    [Fact]
    public void A_memory_test_that_breaks_off_inside_has_not_passed()
    {
        int asked = 0;
        using var test = new MemoryTest(Small()) { Free = () => asked++ > 3 ? throw new InvalidOperationException("planted") : (8L << 30, 8L << 30) };
        var (_, reason, seconds) = Memory(test);
        Tell("memory: the test itself breaks off", reason, seconds);
        Assert.Equal("failed", reason);
    }

    private static (StressStatus Status, StressStopReason Reason, double Seconds) Stress(StressTest test, long memory, Action? started = null, int seconds = 90)
    {
        using var done = new ManualResetEventSlim();
        var reason = StressStopReason.None;
        test.Stopped += r => { reason = r; done.Set(); };
        var clock = Stopwatch.StartNew();
        test.Start(memory);
        started?.Invoke();
        Assert.True(done.Wait(TimeSpan.FromSeconds(seconds)), "the check did not end");
        return (test.Status(), reason, clock.Elapsed.TotalSeconds);
    }

    [Fact]
    public void One_core_that_calculates_wrongly_while_all_work()
    {
        int bad = CoreMap.Read().Count - 1;
        using var test = new StressTest(new StressOptions { Memory = false, Duration = TimeSpan.FromSeconds(60) }) { DamageCore = bad };
        var (s, reason, seconds) = Stress(test, 0);
        Tell($"stability: core {bad} of {CoreMap.Read().Count} calculates wrongly, all cores loaded", $"{reason}, cores {string.Join(",", s.FailedCores)}, memory errors {s.MemoryErrors}", seconds);
        Assert.Equal((StressStopReason.Error, 0), (reason, s.MemoryErrors));
        Assert.Equal([bad], s.FailedCores);
    }

    [Fact]
    public unsafe void A_bad_cell_in_the_stability_check_is_not_blamed_on_the_processor()
    {
        bool stop = false;
        Thread heat = null!;
        StressTest test = null!;
        using (test = new StressTest(new StressOptions { MemoryShare = 0.9, MemoryReserveBytes = 0, Threads = 4, Duration = TimeSpan.FromSeconds(60) }))
        {
            var (s, reason, seconds) = Stress(test, 300L << 20, () =>
            {
                var (ptr, bytes) = test.Blocks[^1];
                long cell = ptr + (nint)bytes - 8;
                heat = new Thread(() => { for (int i = 0; i < 20_000 && !Volatile.Read(ref stop); i++) { *(ulong*)cell ^= 2; Thread.Sleep(2); } });
                heat.Start();
            });
            Volatile.Write(ref stop, true);
            heat.Join();
            Tell("stability: a bad cell in the last block", $"{reason}, errors {s.Errors}, of memory {s.MemoryErrors}, cores [{string.Join(",", s.FailedCores)}]", seconds);
            Assert.True(s.MemoryErrors > 0 && s.Errors == s.MemoryErrors && s.FailedCores.Count == 0);
        }
    }

    /// <summary>The check waited for it for ever and stayed "running".</summary>
    [Fact]
    public void A_worker_that_hangs_ends_the_check_and_is_no_pass()
    {
        using var never = new ManualResetEventSlim();
        int calls = 0;
        var test = new StressTest(new StressOptions { Memory = false, Threads = 2, Duration = TimeSpan.FromSeconds(3), HangLimit = TimeSpan.FromSeconds(3) }) { BeforeCheck = () => { if (Interlocked.Increment(ref calls) == 5) never.Wait(); } };
        var (s, reason, seconds) = Stress(test, 0, seconds: 40);
        never.Set();
        test.Dispose();
        Tell("stability: a worker hangs", reason.ToString(), seconds);
        Assert.Equal((StressStopReason.Hung, 0), (reason, s.Errors));
        var profile = new Volt.Desktop.ViewModels.StabilityProfile("cpu", "", TimeSpan.FromMinutes(1), true, false, false);
        Assert.Equal(("warn", "hung"), profile.Evaluate(reason, 0, default, 0));
    }

    /// <summary>"No errors" is about the memory that was reached, and the limit works only with a temperature.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(50.0)]
    public void A_sound_PC_passes_and_says_what_was_reached(double? temperature)
    {
        double t = temperature ?? 0;
        using var test = new StressTest(new StressOptions { MemoryShare = 0.9, MemoryReserveBytes = 0, Threads = 4, Duration = TimeSpan.FromSeconds(8) }, () => temperature is null ? null : t += 0.1);
        var (s, reason, seconds) = Stress(test, 300L << 20);
        Tell($"stability: sound, temperature {(temperature is null ? "unknown" : "known")}", $"{reason}, errors {s.Errors}, {s.MemoryBytesCovered >> 20} of {s.MemoryBytesTested >> 20} MB reached, temperature seen {s.TemperatureSeen}", seconds);
        Assert.Equal((StressStopReason.TimeLimit, 0, temperature is not null), (reason, s.Errors, s.TemperatureSeen));
        Assert.Equal(256L << 20, s.MemoryBytesCovered);
    }

    /// <summary>Everything at once for a long time, while another program takes memory and gives it back. Only on request.</summary>
    [Fact]
    public void A_sound_PC_passes_for_long_under_full_load_and_with_little_room()
    {
        if (Minutes <= 0) return;
        var clock = Stopwatch.StartNew();
        int rounds = 0, asked = 0;
        long tested = 0;
        while (clock.Elapsed.TotalMinutes < Minutes)
        {
            bool tight = rounds % 2 == 1;
            var (free, promise) = MemoryTest.FreeNow();
            // Every other time Windows seems to run short again and again, so blocks are given back in the middle.
            using var memory = new MemoryTest(new MemoryTestOptions { Share = 0.55, Passes = 2, Hold = TimeSpan.FromSeconds(5) }) { Free = () => tight && Interlocked.Increment(ref asked) % 40 == 0 ? (1L << 20, 1L << 20) : MemoryTest.FreeNow() };
            using var ended = new ManualResetEventSlim();
            memory.Stopped += _ => ended.Set();
            memory.Start(free, MemoryTest.Most(free, promise));
            using var load = new StressTest(new StressOptions { MemoryShare = 0.3, Duration = TimeSpan.FromMinutes(Math.Min(3, Minutes)), StopOnError = false, Jumps = rounds % 3 == 2 });
            var (s, reason, _) = Stress(load, MemoryTest.FreeNow().Memory, seconds: 900);
            memory.Stop();
            Assert.True(ended.Wait(TimeSpan.FromMinutes(5)));
            var m = memory.Status();
            tested += m.TestedBytes + s.MemoryBytesTested;
            Assert.Equal((0L, 0, StressStopReason.TimeLimit), (m.Errors, s.Errors, reason));
            rounds++;
        }
        Tell($"sound server, full load, memory given back in every other round, {rounds} rounds", $"no error in {tested >> 30} GB", clock.Elapsed.TotalSeconds);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateFileMappingW(nint file, nint security, uint protect, uint high, uint low, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr MapViewOfFile(IntPtr section, uint access, uint high, uint low, nuint bytes);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnmapViewOfFile(IntPtr view);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(IntPtr handle);
}
