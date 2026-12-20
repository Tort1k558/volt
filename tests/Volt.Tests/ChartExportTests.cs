using System.Windows;
using Volt.Desktop.Controls;

namespace Volt.Tests;

public class ChartExportTests
{
    [Fact]
    public void Chart_renders_to_a_png_with_content()
    {
        Exception? error = null;
        string path = Path.Combine(Path.GetTempPath(), $"volt-chart-test-{Guid.NewGuid():N}.png");
        var thread = new Thread(() =>
        {
            try
            {
                var chart = new TrendView { Average = [100, 120, 141], Low = [80, 95, 133], Width = 400, Height = 200 };
                chart.Measure(new Size(400, 200));
                chart.Arrange(new Rect(0, 0, 400, 200));
                var bmp = ChartExport.Render(chart);
                Assert.True(bmp.PixelWidth >= 800 && bmp.PixelHeight >= 400);
                ChartExport.Save(chart, path);
                var pixels = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
                bmp.CopyPixels(pixels, bmp.PixelWidth * 4, 0);
                // Lines and labels make many distinct colours; an empty render would have one or two.
                Assert.True(pixels.Chunk(4).Select(p => BitConverter.ToInt32(p)).Distinct().Count() > 10);
                Assert.NotNull(chart.ContextMenu);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
        Assert.True(new FileInfo(path).Length > 1000);
        File.Delete(path);
    }
}
