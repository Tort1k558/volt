using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Volt.Desktop.Infrastructure;

/// <summary>
/// A list inside a page that scrolls itself keeps the wheel for ever, also at its end, and the page behind it seems stuck. At the end,
/// or when everything in it is visible anyway, the wheel moves on to the page.
/// </summary>
internal static class WheelGoesOn
{
    public static void Register() => EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnWheel));

    private static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        // The event passes the page first and the list last; only the innermost one decides.
        if (e.Handled || sender is not ScrollViewer inner || !ReferenceEquals(Next(e.OriginalSource as DependencyObject), inner) || Moves(inner, e.Delta)) return;
        var outer = Next(VisualTreeHelper.GetParent(inner));
        while (outer is not null && !Moves(outer, e.Delta)) outer = Next(VisualTreeHelper.GetParent(outer));
        if (outer is null) return;
        e.Handled = true;
        outer.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = outer });
    }

    internal static bool Moves(ScrollViewer s, int delta) => Moves(s.VerticalOffset, s.ScrollableHeight, delta);
    internal static bool Moves(double offset, double scrollable, int delta) => scrollable > 0.5 && (delta > 0 ? offset > 0.5 : offset < scrollable - 0.5);

    private static ScrollViewer? Next(DependencyObject? at)
    {
        for (; at is not null; at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at)) if (at is ScrollViewer s) return s;
        return null;
    }
}
