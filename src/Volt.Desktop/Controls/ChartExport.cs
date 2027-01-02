using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.Controls;

/// <summary>Right-click menu for charts: copy the chart as an image or save it as PNG.</summary>
public static class ChartExport
{
    public static void Attach(FrameworkElement chart)
    {
        var copy = new MenuItem();
        var save = new MenuItem();
        copy.Click += (_, _) => { try { Clipboard.SetImage(Render(chart)); } catch (Exception) { /* clipboard busy */ } };
        save.Click += (_, _) =>
        {
            if (SaveDialog.Ask("PNG|*.png", $"volt-chart-{DateTime.Now:yyyy-MM-dd-HHmmss}.png") is not { } path) return;
            try { Save(chart, path); } catch (Exception) { /* reported by the absence of the file */ }
        };
        var menu = new ContextMenu { Items = { copy, save } };
        // Texts are set on opening so they follow the current language.
        menu.Opened += (_, _) => { copy.Header = Loc.T("chart.copyImage"); save.Header = Loc.T("chart.savePng"); };
        chart.ContextMenu = menu;
    }

    /// <summary>The chart on the window background at the screen's DPI (2× minimum for sharp forum images).</summary>
    public static BitmapSource Render(FrameworkElement chart)
    {
        double scale = Math.Max(2, VisualTreeHelper.GetDpi(chart).DpiScaleX);
        int w = Math.Max(1, (int)Math.Ceiling(chart.ActualWidth * scale)), h = Math.Max(1, (int)Math.Ceiling(chart.ActualHeight * scale));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var rect = new Rect(0, 0, chart.ActualWidth, chart.ActualHeight);
            dc.DrawRectangle(chart.TryFindResource("ChartBackgroundBrush") as Brush ?? Brushes.White, null, rect);
            dc.DrawRectangle(new VisualBrush(chart) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, rect);
        }
        var bitmap = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    public static void Save(FrameworkElement chart, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Render(chart)));
        // PNG needs a stream it can go back in, and this way nothing is written before the picture is whole.
        using var picture = new MemoryStream();
        encoder.Save(picture);
        Volt.Core.Files.WholeFile.Write(path, to => picture.WriteTo(to));
    }
}
