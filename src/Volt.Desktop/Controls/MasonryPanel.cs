using System.Windows;
using System.Windows.Controls;

namespace Volt.Desktop.Controls;

/// <summary>
/// Cards of different heights in equal-width columns: each child goes to the currently shortest column, so short
/// cards do not leave empty space next to tall ones. Columns follow the width (MinColumnWidth).
/// </summary>
public sealed class MasonryPanel : Panel
{
    public static readonly DependencyProperty MinColumnWidthProperty = DependencyProperty.Register(nameof(MinColumnWidth), typeof(double), typeof(MasonryPanel),
        new FrameworkPropertyMetadata(420.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(nameof(MaxColumns), typeof(int), typeof(MasonryPanel),
        new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinColumnWidth { get => (double)GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }

    private int Columns(double width) =>
        double.IsInfinity(width) ? 1 : Math.Clamp((int)(width / Math.Max(1, MinColumnWidth)), 1, Math.Max(1, MaxColumns));

    private (Rect[] Slots, double Height) Layout(double width)
    {
        int columns = Columns(width);
        double columnWidth = double.IsInfinity(width) ? MinColumnWidth : width / columns;
        var heights = new double[columns];
        var slots = new Rect[InternalChildren.Count];
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Measure(new Size(columnWidth, double.PositiveInfinity));
            int c = Array.IndexOf(heights, heights.Min());
            slots[i] = new Rect(c * columnWidth, heights[c], columnWidth, child.DesiredSize.Height);
            heights[c] += child.DesiredSize.Height;
        }
        return (slots, heights.DefaultIfEmpty(0).Max());
    }

    protected override Size MeasureOverride(Size available)
    {
        var (_, height) = Layout(available.Width);
        return new Size(double.IsInfinity(available.Width) ? MinColumnWidth : available.Width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (slots, height) = Layout(final.Width);
        for (int i = 0; i < InternalChildren.Count; i++) InternalChildren[i].Arrange(slots[i]);
        return new Size(final.Width, height);
    }
}
