using Volt.Gpu;

namespace Volt.Tests;

public class GpuAutoTunerTests
{
    private static TuneResult Run(SimulatedGpu gpu, bool quiet = true, CancellationToken token = default, Action<TuneProgress>? report = null) =>
        new GpuAutoTuner(gpu, new TuneOptions { Quiet = quiet }, report).Run(token);

    [Fact]
    public void Finds_the_limit_steps_back_and_fails_only_once()
    {
        var gpu = new SimulatedGpu(); // bursts fail below 1090 mV, the steady load much later
        var r = Run(gpu);
        Assert.Equal(TuneEnd.Done, r.End);
        Assert.Equal((1095, 1125), (r.Limit, r.Voltage)); // 1200 − 7 × 15, plus two steps
        Assert.True(r.ReachedLimit);
        Assert.Equal(1, gpu.Failures);
        Assert.Equal(1080, gpu.LowestSeen);
        Assert.Equal(1125, gpu.Voltage); // applied
        // The reset comes before the next value: a failed voltage never stays on the card.
        int failed = gpu.Log.IndexOf("v1080");
        Assert.Equal("reset", gpu.Log[failed + 1]);
    }

    [Fact]
    public void Quiet_mode_lowers_power_but_keeps_the_speed()
    {
        var r = Run(new SimulatedGpu());
        Assert.True(r.PowerLimit < 0);
        Assert.True(r.After!.PowerW < r.Before!.PowerW);
        Assert.True(r.After.Score >= r.Before.Score * GpuAutoTuner.KeepSpeed);
        var fast = Run(new SimulatedGpu(), quiet: false);
        Assert.Equal(0, fast.PowerLimit);
        Assert.True(fast.After!.Score > r.After.Score);
    }

    [Fact]
    public void A_failure_in_the_long_check_raises_the_voltage()
    {
        var gpu = new SimulatedGpu { LongRunLimit = 1150 };
        var r = Run(gpu);
        Assert.Equal(TuneEnd.Done, r.End);
        Assert.Equal(1155, r.Voltage);
    }

    [Fact]
    public void Anything_but_success_ends_at_factory_settings()
    {
        var unstable = new SimulatedGpu { BurstLimit = 1300, Failure = TuneOutcome.Errors };
        Assert.Equal(TuneEnd.UnstableAtFactory, Run(unstable).End);
        Assert.True(unstable.AtFactory);

        var tight = new SimulatedGpu { BurstLimit = 1180 };
        Assert.Equal(TuneEnd.NoReserve, Run(tight).End);
        Assert.True(tight.AtFactory);

        var hot = new SimulatedGpu { Failure = TuneOutcome.TooHot };
        Assert.Equal(TuneEnd.TooHot, Run(hot).End);
        Assert.True(hot.AtFactory);
    }

    [Theory]
    [InlineData(TunePhase.Baseline)]
    [InlineData(TunePhase.Search)]
    [InlineData(TunePhase.Power)]
    [InlineData(TunePhase.Verify)]
    [InlineData(TunePhase.Result)]
    public void Cancelling_in_any_phase_restores_the_card(TunePhase phase)
    {
        var gpu = new SimulatedGpu();
        using var source = new CancellationTokenSource();
        var r = Run(gpu, token: source.Token, report: p => { if (p.Phase == phase) source.Cancel(); });
        Assert.Equal(TuneEnd.Cancelled, r.End);
        Assert.True(gpu.AtFactory);
    }

    [Fact]
    public void Never_leaves_the_range_of_the_card_or_the_depth_limit()
    {
        var shallow = new SimulatedGpu { BurstLimit = 0, SteadyLimit = 0, VoltageRange = new(1150, 1200, 1) };
        Run(shallow);
        Assert.True(shallow.LowestSeen >= 1150);
        var robust = new SimulatedGpu { BurstLimit = 0, SteadyLimit = 0 };
        var r = Run(robust);
        Assert.Equal(1020, robust.LowestSeen);
        Assert.Equal((false, 1050), (r.ReachedLimit, r.Voltage));
    }

    [Fact]
    public void Progress_never_goes_back()
    {
        var seen = new List<double>();
        Run(new SimulatedGpu(), report: p => seen.Add(p.Percent));
        Assert.Equal(seen.Order(), seen);
        Assert.All(seen, p => Assert.InRange(p, 0, 99));
    }

    [Fact]
    public void The_guard_recognises_an_interrupted_run()
    {
        using var temp = new TempDir();
        string marker = Path.Combine(temp.Path, "gpu-tuning.running");
        Assert.False(GpuTuneGuard.Interrupted(marker));
        File.WriteAllText(marker, Environment.ProcessId.ToString());
        Assert.False(GpuTuneGuard.Interrupted(marker)); // still running
        File.WriteAllText(marker, "4"); // the System process: the id was reused by something else
        Assert.True(GpuTuneGuard.Interrupted(marker));
        File.WriteAllText(marker, "");
        Assert.True(GpuTuneGuard.Interrupted(marker)); // damaged by a power loss
    }
}
