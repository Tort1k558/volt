using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Volt.Desktop.Controls;

/// <summary>
/// Circular gauge: a track ring, a rounded arc for the value (clockwise from the top) and a big value with a small
/// caption in the middle. Used for scores, loads and temperatures.
/// </summary>
public sealed class RingGauge : FrameworkElement
{
    private static FrameworkPropertyMetadata Render(object def) => new(def, FrameworkPropertyMetadataOptions.AffectsRender);

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(RingGauge), Render(0.0));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(RingGauge), Render(100.0));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(RingGauge), Render(10.0));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(RingGauge), Render(Brushes.SteelBlue));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(RingGauge), Render(Brushes.DimGray));
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(RingGauge), Render(""));
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(nameof(Caption), typeof(string), typeof(RingGauge), Render(""));
    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(RingGauge), Render(Brushes.White));
    public static readonly DependencyProperty CaptionBrushProperty = DependencyProperty.Register(nameof(CaptionBrush), typeof(Brush), typeof(RingGauge), Render(Brushes.Gray));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public Brush CaptionBrush { get => (Brush)GetValue(CaptionBrushProperty); set => SetValue(CaptionBrushProperty, value); }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new PicturePeer(this, () => $"{Text} {Caption}".Trim());

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size < 8) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = (size - Thickness) / 2;
        dc.DrawEllipse(null, new Pen(Track, Thickness), center, r, r);

        double share = Maximum > 0 && double.IsFinite(Value) ? Math.Clamp(Value / Maximum, 0, 1) : 0;
        if (share > 0.001)
        {
            var pen = new Pen(Stroke, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (share >= 0.999) dc.DrawEllipse(null, pen, center, r, r);
            else
            {
                double a = share * 2 * Math.PI;
                var start = new Point(center.X, center.Y - r);
                var end = new Point(center.X + r * Math.Sin(a), center.Y - r * Math.Cos(a));
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(start, false, false);
                    ctx.ArcTo(end, new Size(r, r), 0, share > 0.5, SweepDirection.Clockwise, true, false);
                }
                g.Freeze();
                dc.DrawGeometry(null, pen, g);
            }
        }

        var (main, cap, _) = Words(size);
        double total = main.Height + (cap.Text.Length > 0 ? cap.Height : 0);
        dc.DrawText(main, new Point(center.X - main.Width / 2, center.Y - total / 2));
        if (cap.Text.Length > 0) dc.DrawText(cap, new Point(center.X - cap.MaxTextWidth / 2, center.Y - total / 2 + main.Height));
    }

    /// <summary>What does not fit into the ring in spite of everything, for the check of cut text: these words are drawn and stand in no TextBlock.</summary>
    internal IReadOnlyList<(string Text, double Needed, double Room)> Unfit()
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        return size < 8 ? [] : Words(size).Unfit;
    }

    private const double LeastCaption = 9;

    /// <summary>
    /// A circle is narrower above and below its middle than across it, and a long word of the caption ran into the ring and was cut. The
    /// letters get a little smaller where that helps.
    /// </summary>
    private (FormattedText Main, FormattedText Caption, List<(string, double, double)> Unfit) Words(double size)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, inner = size / 2 - Thickness;
        double Across(double fromMiddle) => Math.Max(1, 2 * Math.Sqrt(Math.Max(0, inner * inner - fromMiddle * fromMiddle)) - 2);
        var face = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        FormattedText Main(double letters) => new(Text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, letters, Foreground, dpi);
        var main = Main(size * 0.24);

        FormattedText cap;
        double room;
        for (double letters = Math.Max(10, size * 0.09); ; letters -= 0.5)
        {
            cap = new FormattedText(Caption ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable Text, Segoe UI"), letters, CaptionBrush, dpi) { TextAlignment = TextAlignment.Center };
            room = Across(main.Height / 2);
            // A second line makes it higher, and there the circle is narrower.
            for (int again = 0; again < 3; again++) { cap.MaxTextWidth = room; room = Across((main.Height + cap.Height) / 2); }
            cap.MaxTextWidth = room;
            if (cap.Text.Length == 0 || cap.MinWidth <= room || letters - 0.5 < LeastCaption) break;
        }

        double above = (main.Height + (cap.Text.Length > 0 ? cap.Height : 0)) / 2 - main.Height * 0.2; // there is nothing in the upper part of a line
        for (double letters = size * 0.24 - 1; main.Width > Across(above) && letters >= 10; letters--) main = Main(letters);

        List<(string, double, double)> unfit = [];
        if (main.Width > Across(above)) unfit.Add((main.Text, main.Width, Across(above)));
        if (cap.Text.Length > 0 && cap.MinWidth > room) unfit.Add((cap.Text, cap.MinWidth, room));
        return (main, cap, unfit);
    }
}
