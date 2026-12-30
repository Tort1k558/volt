using System.Windows;
using System.Windows.Media;
using Volt.Bench;

namespace Volt.Desktop.Controls;

/// <summary>Speed against the amount written. A dashed line stands where the drive got slower.</summary>
public sealed class WriteCurveView : FrameworkElement
{
    public static readonly DependencyProperty SamplesProperty = DependencyProperty.Register(nameof(Samples), typeof(IReadOnlyList<WriteSample>), typeof(WriteCurveView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DropAtProperty = DependencyProperty.Register(nameof(DropAt), typeof(long), typeof(WriteCurveView),
        new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsRender));

    public WriteCurveView()
    {
        ChartExport.Attach(this);
        Loaded += (_, _) => Services.ThemeService.Changed += InvalidateVisual;
        Unloaded += (_, _) => Services.ThemeService.Changed -= InvalidateVisual;
    }

    public IReadOnlyList<WriteSample>? Samples { get => (IReadOnlyList<WriteSample>?)GetValue(SamplesProperty); set => SetValue(SamplesProperty, value); }
    public long DropAt { get => (long)GetValue(DropAtProperty); set => SetValue(DropAtProperty, value); }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new PicturePeer(this, () => Infrastructure.Loc.T("ds.long.title"));

    protected override void OnRender(DrawingContext dc)
    {
        var culture = Infrastructure.Loc.Instance.Localizer.Culture;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
        var muted = Res("MutedTextBrush", Brushes.Gray);
        FormattedText T(string s) => new(s, culture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, muted, dpi);
        dc.DrawRectangle(Res("ChartBackgroundBrush", Brushes.Transparent), null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Samples is not { Count: > 2 } samples) return;
        var speeds = LongWrite.PerSecond(samples);
        if (speeds.Count < 2) return;

        double top = NiceTop(speeds.Max()), all = samples[^1].Bytes;
        var labels = new[] { 0, 0.5, 1 }.Select(p => (Part: p, Text: T((top * p).ToString("N0", culture)))).ToList();
        double left = labels.Max(l => l.Text.Width) + 12;
        const double right = 14, above = 10, below = 22;
        double w = Math.Max(1, ActualWidth - left - right), h = Math.Max(1, ActualHeight - above - below);
        var grid = new Pen(Res("GridBrush", Brushes.LightGray), 1);
        foreach (var (part, text) in labels)
        {
            double y = Math.Round(above + (1 - part) * h) + 0.5;
            dc.DrawLine(grid, new Point(left, y), new Point(left + w, y));
            dc.DrawText(text, new Point(left - 6 - text.Width, y - text.Height / 2));
        }
        double X(double bytes) => left + Math.Clamp(bytes / all, 0, 1) * w;
        double Y(double speed) => above + (1 - Math.Clamp(speed / top, 0, 1)) * h;
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            double bytes = 0;
            for (int i = 0; i < speeds.Count; i++)
            {
                // Every second stands in the middle of what was written in it.
                var p = new Point(i == 0 ? left : i == speeds.Count - 1 ? left + w : X(bytes + speeds[i] * 5e5), Y(speeds[i]));
                if (i == 0) g.BeginFigure(p, false, false); else g.LineTo(p, true, true);
                bytes += speeds[i] * 1e6;
            }
        }
        line.Freeze();
        dc.DrawGeometry(null, new Pen(Res("Line3Brush", Brushes.SteelBlue), 2) { LineJoin = PenLineJoin.Round }, line);
        if (DropAt > 0) dc.DrawLine(new Pen(Res("WarningBrush", Brushes.Orange), 1.5) { DashStyle = DashStyles.Dash }, new Point(X(DropAt), above), new Point(X(DropAt), above + h));
        var end = T(Volt.Core.Localization.ValueFormatter.Bytes((long)all, culture));
        dc.DrawText(T("0"), new Point(left, above + h + 4));
        dc.DrawText(end, new Point(left + w - end.Width, above + h + 4));
        var unit = T(Infrastructure.Loc.T("ds.unit.mb"));
        dc.DrawText(unit, new Point(left + (w - unit.Width) / 2, above + h + 4));
    }

    /// <summary>1, 2 or 5 with zeros, so that the scale has round numbers.</summary>
    internal static double NiceTop(double most)
    {
        double ten = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1, most))));
        return new[] { 1, 2, 5, 10 }.Select(f => f * ten).First(v => v >= most * 0.999);
    }
}
