using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Volt.Core.Analysis;

namespace Volt.Desktop.Controls;

/// <summary>
/// Frame-time distribution of two runs: X = percentile of frames (0…99.9, the slow tail stretched), Y = frame time.
/// A lower line is smoother. Hovering shows both values at that percentile.
/// </summary>
public sealed class FrameCurveView : FrameworkElement
{
    public static readonly DependencyProperty CurveAProperty = DependencyProperty.Register(nameof(CurveA), typeof(double[]), typeof(FrameCurveView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CurveBProperty = DependencyProperty.Register(nameof(CurveB), typeof(double[]), typeof(FrameCurveView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Left = 56, Right = 14, Top = 14, Bottom = 28;
    private Point? _mouse;

    public FrameCurveView()
    {
        ChartExport.Attach(this);
        MinHeight = 220;
        Loaded += (_, _) => Services.ThemeService.Changed += InvalidateVisual;
        Unloaded += (_, _) => Services.ThemeService.Changed -= InvalidateVisual;
    }

    public double[]? CurveA { get => (double[]?)GetValue(CurveAProperty); set => SetValue(CurveAProperty, value); }
    public double[]? CurveB { get => (double[]?)GetValue(CurveBProperty); set => SetValue(CurveBProperty, value); }

    /// <summary>Maps a percentile to 0..1 so that 90–99.9 take half of the width.</summary>
    private static double Pos(double p) => p <= 90 ? p / 90 * 0.5 : 0.5 + (p - 90) / 9.9 * 0.5;

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new PicturePeer(this, () => Infrastructure.Loc.T("compare.frames.curve"));

    protected override void OnRender(DrawingContext dc)
    {
        var culture = Infrastructure.Loc.Instance.Localizer.Culture;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
        var muted = Res("MutedTextBrush", Brushes.Gray);
        var fg = Res("TextBrush", Brushes.Black);
        var grid = new Pen(Res("GridBrush", Brushes.LightGray), 1);
        var penA = new Pen(Res("Line0Brush", Brushes.SteelBlue), 2);
        var penB = new Pen(Res("Line1Brush", Brushes.OrangeRed), 2);
        var face = new Typeface("Segoe UI");
        FormattedText T(string s, Brush b, double size = 11) => new(s, culture, FlowDirection.LeftToRight, face, size, b, dpi);
        dc.DrawRectangle(Res("ChartBackgroundBrush", Brushes.Transparent), null, new Rect(0, 0, ActualWidth, ActualHeight));
        var a = CurveA; var b = CurveB;
        if ((a is null || a.Length == 0) && (b is null || b.Length == 0)) return;
        double w = Math.Max(1, ActualWidth - Left - Right), h = Math.Max(1, ActualHeight - Top - Bottom);
        double max = new[] { a, b }.Where(c => c is { Length: > 0 }).Max(c => c![^1]) * 1.1;
        double X(double p) => Left + Pos(p) * w;
        double Y(double v) => Top + (1 - v / max) * h;
        for (int i = 0; i <= 4; i++)
        {
            double v = max * i / 4, y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(grid, new Point(Left, y), new Point(Left + w, y));
            var l = T(v.ToString("0.#", culture) + Volt.Desktop.Infrastructure.Loc.Unit(" ms"), muted);
            dc.DrawText(l, new Point(Left - 6 - l.Width, y - l.Height / 2));
        }
        foreach (double p in new[] { 0.0, 50, 90, 95, 99 })
        {
            double x = X(p);
            dc.DrawLine(grid, new Point(x, Top), new Point(x, Top + h));
            var l = T(p.ToString("0.#", culture) + " %", muted);
            dc.DrawText(l, new Point(Math.Min(x - l.Width / 2, Left + w - l.Width), Top + h + 4));
        }
        void Line(double[]? c, Pen pen)
        {
            if (c is not { Length: > 1 }) return;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(X(FrameStats.CurvePercentiles[0]), Y(c[0])), false, false);
                for (int i = 1; i < c.Length; i++) ctx.LineTo(new Point(X(FrameStats.CurvePercentiles[i]), Y(c[i])), true, true);
            }
            dc.DrawGeometry(null, pen, g);
        }
        Line(a, penA);
        Line(b, penB);
        if (_mouse is { } m && m.X >= Left)
        {
            int index = 0;
            double best = double.MaxValue;
            for (int i = 0; i < FrameStats.CurvePercentiles.Length; i++)
            {
                double d = Math.Abs(X(FrameStats.CurvePercentiles[i]) - m.X);
                if (d < best) { best = d; index = i; }
            }
            double x = X(FrameStats.CurvePercentiles[index]);
            dc.DrawLine(new Pen(fg, 1) { DashStyle = DashStyles.Dot }, new Point(x, Top), new Point(x, Top + h));
            string text = Volt.Desktop.Infrastructure.Loc.Said($"{FrameStats.CurvePercentiles[index].ToString("0.#", culture)} %:  A {(a is { Length: > 0 } ? a[index].ToString("0.0", culture) : "—")} ms   B {(b is { Length: > 0 } ? b[index].ToString("0.0", culture) : "—")} ms").Replace(" ms ", Volt.Desktop.Infrastructure.Loc.Unit(" ms") + " ", StringComparison.Ordinal);
            var label = T(text, fg, 12);
            double lx = Math.Min(x + 8, Left + w - label.Width - 8);
            dc.DrawRectangle(Res("SurfaceBrush", Brushes.White), grid, new Rect(lx - 4, Top + 2, label.Width + 8, label.Height + 4));
            dc.DrawText(label, new Point(lx, Top + 4));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); _mouse = e.GetPosition(this); InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _mouse = null; InvalidateVisual(); }
}
