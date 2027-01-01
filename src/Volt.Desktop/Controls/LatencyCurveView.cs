using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Volt.Bench;

namespace Volt.Desktop.Controls;

/// <summary>Latency against block size on a logarithmic X axis, with cache sizes marked as dashed lines.</summary>
public sealed class LatencyCurveView : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points), typeof(IReadOnlyList<LatencyPoint>), typeof(LatencyCurveView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MarkersProperty = DependencyProperty.Register(nameof(Markers), typeof(IReadOnlyList<(long Bytes, string Label)>), typeof(LatencyCurveView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Left = 64, Right = 16, Top = 16, Bottom = 30;
    private Point? _mouse;

    public LatencyCurveView()
    {
        ChartExport.Attach(this);
        MinHeight = 240;
        Focusable = true;
        Loaded += (_, _) => Services.ThemeService.Changed += InvalidateVisual;
        Unloaded += (_, _) => Services.ThemeService.Changed -= InvalidateVisual;
    }

    public IReadOnlyList<LatencyPoint>? Points { get => (IReadOnlyList<LatencyPoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public IReadOnlyList<(long Bytes, string Label)>? Markers { get => (IReadOnlyList<(long, string)>?)GetValue(MarkersProperty); set => SetValue(MarkersProperty, value); }

    public static string SizeText(long bytes) => Volt.Core.Localization.ValueFormatter.Bytes(bytes, Volt.Desktop.Infrastructure.Loc.Instance.Localizer.Culture);

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new PicturePeer(this, () => Infrastructure.Loc.T("latency.tab.curve"));

    protected override void OnRender(DrawingContext dc)
    {
        var culture = Infrastructure.Loc.Instance.Localizer.Culture;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
        var fg = Res("TextBrush", Brushes.Black);
        var muted = Res("MutedTextBrush", Brushes.Gray);
        var grid = new Pen(Res("GridBrush", Brushes.LightGray), 1);
        var line = new Pen(Res("Line0Brush", Brushes.SteelBlue), 2) { LineJoin = PenLineJoin.Round };
        var marker = new Pen(Res("BandBrush", Brushes.Orange), 1) { DashStyle = DashStyles.Dash };
        var face = new Typeface("Segoe UI");
        FormattedText T(string s, Brush b, double size = 11) => new(s, culture, FlowDirection.LeftToRight, face, size, b, dpi);

        dc.DrawRectangle(Res("ChartBackgroundBrush", Brushes.Transparent), null, new Rect(0, 0, ActualWidth, ActualHeight));
        var pts = Points;
        double w = Math.Max(1, ActualWidth - Left - Right), h = Math.Max(1, ActualHeight - Top - Bottom);
        if (pts is null || pts.Count < 2)
        {
            var empty = T(Infrastructure.Loc.T("latency.empty"), muted, 13);
            dc.DrawText(empty, new Point(Left + (w - empty.Width) / 2, Top + (h - empty.Height) / 2));
            return;
        }

        double xMin = Math.Log2(pts[0].Bytes), xMax = Math.Log2(pts[^1].Bytes);
        double yMax = pts.Max(p => p.Nanoseconds) * 1.1;
        double X(long bytes) => Left + (Math.Log2(bytes) - xMin) / Math.Max(1e-9, xMax - xMin) * w;
        double Y(double ns) => Top + (1 - ns / yMax) * h;

        for (int i = 0; i <= 5; i++)
        {
            double v = yMax * i / 5;
            double y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(grid, new Point(Left, y), new Point(Left + w, y));
            var label = T(v.ToString(v < 10 ? "0.0" : "0", culture) + Volt.Desktop.Infrastructure.Loc.Unit(" ns"), muted);
            dc.DrawText(label, new Point(Left - 6 - label.Width, y - label.Height / 2));
        }
        for (long s = 1L << (int)Math.Ceiling(xMin); s <= pts[^1].Bytes; s *= 4)
        {
            double x = X(s);
            dc.DrawLine(grid, new Point(x, Top), new Point(x, Top + h));
            var label = T(SizeText(s), muted);
            dc.DrawText(label, new Point(x - label.Width / 2, Top + h + 4));
        }
        if (Markers is { } markers)
        {
            foreach (var (bytes, text) in markers)
            {
                if (bytes <= 0 || Math.Log2(bytes) < xMin || Math.Log2(bytes) > xMax) continue;
                double x = X(bytes);
                dc.DrawLine(marker, new Point(x, Top), new Point(x, Top + h));
                dc.DrawText(T(text, marker.Brush, 10), new Point(x + 3, Top + 2));
            }
        }

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(X(pts[0].Bytes), Y(pts[0].Nanoseconds)), false, false);
            foreach (var p in pts.Skip(1)) ctx.LineTo(new Point(X(p.Bytes), Y(p.Nanoseconds)), true, true);
        }
        dc.DrawGeometry(null, line, geometry);
        foreach (var p in pts) dc.DrawEllipse(line.Brush, null, new Point(X(p.Bytes), Y(p.Nanoseconds)), 2.5, 2.5);

        if (_mouse is { } m)
        {
            var nearest = pts.MinBy(p => Math.Abs(X(p.Bytes) - m.X));
            double x = X(nearest.Bytes), y = Y(nearest.Nanoseconds);
            dc.DrawEllipse(null, new Pen(fg, 1.5), new Point(x, y), 5, 5);
            var label = T(Volt.Desktop.Infrastructure.Loc.Said($"{SizeText(nearest.Bytes)}: {nearest.Nanoseconds.ToString("0.00", culture)} ns"), fg, 12);
            double lx = x + 8 + label.Width > Left + w ? x - 8 - label.Width : x + 8;
            dc.DrawRectangle(Res("SurfaceBrush", Brushes.White), grid, new Rect(lx - 4, y - label.Height - 8, label.Width + 8, label.Height + 4));
            dc.DrawText(label, new Point(lx, y - label.Height - 6));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); _mouse = e.GetPosition(this); InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _mouse = null; InvalidateVisual(); }
}

/// <summary>Core-to-core latency matrix: every cell shows its number, colour only adds emphasis.</summary>
public sealed class LatencyMatrixView : FrameworkElement
{
    public static readonly DependencyProperty MatrixProperty = DependencyProperty.Register(nameof(Matrix), typeof(double[,]), typeof(LatencyMatrixView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public LatencyMatrixView()
    {
        Loaded += (_, _) => Services.ThemeService.Changed += InvalidateVisual;
        Unloaded += (_, _) => Services.ThemeService.Changed -= InvalidateVisual;
    }

    public double[,]? Matrix { get => (double[,]?)GetValue(MatrixProperty); set => SetValue(MatrixProperty, value); }

    private const double Cell = 36, Header = 28;

    protected override Size MeasureOverride(Size availableSize)
    {
        int n = Matrix?.GetLength(0) ?? 0;
        return n == 0 ? new Size(0, 0) : new Size(Header + n * Cell + 4, Header + n * Cell + 4);
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new PicturePeer(this, () => Infrastructure.Loc.T("latency.tab.matrix"));

    protected override void OnRender(DrawingContext dc)
    {
        var m = Matrix;
        if (m is null) return;
        int n = m.GetLength(0);
        var culture = Infrastructure.Loc.Instance.Localizer.Culture;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
        var fg = Res("TextBrush", Brushes.Black);
        var muted = Res("MutedTextBrush", Brushes.Gray);
        var face = new Typeface("Segoe UI");
        bool dark = Services.ThemeService.IsDark;

        double min = double.MaxValue, max = 0;
        foreach (double v in m) if (!double.IsNaN(v)) { min = Math.Min(min, v); max = Math.Max(max, v); }
        for (int i = 0; i < n; i++)
        {
            var label = new FormattedText(i.ToString(culture), culture, FlowDirection.LeftToRight, face, 11, muted, dpi);
            dc.DrawText(label, new Point(Header + i * Cell + (Cell - label.Width) / 2, 6));
            dc.DrawText(label, new Point(Header - label.Width - 6, Header + i * Cell + (Cell - label.Height) / 2));
            for (int j = 0; j < n; j++)
            {
                var rect = new Rect(Header + j * Cell, Header + i * Cell, Cell - 2, Cell - 2);
                double v = m[i, j];
                if (double.IsNaN(v)) { dc.DrawRectangle(Res("SurfaceAltBrush", Brushes.WhiteSmoke), null, rect); continue; }
                double t = max > min ? (v - min) / (max - min) : 0;
                // Green (fast) → amber → red (slow); text keeps the exact value readable.
                byte r = (byte)(t < 0.5 ? 60 + 380 * t : 250), g = (byte)(t < 0.5 ? 180 : 180 - 220 * (t - 0.5));
                var fill = new SolidColorBrush(Color.FromArgb(dark ? (byte)150 : (byte)110, r, g, 70));
                dc.DrawRoundedRectangle(fill, null, rect, 3, 3);
                var text = new FormattedText(v.ToString("0", culture), culture, FlowDirection.LeftToRight, face, 11, fg, dpi);
                dc.DrawText(text, new Point(rect.X + (rect.Width - text.Width) / 2, rect.Y + (rect.Height - text.Height) / 2));
            }
        }
    }
}
