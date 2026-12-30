using System.Windows;
using System.Windows.Media;

namespace Volt.Desktop.Controls;

/// <summary>Two values per run (average FPS and 1 % low), oldest on the left, with points and value labels.</summary>
public sealed class TrendView : FrameworkElement
{
    public static readonly DependencyProperty AverageProperty = DependencyProperty.Register(nameof(Average), typeof(double[]), typeof(TrendView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LowProperty = DependencyProperty.Register(nameof(Low), typeof(double[]), typeof(TrendView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ZeroBasedProperty = DependencyProperty.Register(nameof(ZeroBased), typeof(bool), typeof(TrendView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>true: the scale starts at zero (FPS); false: it spans the values with a margin (scores, small changes).</summary>
    public bool ZeroBased { get => (bool)GetValue(ZeroBasedProperty); set => SetValue(ZeroBasedProperty, value); }

    public TrendView()
    {
        ChartExport.Attach(this);
        MinHeight = 160;
        Loaded += (_, _) => Services.ThemeService.Changed += InvalidateVisual;
        Unloaded += (_, _) => Services.ThemeService.Changed -= InvalidateVisual;
    }

    public double[]? Average { get => (double[]?)GetValue(AverageProperty); set => SetValue(AverageProperty, value); }
    public double[]? Low { get => (double[]?)GetValue(LowProperty); set => SetValue(LowProperty, value); }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new PicturePeer(this, () => string.Join(", ", (Average ?? []).Select(v => v.ToString("0", Infrastructure.Loc.Instance.Localizer.Culture))));

    protected override void OnRender(DrawingContext dc)
    {
        Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
        var culture = Infrastructure.Loc.Instance.Localizer.Culture;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface("Segoe UI");
        dc.DrawRectangle(Res("ChartBackgroundBrush", Brushes.Transparent), null, new Rect(0, 0, ActualWidth, ActualHeight));
        var a = Average; var l = Low;
        if (a is not { Length: > 0 }) return;
        const double left = 16, right = 16, top = 22, bottom = 16;
        double w = Math.Max(1, ActualWidth - left - right), h = Math.Max(1, ActualHeight - top - bottom);
        var all = a.Concat(l ?? []).Where(double.IsFinite).ToArray();
        double hi = all.Max(), lo = ZeroBased ? 0 : all.Min();
        double pad = ZeroBased ? hi * 0.15 : Math.Max((hi - lo) * 0.25, hi * 0.02);
        double min = ZeroBased ? 0 : lo - pad, max = hi + pad;
        double X(int i) => a.Length == 1 ? left + w / 2 : left + i * w / (a.Length - 1);
        double Y(double v) => top + (1 - (v - min) / Math.Max(1e-9, max - min)) * h;
        var grid = new Pen(Res("GridBrush", Brushes.LightGray), 1);
        dc.DrawLine(grid, new Point(left, top + h), new Point(left + w, top + h));
        void Series(double[]? values, double[]? other, Brush brush, bool aboveWhenEqual)
        {
            if (values is not { Length: > 0 }) return;
            var pen = new Pen(brush, 2);
            for (int i = 1; i < values.Length; i++) dc.DrawLine(pen, new Point(X(i - 1), Y(values[i - 1])), new Point(X(i), Y(values[i])));
            for (int i = 0; i < values.Length; i++)
            {
                var p = new Point(X(i), Y(values[i]));
                dc.DrawEllipse(brush, null, p, 3.5, 3.5);
                var t = new FormattedText(values[i].ToString("0", culture), culture, FlowDirection.LeftToRight, face, 11, brush, dpi);
                // The higher point of the two series gets its label above, the lower one below, so they never overlap.
                double o = other is { } arr && i < arr.Length && double.IsFinite(arr[i]) ? arr[i] : double.NaN;
                bool above = double.IsNaN(o) || values[i] > o || (values[i] == o && aboveWhenEqual);
                dc.DrawText(t, new Point(Math.Clamp(p.X - t.Width / 2, 0, ActualWidth - t.Width), above ? p.Y - t.Height - 4 : p.Y + 4));
            }
        }
        Series(a, l, Res("Line0Brush", Brushes.SteelBlue), true);
        Series(l, a, Res("Line1Brush", Brushes.OrangeRed), false);
    }
}
