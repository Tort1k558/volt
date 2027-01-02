using Volt.Bench;
using Volt.Gpu;

namespace Volt.Tests;

/// <summary>A stability test that finds nothing on a broken PC is worse than none; these tests break something on purpose.</summary>
public class StabilityEngineTests
{
    [Fact]
    public void A_single_wrong_bit_never_gets_lost()
    {
        for (int lane = 0; lane < Kernels.ChaosLanes; lane++)
        {
            var good = Kernels.ChaosStart(lane);
            var bad = Kernels.ChaosStart(lane);
            Kernels.Chaos(good, 500);
            Kernels.Chaos(bad, 500);
            Assert.Equal(Kernels.Checksum(good), Kernels.Checksum(bad));
            bad[lane] = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(bad[lane]) ^ 1); // the smallest possible error
            Kernels.Chaos(good, 5000);
            Kernels.Chaos(bad, 5000);
            Assert.NotEqual(Kernels.Checksum(good), Kernels.Checksum(bad));
        }
    }

    [Fact]
    public void The_chaotic_values_stay_alive()
    {
        var state = Kernels.ChaosStart(3);
        Kernels.Chaos(state, 2_000_000);
        Assert.All(state[..Kernels.ChaosLanes], v => Assert.InRange(v, 1e-6, 1));
        Assert.Equal(Kernels.ChaosLanes, state[..Kernels.ChaosLanes].Distinct().Count());
    }

    [Fact]
    public void Every_logical_processor_belongs_to_one_core()
    {
        var cores = CoreMap.Read();
        Assert.NotEmpty(cores);
        var all = cores.SelectMany(c => c).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void One_core_at_a_time_names_the_core_that_is_wrong_and_goes_on()
    {
        int cores = CoreMap.Read().Count, bad = cores - 1;
        using var test = new StressTest(new StressOptions { OneCoreAtATime = true, Memory = false, StopOnError = false, CoreTime = TimeSpan.FromMilliseconds(50), Duration = TimeSpan.FromMinutes(4) });
        var seen = new List<int>();
        test.CoreChanged += c => { lock (seen) seen.Add(c); };
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        test.DamageCore = bad;
        test.Start(0);
        // The wrong core is the last one; when it has its second turn, all others have been checked as well.
        Assert.True(SpinWait.SpinUntil(() => { lock (seen) return seen.Count(c => c == bad) >= 2; }, TimeSpan.FromMinutes(3)));
        test.Stop();
        Assert.True(done.Wait(TimeSpan.FromMinutes(1)));
        Assert.Equal([bad], test.Status().FailedCores);
        lock (seen) Assert.Equal(Enumerable.Range(0, cores), seen.Distinct().Order());
    }

    [Theory]
    [InlineData("compute")]
    [InlineData("step")]
    [InlineData("vram")]
    [InlineData("alias")]
    [InlineData("")]
    public void The_graphics_test_notices_one_wrong_bit(string damage)
    {
        // The software adapter of Windows: no graphics card is needed or loaded.
        var adapter = GpuDevice.SoftwareAdapter();
        Assert.NotNull(adapter);
        using var test = new GpuStressTest(adapter, new GpuStressOptions { Duration = TimeSpan.FromSeconds(damage.Length == 0 ? 1 : 120), Compute = damage is not ("vram" or "alias"), Vram = damage is not ("compute" or "step") }) { Damage = damage, WorkGroups = 16, VramBlocks = damage == "alias" ? 2 : 1 };
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        test.Start();
        Assert.True(done.Wait(TimeSpan.FromMinutes(5)));
        var s = test.Status();
        Assert.True(s.StopReason == (damage.Length == 0 ? GpuStressStop.TimeLimit : GpuStressStop.Error), $"{s.StopReason}: {s.Detail}");
        Assert.Equal(damage is "compute" or "step", s.ComputeErrors > 0);
        Assert.Equal(damage is "vram" or "alias", s.VramErrors > 0);
        if (damage.Length == 0) Assert.True(s.ComputePasses > 0 && s.VramPasses > 0);
    }

    [Fact]
    public void Only_a_restart_of_the_pc_counts_as_a_crash()
    {
        var written = new DateTime(2026, 12, 23, 1, 0, 0, DateTimeKind.Utc);
        string note = $"cores|3|{written.Ticks}";
        Assert.Equal(("cores", 3), Volt.Desktop.ViewModels.StressViewModel.ParseMarker(note, written.AddMinutes(5)));
        Assert.Null(Volt.Desktop.ViewModels.StressViewModel.ParseMarker(note, written.AddHours(-9)));
        Assert.Null(Volt.Desktop.ViewModels.StressViewModel.ParseMarker("cor", written.AddMinutes(5)));
    }

    private static StressStatus Run(Action<StressTest> prepare, StressOptions? options = null)
    {
        using var test = new StressTest(options ?? new StressOptions { Threads = 1, Memory = false, Duration = TimeSpan.FromMinutes(1) });
        prepare(test);
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        test.Start(0);
        Assert.True(done.Wait(TimeSpan.FromMinutes(2)));
        return test.Status();
    }

    [Fact]
    public void A_wrong_result_before_the_load_is_an_error_and_not_a_failed_start()
    {
        var s = Run(t => t.DamageReference = 5);
        Assert.Equal(StressStopReason.Error, s.StopReason);
        // Only the glitches themselves, one for each kind of calculation: the references that were kept are the right ones.
        Assert.Equal(["integer", "floating-point", "AVX2/FMA"], s.RecentErrors.Select(e => e.Kind));
        Assert.All(s.RecentErrors, e => Assert.Contains("before the load", e.Detail));
    }

    [Fact]
    public void An_exception_inside_a_calculation_is_an_error_of_the_processor()
    {
        int n = 0;
        var s = Run(t => t.BeforeCheck = () => { if (++n == 3) throw new NullReferenceException(); });
        Assert.Equal((StressStopReason.Error, "exception", "NullReferenceException"), (s.StopReason, s.RecentErrors[0].Kind, s.RecentErrors[0].Detail));
    }

    [Fact]
    public void Trouble_in_the_window_is_not_blamed_on_the_processor()
    {
        var s = Run(t => t.CoreChanged += _ => throw new InvalidOperationException(), new StressOptions { OneCoreAtATime = true, Memory = false, CoreTime = TimeSpan.FromMilliseconds(20), Duration = TimeSpan.FromSeconds(2) });
        Assert.Equal((StressStopReason.TimeLimit, 0), (s.StopReason, s.Errors));
    }

    [Fact]
    public void A_short_check_admits_that_it_did_not_reach_every_core()
    {
        int cores = CoreMap.Read().Count;
        if (cores < 2) return;
        // On a busy server the first core may not have got its turn after two seconds; then it gets more, but never enough for the second one.
        StressStatus s = default!;
        foreach (int seconds in new[] { 2, 10, 50 })
        {
            s = Run(_ => { }, new StressOptions { OneCoreAtATime = true, Memory = false, CoreTime = TimeSpan.FromMinutes(1), Duration = TimeSpan.FromSeconds(seconds) });
            if (s.CoresChecked > 0) break;
        }
        Assert.Equal((1, cores), (s.CoresChecked, s.Cores));
        Assert.InRange(s.Share, 0.01, 1);
    }
}
