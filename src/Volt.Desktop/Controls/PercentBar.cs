using System.Windows;
using System.Windows.Media;

namespace Volt.Desktop.Controls;

/// <summary>A horizontal bar filled to <see cref="Value"/> percent of its own width; NaN draws nothing.</summary>
public sealed class PercentBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(PercentBar),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(PercentBar),
        new FrameworkPropertyMetadata(Brushes.SteelBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>Value that fills the whole width (100 by default; 200 for "relative to reference" bars).</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(PercentBar),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (double.IsNaN(Value) || Maximum <= 0) return;
        double width = Math.Clamp(Value / Maximum, 0, 1) * ActualWidth;
        double r = Math.Min(3, ActualHeight / 2);
        dc.DrawRoundedRectangle(Fill, null, new Rect(0, 0, width, ActualHeight), r, r);
    }
}
