using Volt.Core.Analysis;
using Volt.Core.Testing;

namespace Volt.Tests;

public class FrameCurveTests
{
    [Fact]
    public void Percentile_curve_is_monotonic_and_matches_the_lows()
    {
        var (_, frames) = DemoFrames.Create(hot: true, durationSeconds: 120);
        var curve = FrameStats.PercentileCurve(frames);
        Assert.Equal(FrameStats.CurvePercentiles.Length, curve.Length);
        for (int i = 1; i < curve.Length; i++) Assert.True(curve[i] >= curve[i - 1]);
        var stats = FrameStats.Compute(frames);
        int p99 = Array.IndexOf(FrameStats.CurvePercentiles, 99.0);
        Assert.Equal(stats.P99Ms, curve[p99], 6);
        Assert.Empty(FrameStats.PercentileCurve([]));
    }

    [Fact]
    public void Demo_after_run_is_smoother_than_before()
    {
        var hot = FrameStats.Compute(DemoFrames.Create(hot: true).FrameMs);
        var cool = FrameStats.Compute(DemoFrames.Create(hot: false).FrameMs);
        Assert.True(cool.AverageFps > hot.AverageFps);
        Assert.True(cool.Low1Fps > hot.Low1Fps);
    }
}
