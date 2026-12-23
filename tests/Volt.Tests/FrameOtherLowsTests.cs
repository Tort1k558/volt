using Volt.Core.Analysis;

namespace Volt.Tests;

/// <summary>Expected values come from a separate Python version of the formulas in the source of CapFrameX.</summary>
public class FrameOtherLowsTests
{
    private static double[] Repeated => Enumerable.Range(0, 10).SelectMany(_ => Enumerable.Repeat(8.0, 197).Concat([30.0, 60, 120])).ToArray();

    [Fact]
    public void Lows_agree_with_an_independent_calculation()
    {
        var a = FrameStats.OtherLows([.. Enumerable.Repeat(10.0, 95), 20, 25, 30, 40, 50], 1);
        Assert.Equal((20.0, 20.0), (Math.Round(a.CapFrameXAverage, 4), Math.Round(a.Afterburner, 4)));
        var b = FrameStats.OtherLows(Repeated, 1);
        Assert.Equal((11.1111, 8.3333), (Math.Round(b.CapFrameXAverage, 4), Math.Round(b.Afterburner, 4)));
        Assert.Equal(33.3333, Math.Round(FrameStats.Compute(Repeated).Low1Fps, 4));
    }

    [Fact]
    public void One_loading_pause_shows_the_difference()
    {
        double[] frames = [.. Enumerable.Repeat(7.0, 60_000), 8000];
        Assert.Equal(143, FrameStats.Compute(frames).Low1Fps, 0);
        Assert.InRange(FrameStats.OtherLows(frames, 1).Afterburner, 0.12, 0.13);
        Assert.True(double.IsNaN(FrameStats.OtherLows([], 1).Afterburner));
    }

    [Fact]
    public void The_slowest_frame_of_a_thousand_is_not_the_999th()
    {
        double[] frames = [.. Enumerable.Repeat(10.0, 998), 20, 500];
        Assert.Equal(50, FrameStats.Compute(frames).Low01Fps, 6);
    }
}
