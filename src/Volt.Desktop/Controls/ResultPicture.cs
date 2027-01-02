using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.Controls;

/// <summary>One recording: its name (empty when there is only one) and the numbers below the headings.</summary>
public sealed record PictureRow(string Name, IReadOnlyList<string> Values, IReadOnlyList<double> FrameMs);

/// <param name="Verdict">Empty for a single recording.</param>
/// <param name="Pc">Lines about the PC.</param>
public sealed record PictureContent(string Title, string Subtitle, string Verdict, IReadOnlyList<string> Headings, IReadOnlyList<PictureRow> Rows, IReadOnlyList<string> Pc);

/// <summary>
/// A result as one picture for a chat or a forum: people there see a file with a report rarely, a picture always. It is drawn
/// from the numbers and not cut out of the window, so it looks the same in every window size and theme.
/// </summary>
public static class ResultPicture
{
    public const int Width = 1200, Height = 675;
    private const double Edge = 48;
    private static readonly Brush Back = Frozen(17, 22, 34), Panel = Frozen(26, 33, 49), Text = Frozen(240, 243, 250), Dim = Frozen(158, 168, 190);
    private static readonly Brush[] Lines = [Frozen(110, 168, 255), Frozen(255, 150, 110)];

    private static SolidColorBrush Frozen(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

    /// <summary>Processor, graphics card, memory and screen. What is not known is left out.</summary>
    public static string PcLine(ConfigSnapshot? s)
    {
        if (s is null) return "";
        var parts = new List<string> { s.Cpu.Name.Trim() };
        parts.AddRange(s.Gpus.Where(g => !g.BasicDriver && g.Name.Length > 0).Select(g => g.Name + (g.DriverVersion.Length > 0 ? $" ({g.DriverVersion})" : "")));
        if (s.RamTotalBytes > 0)
        {
            int speed = s.RamModules.Count > 0 ? s.RamModules.Min(m => m.ConfiguredSpeed) : 0;
            parts.Add($"{Math.Round(s.RamTotalBytes / (double)(1L << 30))} {Volt.Core.Localization.ValueFormatter.Unit("GB", Volt.Desktop.Infrastructure.Loc.Instance.Localizer.Culture)}" + (speed > 0 ? Volt.Desktop.Infrastructure.Loc.Said($" {speed} MT/s") : ""));
        }
        if (s.Conditions is { DisplayWidth: > 0, DisplayHeight: > 0 } d) parts.Add($"{d.DisplayWidth}×{d.DisplayHeight}" + (d.DisplayRefreshHz > 0 ? Volt.Desktop.Infrastructure.Loc.Said($" {d.DisplayRefreshHz} Hz") : ""));
        return string.Join("  ·  ", parts.Where(p => p.Length > 0));
    }

    public static BitmapSource Render(PictureContent content)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) Draw(dc, content);
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    public static void Save(PictureContent content, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Render(content)));
        // PNG needs a stream it can go back in, and this way nothing is written before the picture is whole.
        using var picture = new MemoryStream();
        encoder.Save(picture);
        Volt.Core.Files.WholeFile.Write(path, to => picture.WriteTo(to));
    }

    /// <summary>False when another program holds the clipboard.</summary>
    public static bool Copy(PictureContent content)
    {
        try { Clipboard.SetImage(Render(content)); return true; }
        catch (System.Runtime.InteropServices.ExternalException) { return false; }
    }

    private static FormattedText Words(string text, double size, Brush brush, double width, bool bold = false) =>
        new(text, Loc.Instance.Localizer.Culture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, brush, 1)
        { MaxTextWidth = Math.Max(1, width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    private static void Draw(DrawingContext dc, PictureContent c)
    {
        const double inner = Width - 2 * Edge;
        dc.DrawRectangle(Back, null, new Rect(0, 0, Width, Height));
        var mark = Words("Volt", 22, Dim, 100, bold: true);
        dc.DrawText(mark, new Point(Width - Edge - mark.Width, 38));
        dc.DrawText(Words(c.Title, 34, Text, inner - 120, bold: true), new Point(Edge, 26));
        dc.DrawText(Words(c.Subtitle, 18, Dim, inner), new Point(Edge, 74));
        double y = 112;
        if (c.Verdict.Length > 0)
        {
            dc.DrawText(Words(c.Verdict, 25, Text, inner, bold: true), new Point(Edge, y));
            y += 46;
        }

        bool several = c.Rows.Count > 1;
        double left = several ? Edge + 310 : Edge, column = (Width - Edge - left) / Math.Max(1, c.Headings.Count);
        for (int i = 0; i < c.Headings.Count; i++) dc.DrawText(Words(c.Headings[i], 17, Dim, column - 12), new Point(left + i * column, y));
        y += 26;
        for (int r = 0; r < c.Rows.Count; r++)
        {
            double size = several ? 34 : 52, line = several ? 50 : 76;
            var brush = several ? Lines[r % Lines.Length] : Text;
            if (several) dc.DrawText(Words(c.Rows[r].Name, 18, brush, left - Edge - 16, bold: true), new Point(Edge, y + 12));
            for (int i = 0; i < c.Rows[r].Values.Count; i++)
                dc.DrawText(Words(c.Rows[r].Values[i], size, i == 0 && !several ? Lines[0] : Text, column - 12, bold: true), new Point(left + i * column, y));
            y += line;
        }

        double foot = Height - 28 - c.Pc.Count * 24;
        for (int i = 0; i < c.Pc.Count; i++) dc.DrawText(Words(c.Pc[i], 16, Dim, inner), new Point(Edge, foot + i * 24));
        Chart(dc, c.Rows, new Rect(Edge, y + 10, inner, Math.Max(80, foot - 18 - (y + 10))));
    }

    /// <summary>The longest frame in each of <paramref name="slots"/> equal parts of the time: an average would hide the stutters.</summary>
    internal static double[] Peaks(IReadOnlyList<double> frames, int slots)
    {
        var peaks = new double[slots];
        double total = 0, at = 0;
        foreach (double ms in frames) if (ms > 0 && double.IsFinite(ms)) total += ms;
        if (total <= 0) return peaks;
        foreach (double ms in frames)
        {
            if (!(ms > 0) || !double.IsFinite(ms)) continue;
            int from = Math.Min(slots - 1, (int)(at / total * slots)), to = Math.Min(slots - 1, (int)((at + ms) / total * slots));
            for (int i = from; i <= to; i++) peaks[i] = Math.Max(peaks[i], ms);
            at += ms;
        }
        return peaks;
    }

    private static void Chart(DrawingContext dc, IReadOnlyList<PictureRow> rows, Rect area)
    {
        dc.DrawRoundedRectangle(Panel, null, area, 10, 10);
        dc.DrawText(Words(Loc.T("picture.chart"), 14, Dim, area.Width - 32), new Point(area.X + 16, area.Y + 8));
        var plot = new Rect(area.X + 74, area.Y + 36, area.Width - 90, area.Height - 50);
        int slots = (int)plot.Width / 2;
        var lines = rows.Select(r => Peaks(r.FrameMs, slots)).ToList();
        double usual = lines.Select(l => FrameStats.Percentile([.. l.Order()], 50)).DefaultIfEmpty(0).Max();
        if (!(usual > 0) || plot.Height < 20) return;
        // One loading pause of seconds would press everything else flat; it is cut off at the top.
        double top = Math.Min(lines.Max(l => l.Max()) * 1.05, Math.Max(usual * 5, 60));
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), 1);
        for (int i = 0; i <= 2; i++)
        {
            double gy = Math.Round(plot.Bottom - plot.Height * i / 2) + 0.5;
            dc.DrawLine(grid, new Point(plot.X, gy), new Point(plot.Right, gy));
            var label = Words((top * i / 2).ToString("0", CultureInfo.InvariantCulture) + Loc.T("overlay.unit.ms"), 13, Dim, 60);
            dc.DrawText(label, new Point(plot.X - 8 - label.Width, gy - label.Height / 2));
        }
        dc.PushClip(new RectangleGeometry(plot));
        for (int r = 0; r < lines.Count; r++)
        {
            var shape = new StreamGeometry();
            using (var g = shape.Open())
                for (int i = 0; i < slots; i++)
                {
                    var p = new Point(plot.X + i * plot.Width / Math.Max(1, slots - 1), plot.Bottom - Math.Min(lines[r][i], top) / top * plot.Height);
                    if (i == 0) g.BeginFigure(p, false, false); else g.LineTo(p, true, true);
                }
            dc.DrawGeometry(null, new Pen(Lines[r % Lines.Length], 1.6) { LineJoin = PenLineJoin.Round }, shape);
        }
        dc.Pop();
    }
}
