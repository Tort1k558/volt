using System.Collections;
using System.Windows;
using System.Windows.Media;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.Controls;

/// <summary>One part of a <see cref="ShareBar"/>: label, share 0..1 and a brush resource key (for example "Line0Brush").</summary>
public sealed record ShareSegment(string Label, double Share, string BrushKey) : SpokenRecord
{
    public string Percent => $"{Share * 100:0} %";
}

/// <summary>Horizontal bar split into coloured parts by share (100 % stacked), with rounded ends.</summary>
public sealed class ShareBar : FrameworkElement
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(nameof(Segments), typeof(IEnumerable), typeof(ShareBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSegmentsChanged));

    /// <summary>Redraws when items are added to or removed from an observable collection.</summary>
    private static void OnSegmentsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var bar = (ShareBar)d;
        if (e.OldValue is System.Collections.Specialized.INotifyCollectionChanged o) o.CollectionChanged -= bar.OnItemsChanged;
        if (e.NewValue is System.Collections.Specialized.INotifyCollectionChanged n) n.CollectionChanged += bar.OnItemsChanged;
    }

    private void OnItemsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    public IEnumerable? Segments { get => (IEnumerable?)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 || h < 2 || Segments is null) return;
        var parts = Segments.OfType<ShareSegment>().Where(s => s.Share > 0).ToList();
        double total = parts.Sum(p => p.Share);
        if (total <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), h / 2, h / 2));
        double x = 0;
        foreach (var p in parts)
        {
            double pw = p.Share / total * w;
            var brush = TryFindResource(p.BrushKey) as Brush ?? Brushes.Gray;
            dc.DrawRectangle(brush, null, new Rect(x, 0, Math.Max(0, pw - 2), h));
            x += pw;
        }
        dc.Pop();
    }
}
