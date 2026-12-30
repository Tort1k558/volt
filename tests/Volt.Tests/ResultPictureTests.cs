using Volt.Core.Model;
using Volt.Core.Testing;
using Volt.Desktop.Controls;

namespace Volt.Tests;

public class ResultPictureTests
{
    [Fact]
    public void The_picture_has_a_fixed_size_and_content()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var frames = DemoFrames.Create(hot: true, durationSeconds: 60).FrameMs;
                var bmp = ResultPicture.Render(new("demo-game", "1:00", "B is faster", ["Average FPS", "1 % low"], [new("A", ["100", "80"], frames), new("B", ["120", "95"], frames)], ["CPU"]));
                Assert.Equal((ResultPicture.Width, ResultPicture.Height), (bmp.PixelWidth, bmp.PixelHeight));
                var pixels = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
                bmp.CopyPixels(pixels, bmp.PixelWidth * 4, 0);
                Assert.True(pixels.Chunk(4).Select(p => BitConverter.ToInt32(p)).Distinct().Count() > 50);
                // A recording without frames and without a PC draws as well.
                ResultPicture.Render(new("", "", "", [], [new("", [], [])], []));
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
    }

    [Fact]
    public void One_long_frame_stays_visible_among_thousands()
    {
        double[] frames = [.. Enumerable.Repeat(7.0, 20_000), 120, .. Enumerable.Repeat(7.0, 20_000)];
        var peaks = ResultPicture.Peaks(frames, 500);
        Assert.Equal(120, peaks.Max());
        Assert.InRange(peaks.Count(p => p > 100), 1, 2);
        Assert.All(peaks, p => Assert.True(p >= 7)); // no holes in the line
    }

    [Fact]
    public void The_line_about_the_pc_leaves_out_what_is_unknown()
    {
        string line = ResultPicture.PcLine(DemoData.Snapshot(DateTime.UtcNow));
        Assert.Contains("Demo GPU 12 GB (1.2.3.4)", line);
        Assert.Contains("32 GB 6000 MT/s", line);
        Assert.Contains("2560×1440 144 Hz", line);
        Assert.Equal("", ResultPicture.PcLine(null));
        Assert.Equal("X", ResultPicture.PcLine(new ConfigSnapshot { Cpu = new() { Name = "X" } }));
    }
}
