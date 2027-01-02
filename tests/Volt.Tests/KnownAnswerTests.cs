using System.Diagnostics;
using Volt.Desktop.ViewModels;
using Volt.Gpu;
using Xunit.Abstractions;

namespace Volt.Tests;

/// <summary>
/// A card that is wrong in the same way from the first pass on, planted on the software adapter of Windows (WARP). That shows whether Volt
/// notices it; what a real card does, it does not show. VOLT_KNOWN_RUNS: how many sound runs in a row.
/// </summary>
public class KnownAnswerTests(ITestOutputHelper output)
{
    private static readonly StabilityProfile Card = new("gpu", "", TimeSpan.FromMinutes(1), false, false, true);
    private static readonly int Runs = int.TryParse(Environment.GetEnvironmentVariable("VOLT_KNOWN_RUNS"), out int n) ? n : 5;

    private static GpuStressTest Test(string damage = "", double seconds = 60, int level = 0, bool vram = false, Action<int, uint[]>? returned = null, double every = 0.1, uint groups = 64, bool jumps = false, bool proved = false) =>
        new(GpuDevice.SoftwareAdapter()!, new GpuStressOptions { Compute = !vram, Vram = vram, Jumps = jumps, Duration = TimeSpan.FromSeconds(seconds) }) { Damage = damage, WorkGroups = groups, VramBlocks = 1, Level = level, Returned = returned, Proved = proved, KnownEvery = TimeSpan.FromSeconds(every) };

    private static (GpuStressStatus Status, string Said, double Seconds) Run(GpuStressTest test)
    {
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        var clock = Stopwatch.StartNew();
        test.Start();
        Assert.True(done.Wait(TimeSpan.FromMinutes(3)), "the graphics test did not end");
        var s = test.Status();
        return (s, Card.Evaluate(default, 0, s.StopReason, s.ComputeErrors + s.VramErrors, s.Unproved).Key, clock.Elapsed.TotalSeconds);
    }

    [Theory]
    [InlineData("known", "wrongMath", "every unit wrong in whole numbers, from the first time")]
    [InlineData("known-unit", "gpuErrors", "one unit of 32 wrong in whole numbers, from the first time")]
    [InlineData("unit", "gpuErrors", "one unit of 32 wrong in fractions, the same way in every pass")]
    [InlineData("vram", "gpuErrors", "one bit of the video memory wrong from the first writing")]
    public void Once_the_check_is_proved_such_a_card_makes_errors(string damage, string said, string truth)
    {
        using var test = Test(damage, vram: damage == "vram", proved: true);
        var (s, answer, seconds) = Run(test);
        output.WriteLine($"TRUTH {truth} | {answer}, {s.ComputeErrors + s.VramErrors} wrong, after {s.ComputePasses} passes: {s.Detail} | {seconds:0.0} s");
        Assert.Equal(said, answer);
        Assert.Equal(0, s.ComputePasses); // at the first question, not some time later
    }

    /// <summary>As long as no real card has confirmed the new comparisons: a warning, no error, no pass, and nothing for the page Crashes, which adds up these two numbers.</summary>
    [Theory]
    [InlineData("known", "numbers")]
    [InlineData("known-unit", "numbers")]
    [InlineData("unit", "units")]
    public void What_only_the_new_check_finds_is_a_warning(string damage, string by)
    {
        Assert.False(KnownAnswers.Proved);
        using var test = Test(damage, seconds: 2);
        var (s, answer, seconds) = Run(test);
        output.WriteLine($"TRUTH not proved yet: {damage} | {answer}, {s.Unproved} differences, {s.ComputeErrors + s.VramErrors} errors, found by {string.Join(",", s.FoundBy)}, {s.ComputePasses} passes | {seconds:0.0} s");
        Assert.Equal(("unproved", GpuStressStop.TimeLimit, 0L, 0L), (answer, s.StopReason, s.ComputeErrors, s.VramErrors));
        Assert.True(s.Unproved > 0 && s.ComputePasses > 0); // it ran on, so that the older check could confirm it
        Assert.Equal([by], s.FoundBy);
        // Stopped by hand or by heat it is no pass either.
        Assert.Equal(("warn", "unproved"), Card.Evaluate(default, 0, GpuStressStop.User, 0, 1));
    }

    [Theory]
    [InlineData("both", false, "numbers,pass")]
    [InlineData("vram", true, "memory")]
    public void What_the_older_check_finds_too_stays_an_error(string damage, bool vram, string by)
    {
        using var test = Test(damage, vram: vram);
        var (s, answer, _) = Run(test);
        Assert.Equal(("gpuErrors", GpuStressStop.Error), (answer, s.StopReason));
        Assert.Equal(by, string.Join(",", s.FoundBy));
        Assert.Equal(("bad", "driver"), Card.Evaluate(default, 0, GpuStressStop.DeviceLost, 0, 5));
    }

    /// <summary>The memory of the PC or the way there changes a bit once: that accuses no card, and it ends no check.</summary>
    [Fact]
    public void What_is_right_at_the_second_reading_accuses_nobody()
    {
        int asked = 0;
        using var test = Test(seconds: 2, returned: (reading, got) => { if (reading == 1 && asked++ == 0) got[7] ^= 1; });
        var (s, answer, seconds) = Run(test);
        output.WriteLine($"TRUTH one bit wrong on the way to the PC, once | {answer}, {s.ComputeErrors} errors, {s.Doubts} doubt | {seconds:0.0} s");
        Assert.Equal(("ok", 0L, 1), (answer, s.ComputeErrors, s.Doubts));
    }

    [Theory]
    [InlineData(true, "partial")]
    [InlineData(false, "unproved")]
    public void What_is_different_every_time_is_no_pass_and_no_error(bool proved, string said)
    {
        int turn = 0;
        using var test = Test(seconds: 2, returned: (_, got) => got[7] ^= (uint)++turn, proved: proved);
        var (s, answer, seconds) = Run(test);
        output.WriteLine($"TRUTH something else at every reading | {answer}, {s.ComputeErrors} errors, {s.Doubts} doubts | {seconds:0.0} s");
        Assert.Equal((said, 0L), (answer, s.ComputeErrors));
    }

    /// <summary>Written down from a third calculation in another language: shader and processor must not be wrong together.</summary>
    [Theory]
    [InlineData(0, 1u, 0x83EAEA03u)]
    [InlineData(1, 1u, 0x0608C983u)]
    [InlineData(77, 2u, 0x33EF10B6u)]
    [InlineData(4095, 4u, 0xC3C17B81u)]
    public void The_answers_are_the_right_ones(int n, uint seed, uint answer) => Assert.Equal(answer, KnownAnswers.Integers(seed)[n]);

    [Fact]
    public void A_sound_card_passes_at_every_feature_level()
    {
        int checks = 0, runs = 0;
        var levels = new List<string>();
        foreach (int level in new[] { 0xb000, 0xb100, 0xc000, 0xc100 })
        {
            try { GpuDevice.Create(GpuDevice.SoftwareAdapter()!, level).Dispose(); }
            catch (Exception) { continue; } // this Windows does not offer it
            levels.Add($"{level >> 12}.{level >> 8 & 15}");
            for (int i = 0; i < Runs; i++, runs++)
            {
                using var test = Test(seconds: 1, level: level, groups: i % 2 == 0 ? 64u : 100u, every: 0.02, jumps: i % 5 == 4);
                var (s, answer, _) = Run(test);
                Assert.True(answer == "ok" && s.Doubts == 0 && s.KnownChecks > 0, $"{level:x}: {answer}, {s.Detail}");
                checks += (int)s.KnownChecks;
            }
        }
        using (var memory = Test(seconds: 1, vram: true)) { var (s, answer, _) = Run(memory); Assert.Equal(("ok", 0, true), (answer, s.Doubts, s.VramPasses > 0)); }
        output.WriteLine($"TRUTH sound, levels {string.Join(", ", levels)}, {runs} runs | no error in {checks} questions | 0 s");
        Assert.Contains("11.0", levels);
    }

    /// <summary>
    /// What it costs: how long the card waits for the processor. WARP needs too long for the size of a real check, so an eighth is measured;
    /// copying and comparing grow with the size. The way over PCI Express is not in it.
    /// </summary>
    [Fact]
    public void The_card_hardly_waits_for_the_known_answers()
    {
        using var test = Test(seconds: 3, groups: 512, every: 0);
        var (s, answer, seconds) = Run(test);
        double wait = test.Waited.TotalMilliseconds / Math.Max(1, s.KnownChecks) * 8;
        output.WriteLine($"TRUTH cost | {answer}, {s.KnownChecks} questions, {wait:0.00} ms of waiting for each at full size, one in 2 s = {wait / 20:0.00} % | {seconds:0.0} s");
        Assert.Equal("ok", answer);
        Assert.InRange(wait, 0.001, 200);
    }

    [Theory]
    [InlineData(8, 1.0, 1.0, 8)]
    [InlineData(8, 1.0, 1.01, 8)] // the ways back to the processor
    [InlineData(8, 1.0, 4.0, 5)] // three of them lie in the memory of the PC
    [InlineData(8, 0.0, 9.0, 0)]
    [InlineData(8, 1.0, null, 8)] // Windows does not tell
    public void Only_what_clearly_lay_in_the_PC_does_not_count(long tested, double before, double? after, long counts)
    {
        static long GB(double d) => (long)(d * (1L << 30));
        Assert.Equal(counts << 30, KnownAnswers.OnCard(tested << 30, GB(before), after is { } a ? GB(a) : null));
    }

    /// <summary>The gap that was there: compared only with its own first pass, the same card passes.</summary>
    [Fact]
    public void Without_the_questions_such_a_card_passes()
    {
        using var test = new GpuStressTest(GpuDevice.SoftwareAdapter()!, new GpuStressOptions { Vram = false, Known = false, Duration = TimeSpan.FromSeconds(1) }) { Damage = "unit", WorkGroups = 64 };
        var (s, answer, seconds) = Run(test);
        output.WriteLine($"TRUTH before: one unit of 32 wrong in fractions | {answer}, {s.ComputePasses} passes | {seconds:0.0} s");
        Assert.Equal(("ok", 0L), (answer, s.KnownChecks));
    }
}
