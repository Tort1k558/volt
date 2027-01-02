using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Core.Model;

namespace Volt.Desktop.Controls;

/// <summary>Points of one chart line. X is milliseconds; a NaN Y breaks the line.</summary>
public sealed class ChartSeries
{
    public string Title { get; init; } = "";
    public string Unit { get; init; } = "";
    public MetricKind Kind { get; init; }
    public double[] X { get; init; } = [];
    public double[] Y { get; init; } = [];
    public double PreviewMaximum => Unit == Units.Percent ? 100 : Math.Max(1, Y.Where(double.IsFinite).DefaultIfEmpty().Max() * 1.1);
    /// <summary>Raw samples for the value under the cursor (not decimated).</summary>
    public long[] RawT { get; init; } = [];
    public double[] RawV { get; init; } = [];

    public static ChartSeries FromRaw(string title, string unit, MetricKind kind, long[] t, double[] v, long from, long to, long maxGapMs, int buckets = 600)
    {
        var (x, y) = Decimator.MinMax(t, v, from, to, buckets, maxGapMs);
        return new ChartSeries { Title = title, Unit = unit, Kind = kind, X = x, Y = y, RawT = t, RawV = v };
    }
}

/// <param name="Point">An instant (marker) rather than an interval.</param>
/// <param name="Note">Set by the user, a test run for example: nothing to be warned of.</param>
public sealed record ChartBand(double From, double To, string Label, bool Point, bool Critical = false, bool Note = false);

public enum AxisLabels { Elapsed, Relative }

/// <summary>
/// Lightweight time chart drawn directly with DrawingContext. Gaps stay visible, event bands are hatched and
/// labelled (not colour-only), several charts can share one cursor through <see cref="CursorX"/>.
/// Drag to select an interval; double-click or Escape resets; Left/Right move the cursor.
/// </summary>
public sealed class ChartView : FrameworkElement
{
    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(nameof(Series), typeof(ChartSeries), typeof(ChartView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSeriesChanged));
    public static readonly DependencyProperty FromProperty = DependencyProperty.Register(nameof(From), typeof(double), typeof(ChartView),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ToProperty = DependencyProperty.Register(nameof(To), typeof(double), typeof(ChartView),
        new FrameworkPropertyMetadata(60_000.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BandsProperty = DependencyProperty.Register(nameof(Bands), typeof(IReadOnlyList<ChartBand>), typeof(ChartView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CursorXProperty = DependencyProperty.Register(nameof(CursorX), typeof(double), typeof(ChartView),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty LabelsProperty = DependencyProperty.Register(nameof(Labels), typeof(AxisLabels), typeof(ChartView),
        new FrameworkPropertyMetadata(AxisLabels.Elapsed, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectionCommandProperty = DependencyProperty.Register(nameof(SelectionCommand), typeof(ICommand), typeof(ChartView));
    public static readonly DependencyProperty ResetCommandProperty = DependencyProperty.Register(nameof(ResetCommand), typeof(ICommand), typeof(ChartView));
    public static readonly DependencyProperty LineIndexProperty = DependencyProperty.Register(nameof(LineIndex), typeof(int), typeof(ChartView),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Left = 64, Right = 14, Top = 24, Bottom = 22;
    private double? _dragStart;
    private double _dragNow;

    public ChartView()
    {
        ChartExport.Attach(this);
        Focusable = true;
        FocusVisualStyle = null;
        MinHeight = 140;
        ClipToBounds = true;
        Cursor = Cursors.Cross;
        Unloaded += (_, _) => Services.ThemeService.Changed -= InvalidateVisual;
        Loaded += (_, _) => Services.ThemeService.Changed += InvalidateVisual;
    }

    public ChartSeries? Series { get => (ChartSeries?)GetValue(SeriesProperty); set => SetValue(SeriesProperty, value); }
    public double From { get => (double)GetValue(FromProperty); set => SetValue(FromProperty, value); }
    public double To { get => (double)GetValue(ToProperty); set => SetValue(ToProperty, value); }
    public IReadOnlyList<ChartBand>? Bands { get => (IReadOnlyList<ChartBand>?)GetValue(BandsProperty); set => SetValue(BandsProperty, value); }
    public double CursorX { get => (double)GetValue(CursorXProperty); set => SetValue(CursorXProperty, value); }
    public AxisLabels Labels { get => (AxisLabels)GetValue(LabelsProperty); set => SetValue(LabelsProperty, value); }
    /// <summary>Executed with a <c>(double From, double To)</c> tuple after the user drags over an interval.</summary>
    public ICommand? SelectionCommand { get => (ICommand?)GetValue(SelectionCommandProperty); set => SetValue(SelectionCommandProperty, value); }
    public ICommand? ResetCommand { get => (ICommand?)GetValue(ResetCommandProperty); set => SetValue(ResetCommandProperty, value); }
    /// <summary>Picks one of the four line colours, so charts on one screen are distinguishable.</summary>
    public int LineIndex { get => (int)GetValue(LineIndexProperty); set => SetValue(LineIndexProperty, value); }

    private static void OnSeriesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ChartView chart && e.NewValue is ChartSeries s)
            AutomationProperties.SetName(chart, string.IsNullOrEmpty(s.Unit) ? s.Title : $"{s.Title}, {Volt.Desktop.Infrastructure.Loc.Unit(s.Unit)}");
    }

    private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    private double PlotWidth => Math.Max(1, ActualWidth - Left - Right);
    private double PlotHeight => Math.Max(1, ActualHeight - Top - Bottom);
    private double XToPixel(double x) => Left + (x - From) / Math.Max(1, To - From) * PlotWidth;
    private double PixelToX(double px) => From + (px - Left) / PlotWidth * Math.Max(1, To - From);

    protected override void OnRender(DrawingContext dc)
    {
        var culture = Infrastructure.Loc.Instance.Localizer.Culture;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var fg = Res("TextBrush", Brushes.Black);
        var muted = Res("MutedTextBrush", Brushes.Gray);
        var grid = Res("GridBrush", Brushes.LightGray);
        var surface = Res("ChartBackgroundBrush", Brushes.Transparent);
        var line = Res($"Line{LineIndex % 4}Brush", Brushes.SteelBlue);
        var band = Res("BandBrush", Brushes.Orange);
        var bandFill = Res("BandFillBrush", new SolidColorBrush(Color.FromArgb(40, 255, 165, 0)));
        var critical = Res("CriticalBrush", Brushes.Red);
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var bold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        FormattedText Text(string s, Brush b, double size = 11, Typeface? face = null) =>
            new(s, culture, FlowDirection.LeftToRight, face ?? typeface, size, b, dpi);

        dc.DrawRectangle(surface, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (IsKeyboardFocused) dc.DrawRectangle(null, new Pen(Res("AccentBrush", Brushes.Blue), 1.5), new Rect(0.75, 0.75, ActualWidth - 1.5, ActualHeight - 1.5));

        var s = Series;
        string title = s is null ? "" : string.IsNullOrEmpty(s.Unit) ? s.Title : $"{s.Title}, {Volt.Desktop.Infrastructure.Loc.Unit(s.Unit)}";
        dc.DrawText(Text(title, fg, 12, bold), new Point(Left, 3));

        double plotW = PlotWidth, plotH = PlotHeight;
        var gridPen = new Pen(grid, 1);
        gridPen.Freeze();

        // Y range from the visible points.
        double min = double.NaN, max = double.NaN;
        if (s is not null)
        {
            for (int i = 0; i < s.X.Length; i++)
            {
                if (double.IsNaN(s.Y[i]) || s.X[i] < From || s.X[i] > To) continue;
                if (double.IsNaN(min) || s.Y[i] < min) min = s.Y[i];
                if (double.IsNaN(max) || s.Y[i] > max) max = s.Y[i];
            }
        }

        bool empty = double.IsNaN(min);
        if (empty) { min = 0; max = 1; }
        if (s?.Unit == Units.Percent) { min = Math.Min(0, min); max = Math.Max(100, max); }
        else
        {
            if (max - min < 1e-9) { min -= 1; max += 1; }
            double pad = (max - min) * 0.08;
            min -= pad;
            max += pad;
            if (min < 0 && !double.IsNaN(min) && s?.Kind is MetricKind.Temperature or MetricKind.Frequency or MetricKind.Data or MetricKind.FanSpeed or MetricKind.Power)
                min = Math.Max(min, 0);
        }
        double YToPixel(double v) => Top + (1 - (v - min) / (max - min)) * plotH;

        string above = "";
        for (int i = 0; i <= 4; i++)
        {
            double v = min + (max - min) * i / 4;
            double y = Math.Round(YToPixel(v)) + 0.5;
            dc.DrawLine(gridPen, new Point(Left, y), new Point(Left + plotW, y));
            if (!empty)
            {
                string number = ValueFormatter.Number(v, s?.Kind ?? MetricKind.Other, culture);
                if (number == above) continue; // a steady value: the same number on every line says nothing
                above = number;
                var label = Text(number, muted);
                dc.DrawText(label, new Point(Left - 6 - label.Width, y - label.Height / 2));
            }
        }
        double span = Math.Max(1, To - From);
        var taken = new List<(double From, double To)>();
        foreach (int i in new[] { 0, 4, 2, 1, 3 }) // the ends first; in a narrow chart the others make way
        {
            double x = From + span * i / 4;
            string text = Labels == AxisLabels.Relative ? "−" + ValueFormatter.Duration((long)(To - x)) : ValueFormatter.Duration((long)x);
            if (Labels == AxisLabels.Relative && i == 4) text = Infrastructure.Loc.T("chart.now");
            var label = Text(text, muted);
            double px = XToPixel(x) - (i == 0 ? 0 : i == 4 ? label.Width : label.Width / 2);
            if (taken.Any(o => px < o.To + 6 && px + label.Width > o.From - 6)) continue;
            taken.Add((px, px + label.Width));
            dc.DrawText(label, new Point(px, Top + plotH + 3));
        }

        var (marks, legend) = Bands is { Count: > 0 } shown ? ChartMarks.Arrange(shown, From, To, XToPixel, text => Text(text, band, 10).Width, Left, Left + plotW) : ([], []);
        // What the symbols mean, beside the title and as far as there is room.
        double end = Left + plotW, begin = Left + Text(title, fg, 12, bold).Width + 16;
        foreach (var (text, bad) in legend)
        {
            var label = Text(text, bad ? critical : band);
            if (end - label.Width < begin) break;
            dc.DrawText(label, new Point(end - label.Width, 4));
            end -= label.Width + 14;
        }

        dc.PushClip(new RectangleGeometry(new Rect(Left, Top - 2, plotW, plotH + 4)));

        // Event bands: hatched interval with a border and a short label, or a dashed line for an instant.
        if (Bands is { Count: > 0 } bands)
        {
            var hatch = HatchBrush(band);
            foreach (var b in bands)
            {
                if (b.To < From || b.From > To) continue;
                var brush = b.Critical ? critical : band;
                if (b.Point)
                {
                    var pen = new Pen(brush, 1.5) { DashStyle = DashStyles.Dash };
                    double x = XToPixel(b.From);
                    dc.DrawLine(pen, new Point(x, Top), new Point(x, Top + plotH));
                }
                else
                {
                    double x1 = XToPixel(b.From), x2 = Math.Max(x1 + 3, XToPixel(b.To));
                    var rect = new Rect(x1, Top, x2 - x1, plotH);
                    dc.DrawRectangle(bandFill, null, rect);
                    dc.DrawRectangle(hatch, new Pen(brush, 1), rect);
                }
            }
            foreach (var m in marks)
            {
                var label = Text(m.Text, m.Critical ? critical : band, 10);
                // A word stands on the hatching of a test run.
                if (m.Text.Length > 1) dc.DrawRectangle(surface, null, new Rect(m.X - 1, Top + 1, m.Width + 2, label.Height));
                dc.DrawText(label, new Point(m.X, Top));
            }
        }

        if (s is not null && !empty)
        {
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                bool open = false;
                for (int i = 0; i < s.X.Length; i++)
                {
                    if (double.IsNaN(s.Y[i])) { open = false; continue; }
                    var p = new Point(XToPixel(s.X[i]), YToPixel(s.Y[i]));
                    bool isolated = !open && (i + 1 >= s.X.Length || double.IsNaN(s.Y[i + 1]));
                    if (!open)
                    {
                        ctx.BeginFigure(p, false, false);
                        open = true;
                        // A single valid point between gaps is drawn as a short tick so it stays visible.
                        if (isolated) ctx.LineTo(new Point(p.X + 1.5, p.Y), true, false);
                    }
                    else ctx.LineTo(p, true, false);
                }
            }
            geometry.Freeze();
            var linePen = new Pen(line, 1.6) { LineJoin = PenLineJoin.Round };
            linePen.Freeze();
            dc.DrawGeometry(null, linePen, geometry);
        }

        if (_dragStart is { } start)
        {
            double a = Math.Min(start, _dragNow), b = Math.Max(start, _dragNow);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(50, 80, 140, 255)), new Pen(Res("AccentBrush", Brushes.Blue), 1), new Rect(a, Top, b - a, plotH));
        }
        dc.Pop();

        dc.DrawRectangle(null, gridPen, new Rect(Left + 0.5, Top + 0.5, plotW - 1, plotH - 1));

        if (empty)
        {
            var label = Text(Infrastructure.Loc.T("chart.nodata"), muted, 12);
            dc.DrawText(label, new Point(Left + (plotW - label.Width) / 2, Top + (plotH - label.Height) / 2));
        }

        // Shared cursor with the value at that time.
        if (!double.IsNaN(CursorX) && CursorX >= From && CursorX <= To)
        {
            double x = Math.Round(XToPixel(CursorX)) + 0.5;
            var cursorPen = new Pen(fg, 1) { DashStyle = DashStyles.Dot };
            dc.DrawLine(cursorPen, new Point(x, Top), new Point(x, Top + plotH));
            string valueText = ValueAt(CursorX, culture), what = EventAt(CursorX);
            string time = ValueFormatter.Duration((long)CursorX);
            var label = Text($"{time}  {valueText}" + (what.Length > 0 ? "  " + what : ""), fg, 11, bold);
            (label.MaxTextWidth, label.MaxLineCount, label.Trimming) = (Math.Max(40, plotW - 12), 1, TextTrimming.CharacterEllipsis);
            double lx = Math.Max(Left + 4, x + 6 + label.Width > Left + plotW ? x - 6 - label.Width : x + 6);
            var box = new Rect(lx - 3, Top + 16, label.Width + 6, label.Height + 2);
            dc.DrawRectangle(surface, new Pen(grid, 1), box);
            dc.DrawText(label, new Point(lx, Top + 17));
        }
    }

    /// <summary>The event somebody points at, within five pixels.</summary>
    private string EventAt(double x) => Bands is { Count: > 0 } bands ? ChartMarks.At(bands, x, 5 * Math.Max(1, To - From) / PlotWidth) : "";

    private string ValueAt(double x, CultureInfo culture)
    {
        var s = Series;
        if (s is null || s.RawT.Length == 0) return ValueFormatter.Missing;
        int i = Aggregator.LowerBound(s.RawT, (long)x);
        int best = -1;
        double bestDist = double.MaxValue;
        foreach (int j in new[] { i - 1, i })
        {
            if (j < 0 || j >= s.RawT.Length) continue;
            double d = Math.Abs(s.RawT[j] - x);
            if (d < bestDist) { bestDist = d; best = j; }
        }
        // Too far from any sample: there is no value at this moment.
        if (best < 0 || bestDist > Math.Max(3000, (To - From) / 200)) return ValueFormatter.Missing;
        double v = s.RawV[best];
        return double.IsNaN(v) ? Infrastructure.Loc.T("chart.gap") : $"{ValueFormatter.Number(v, s.Kind, culture)} {Volt.Desktop.Infrastructure.Loc.Unit(s.Unit)}".Trim();
    }

    private static Brush HatchBrush(Brush color)
    {
        var pen = new Pen(color, 1);
        var drawing = new GeometryDrawing(null, pen, new LineGeometry(new Point(0, 8), new Point(8, 0)));
        var brush = new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 8, 8), ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 8, 8), ViewboxUnits = BrushMappingMode.Absolute, Opacity = 0.7,
        };
        brush.Freeze();
        return brush;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        double px = e.GetPosition(this).X;
        if (_dragStart is not null)
        {
            _dragNow = Math.Clamp(px, Left, Left + PlotWidth);
            InvalidateVisual();
        }
        if (px >= Left && px <= Left + PlotWidth) CursorX = PixelToX(px);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (e.ClickCount == 2)
        {
            ResetCommand?.Execute(null);
            return;
        }
        double px = e.GetPosition(this).X;
        if (px < Left || px > Left + PlotWidth) return;
        _dragStart = _dragNow = px;
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragStart is not { } start) return;
        ReleaseMouseCapture();
        _dragStart = null;
        double a = Math.Min(start, _dragNow), b = Math.Max(start, _dragNow);
        if (b - a >= 8)
        {
            var range = (PixelToX(a), PixelToX(b));
            if (SelectionCommand?.CanExecute(range) == true) SelectionCommand.Execute(range);
        }
        InvalidateVisual();
    }

    /// <summary>Time and value under the cursor, for screen readers.</summary>
    private string Spoken => double.IsNaN(CursorX) ? "" : $"{ValueFormatter.Duration((long)CursorX)}  {ValueAt(CursorX, Infrastructure.Loc.Instance.Localizer.Culture)}  {EventAt(CursorX)}".Trim();
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new PicturePeer(this, () => Infrastructure.Loc.T("chart.nodata"), () => Spoken);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        string before = Spoken;
        Move(e);
        if (e.Handled && Spoken != before)
            System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(System.Windows.Automation.ValuePatternIdentifiers.ValueProperty, before, Spoken);
    }

    private void Move(KeyEventArgs e)
    {
        double step = (To - From) / 100;
        if (double.IsNaN(CursorX)) CursorX = (From + To) / 2;
        switch (e.Key)
        {
            case Key.Left: CursorX = Math.Max(From, CursorX - step); e.Handled = true; break;
            case Key.Right: CursorX = Math.Min(To, CursorX + step); e.Handled = true; break;
            case Key.Home: CursorX = From; e.Handled = true; break;
            case Key.End: CursorX = To; e.Handled = true; break;
            case Key.Escape: CursorX = double.NaN; ResetCommand?.Execute(null); e.Handled = true; break;
        }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); InvalidateVisual(); }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 180 : Math.Max(MinHeight, Math.Min(availableSize.Height, 240)));
}
