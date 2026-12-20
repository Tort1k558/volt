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

    public TrendView()
    {
        ChartExport.Attach(this);
        MinHeight = 160;
        Loaded += (_, _) => Services.ThemeService.Changed += InvalidateVisual;
        Unloaded += (_, _) => Services.ThemeService.Changed -= InvalidateVisual;
    }

    public double[]? Average { get => (double[]?)GetValue(AverageProperty); set => SetValue(AverageProperty, value); }
    public double[]? Low { get => (double[]?)GetValue(LowProperty); set => SetValue(LowProperty, value); }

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
        double max = Math.Max(a.Max(), l?.DefaultIfEmpty(0).Max() ?? 0) * 1.15;
        double X(int i) => a.Length == 1 ? left + w / 2 : left + i * w / (a.Length - 1);
        double Y(double v) => top + (1 - v / Math.Max(1, max)) * h;
        var grid = new Pen(Res("GridBrush", Brushes.LightGray), 1);
        dc.DrawLine(grid, new Point(left, top + h), new Point(left + w, top + h));
        void Series(double[]? values, Brush brush, bool labelsAbove)
        {
            if (values is not { Length: > 0 }) return;
            var pen = new Pen(brush, 2);
            for (int i = 1; i < values.Length; i++) dc.DrawLine(pen, new Point(X(i - 1), Y(values[i - 1])), new Point(X(i), Y(values[i])));
            for (int i = 0; i < values.Length; i++)
            {
                var p = new Point(X(i), Y(values[i]));
                dc.DrawEllipse(brush, null, p, 3.5, 3.5);
                var t = new FormattedText(values[i].ToString("0", culture), culture, FlowDirection.LeftToRight, face, 11, brush, dpi);
                dc.DrawText(t, new Point(Math.Clamp(p.X - t.Width / 2, 0, ActualWidth - t.Width), labelsAbove ? p.Y - t.Height - 4 : p.Y + 4));
            }
        }
        Series(a, Res("Line0Brush", Brushes.SteelBlue), true);
        Series(l, Res("Line1Brush", Brushes.OrangeRed), false);
    }
}
