using System.Windows;
using System.Windows.Media;

namespace Volt.Desktop.Controls;

/// <summary>
/// Small area chart without axes for dashboard tiles: the line of the last minutes over a soft gradient fill.
/// Scale 0..Maximum (100 for loads); gaps in the data break the line.
/// </summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(nameof(Series), typeof(ChartSeries), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FromProperty = DependencyProperty.Register(nameof(From), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ToProperty = DependencyProperty.Register(nameof(To), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(Brushes.SteelBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public ChartSeries? Series { get => (ChartSeries?)GetValue(SeriesProperty); set => SetValue(SeriesProperty, value); }
    public double From { get => (double)GetValue(FromProperty); set => SetValue(FromProperty, value); }
    public double To { get => (double)GetValue(ToProperty); set => SetValue(ToProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (Series is not { } s || s.X.Length < 2 || w < 4 || h < 4) return;
        double span = Math.Max(1, To - From), max = Math.Max(1e-9, Maximum);
        double X(double x) => (x - From) / span * w;
        double Y(double y) => h - Math.Clamp(y / max, 0, 1) * (h - 2) - 1;

        var color = (Stroke as SolidColorBrush)?.Color ?? Colors.SteelBlue;
        var fill = new LinearGradientBrush(Color.FromArgb(90, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
        var pen = new Pen(Stroke, 1.6) { LineJoin = PenLineJoin.Round };
        fill.Freeze();
        pen.Freeze();

        // One figure per unbroken run of values.
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var l = line.Open())
        using (var a = area.Open())
        {
            int start = -1;
            for (int i = 0; i <= s.X.Length; i++)
            {
                bool ok = i < s.X.Length && double.IsFinite(s.Y[i]) && s.X[i] >= From;
                if (ok && start < 0)
                {
                    start = i;
                    l.BeginFigure(new Point(X(s.X[i]), Y(s.Y[i])), false, false);
                    a.BeginFigure(new Point(X(s.X[i]), h), true, true);
                    a.LineTo(new Point(X(s.X[i]), Y(s.Y[i])), false, false);
                }
                else if (ok)
                {
                    var p = new Point(X(s.X[i]), Y(s.Y[i]));
                    l.LineTo(p, true, true);
                    a.LineTo(p, false, false);
                }
                else if (start >= 0)
                {
                    a.LineTo(new Point(X(s.X[i - 1]), h), false, false);
                    start = -1;
                }
            }
        }
        line.Freeze();
        area.Freeze();
        dc.DrawGeometry(fill, null, area);
        dc.DrawGeometry(null, pen, line);
    }
}
