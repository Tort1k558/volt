using System.Windows;
using System.Windows.Controls;

namespace Volt.Desktop.Controls;

/// <summary>
/// A text with its buttons beside it. Laid out like a <see cref="DockPanel"/> (children docked to the right are the buttons, the last child is
/// the text), but where the buttons would leave the text too little room they go below it. A DockPanel lets them take the room and
/// breaks the text into columns of single letters.
/// </summary>
public sealed class SideBySide : Panel
{
    private const double Gap = 10;

    public static readonly DependencyProperty MinTextWidthProperty = DependencyProperty.Register(nameof(MinTextWidth), typeof(double), typeof(SideBySide),
        new FrameworkPropertyMetadata(220.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>What the text gets at least beside the buttons, unless it is short enough to need less.</summary>
    public double MinTextWidth { get => (double)GetValue(MinTextWidthProperty); set => SetValue(MinTextWidthProperty, value); }

    private bool _below;

    private UIElement? Text => InternalChildren.Count == 0 ? null : InternalChildren[^1];
    private IEnumerable<UIElement> Others => InternalChildren.Cast<UIElement>().Take(Math.Max(0, InternalChildren.Count - 1));
    private IEnumerable<UIElement> Buttons => Others.Where(c => DockPanel.GetDock(c) == Dock.Right);
    private IEnumerable<UIElement> Leading => Others.Where(c => DockPanel.GetDock(c) != Dock.Right);

    protected override Size MeasureOverride(Size available)
    {
        if (Text is not { } text) return default;
        foreach (var c in Others) c.Measure(available);
        double lead = Leading.Sum(c => c.DesiredSize.Width), side = Buttons.Sum(c => c.DesiredSize.Width), high = Others.Select(c => c.DesiredSize.Height).DefaultIfEmpty(0).Max();
        double rest = Math.Max(0, available.Width - lead - side);
        _below = false;
        if (side > 0 && rest < MinTextWidth)
        {
            text.Measure(new Size(double.PositiveInfinity, available.Height));
            _below = text.DesiredSize.Width > rest;
        }
        if (!_below)
        {
            text.Measure(new Size(rest, available.Height));
            return new Size(lead + text.DesiredSize.Width + side, Math.Max(high, text.DesiredSize.Height));
        }
        var room = new Size(Math.Max(0, available.Width - lead), available.Height);
        text.Measure(room);
        foreach (var b in Buttons) b.Measure(room);
        var row = Flow(lead, 0, room.Width, null);
        double leadHigh = Leading.Select(c => c.DesiredSize.Height).DefaultIfEmpty(0).Max();
        return new Size(lead + Math.Max(text.DesiredSize.Width, row.Width), Math.Max(leadHigh, text.DesiredSize.Height + Gap + row.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (Text is not { } text) return final;
        double left = 0, right = final.Width;
        foreach (var c in Leading) { c.Arrange(new Rect(left, 0, c.DesiredSize.Width, final.Height)); left += c.DesiredSize.Width; }
        if (_below)
        {
            text.Arrange(new Rect(left, 0, Math.Max(0, final.Width - left), text.DesiredSize.Height));
            Flow(left, text.DesiredSize.Height + Gap, Math.Max(0, final.Width - left), (b, place) => b.Arrange(place));
            return final;
        }
        foreach (var b in Buttons) { right -= b.DesiredSize.Width; b.Arrange(new Rect(Math.Max(left, right), 0, b.DesiredSize.Width, final.Height)); }
        text.Arrange(new Rect(left, 0, Math.Max(0, right - left), final.Height));
        return final;
    }

    /// <summary>The buttons below the text, in the order they have beside it; the first one lines up with the text whatever its margin is.</summary>
    private Size Flow(double left, double top, double room, Action<UIElement, Rect>? place)
    {
        double x = 0, y = 0, line = 0, widest = 0;
        foreach (var b in Buttons.Reverse().Where(b => b.DesiredSize.Width > 0))
        {
            double margin = b is FrameworkElement f ? f.Margin.Left : 0, width = b.DesiredSize.Width;
            if (x > 0 && x + width > room + 0.5) { y += line + Gap; x = line = 0; }
            double shift = x == 0 ? margin : 0;
            place?.Invoke(b, new Rect(left + x - shift, top + y, width, b.DesiredSize.Height));
            x += width - shift;
            line = Math.Max(line, b.DesiredSize.Height);
            widest = Math.Max(widest, x);
        }
        return new Size(widest, y + line);
    }
}
