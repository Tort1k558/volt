using Volt.Core.Analysis;
using Volt.Windows.Frames;

namespace Volt.Tests;

public class FrameTests
{
    [Fact]
    public void Average_and_lows_follow_the_published_formulas()
    {
        // 990 frames of 10 ms and 10 frames of 50 ms.
        var times = Enumerable.Repeat(10.0, 990).Concat(Enumerable.Repeat(50.0, 10)).ToList();
        var s = FrameStats.Compute(times);
        Assert.Equal(1000, s.Frames);
        Assert.Equal(1000 * 1000 / (990 * 10.0 + 10 * 50.0), s.AverageFps, 6);
        Assert.Equal(100, s.Low1Fps, 6);   // 99th percentile (rank 990) is still 10 ms
        Assert.Equal(20, s.Low01Fps, 6);   // 99.9th percentile (rank 999) is 50 ms
        Assert.Equal(10, s.MedianMs);
        Assert.Equal(10, s.Stutters);      // 50 ms ≥ max(2.5 × 10, 40)
    }

    [Fact]
    public void Smooth_frames_have_no_stutters_and_empty_input_has_no_numbers()
    {
        Assert.Equal(0, FrameStats.Compute(Enumerable.Repeat(16.7, 500).ToList()).Stutters);
        Assert.False(FrameStats.Compute([]).HasData);
    }

    [Fact]
    public void Stutters_close_together_become_one_event()
    {
        var times = Enumerable.Repeat(8.0, 600).ToList();
        times[100] = 60; times[101] = 70;   // two spikes ~8 ms apart → one event
        times[400] = 90;                    // far away → second event
        var offsets = Enumerable.Range(0, times.Count).Select(i => i * 8.0).ToList();
        var events = FrameStats.StutterEvents(offsets, times);
        Assert.Equal(2, events.Count);
        Assert.Equal("2", events[0].Facts["frames"]);
        Assert.Equal("70", events[0].Facts["worstMs"]);
        Assert.Equal("90", events[1].Facts["worstMs"]);
    }

    [Fact]
    public void PresentMon_lines_are_parsed_and_bad_lines_rejected()
    {
        var f = PresentMonCapture.Parse("game.exe,4242,0x1,DXGI,0,0,0,Hardware: Independent Flip,1000.5,6.9,6.9,0,0.1,5.0,4.5,0.5,12.0,6.9,NA,1.0,NA",
            1, 8, 9, 14, 16, 17);
        Assert.NotNull(f);
        Assert.Equal(4242, f!.Value.ProcessId);
        Assert.Equal(6.9, f.Value.FrameTimeMs, 6);
        Assert.Equal(4.5, f.Value.GpuBusyMs, 6);
        Assert.True(f.Value.Displayed);
        Assert.Null(PresentMonCapture.Parse("x,notanumber,a", 1, 8, 9, 14, 16, 17));
        Assert.Null(PresentMonCapture.Parse("g,1,0,D,0,0,0,M,10,0,0,0,0,0,0,0,0,0", 1, 8, 9, 14, 16, 17)); // zero frame time
    }

    [Fact]
    public void Swap_chain_is_read_from_the_row()
    {
        Assert.Equal(0x28F919B0UL, PresentMonCapture.Address("game.exe,4242,0x28F919B0,DXGI", 2));
        Assert.Equal(0UL, PresentMonCapture.Address("game.exe,4242", 2));
        Assert.Equal(0UL, PresentMonCapture.Address("game.exe,4242,x", -1));
    }
}
