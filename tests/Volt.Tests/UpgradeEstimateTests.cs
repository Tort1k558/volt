using Volt.Core.Analysis;

namespace Volt.Tests;

public class UpgradeEstimateTests
{
    private static List<FrameTiming> Frames(double frame, double cpu, double gpu, int count = 3000)
    {
        var random = new Random(3);
        double t = 0;
        return Enumerable.Range(0, count).Select(_ => { double k = 0.9 + random.NextDouble() * 0.2; var f = new FrameTiming(t, frame * k, cpu * k, gpu * k); t += f.FrameMs; return f; }).ToList();
    }

    [Fact]
    public void A_faster_card_helps_until_the_processor_becomes_the_limit()
    {
        var r = UpgradeEstimator.Estimate(Frames(16, 9, 16)); // 62 FPS, the processor could do 111
        Assert.Equal(UpgradeVerdict.Gpu, r.Verdict);
        Assert.Equal(62.5, r.Fps, 1.0);
        Assert.Equal(62.5 * 1.25, r.FasterGpu[0], 1.5);
        Assert.Equal(1000 / 9.0, r.FasterGpu[2], 2.0); // twice as fast is already limited by the processor
        Assert.Equal(r.GpuCeiling, r.FasterGpu[2], 1.0);
        Assert.All(r.FasterCpu, fps => Assert.Equal(r.Fps, fps, 0.5)); // a faster processor changes nothing
    }

    [Fact]
    public void A_processor_limit_is_recognised() => Assert.Equal(UpgradeVerdict.Cpu, UpgradeEstimator.Estimate(Frames(14, 14, 6)).Verdict);

    [Fact]
    public void Close_parts_are_called_balanced() => Assert.Equal(UpgradeVerdict.Balanced, UpgradeEstimator.Estimate(Frames(10, 9.7, 10)).Verdict);

    [Fact]
    public void A_frame_cap_gives_no_estimate()
    {
        var r = UpgradeEstimator.Estimate(Frames(16.7, 5, 6));
        Assert.Equal(UpgradeVerdict.Capped, r.Verdict);
        Assert.Empty(r.FasterGpu);
    }

    [Fact]
    public void Missing_times_or_short_recordings_give_no_estimate()
    {
        Assert.Equal(UpgradeVerdict.NoData, UpgradeEstimator.Estimate(Frames(16, 9, 16, 500)).Verdict);
        Assert.Equal(UpgradeVerdict.NoData, UpgradeEstimator.Estimate(Frames(16, double.NaN, 16)).Verdict);
    }
}
