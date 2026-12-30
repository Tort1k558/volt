using System.Windows;
using System.Windows.Media;

namespace Volt.Desktop.Controls;

/// <summary>
/// Text in several colours with a dark edge around every letter, so that it can be read on snow as well as at night. It is only laid out
/// and drawn anew when something in it has changed.
/// </summary>
public sealed class OutlinedText : FrameworkElement
{
    private const double Size = 14, Line = 19;
    private static readonly Typeface Face = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Pen Edge = FrozenPen();
    private static Pen FrozenPen() { var p = new Pen(new SolidColorBrush(Color.FromArgb(235, 0, 0, 0)), 3) { LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }

    private IReadOnlyList<(string Text, Brush Brush)> _parts = [];
    private FormattedText? _text;
    private Geometry? _shape;
    /// <summary>How often it was laid out, for tests.</summary>
    internal int Laid { get; private set; }

    public void Show(IReadOnlyList<(string Text, Brush Brush)> parts)
    {
        if (parts.SequenceEqual(_parts)) return;
        _parts = parts;
        Laid++;
        _text = new FormattedText(string.Concat(parts.Select(p => p.Text)), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, Size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip) { LineHeight = Line };
        int at = 0;
        foreach (var (text, brush) in parts) { if (text.Length > 0) _text.SetForegroundBrush(brush, at, text.Length); at += text.Length; }
        _shape = _text.BuildGeometry(default);
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available) => _text is null ? default : new(Math.Ceiling(_text.WidthIncludingTrailingWhitespace), Math.Ceiling(_text.Height));

    protected override void OnRender(DrawingContext dc)
    {
        if (_text is null) return;
        dc.DrawGeometry(null, Edge, _shape);
        dc.DrawText(_text, default);
    }
}
