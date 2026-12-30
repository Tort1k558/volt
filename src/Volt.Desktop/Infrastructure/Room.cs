using System.Windows;
using System.Windows.Controls;

namespace Volt.Desktop.Infrastructure;

/// <summary>
/// Columns that are left out while the table is narrow: <c>i:Room.From="700"</c>. A table that has to be pushed sideways hides its
/// most important column as easily as the least important one.
/// </summary>
public static class Room
{
    public static readonly DependencyProperty FromProperty = DependencyProperty.RegisterAttached("From", typeof(double), typeof(Room), new PropertyMetadata(0.0));
    public static double GetFrom(DependencyObject column) => (double)column.GetValue(FromProperty);
    public static void SetFrom(DependencyObject column, double value) => column.SetValue(FromProperty, value);

    /// <summary>Set by the style of all tables.</summary>
    public static readonly DependencyProperty WatchProperty = DependencyProperty.RegisterAttached("Watch", typeof(bool), typeof(Room), new PropertyMetadata(false, (d, e) =>
    {
        if (d is DataGrid table && e.NewValue is true) table.SizeChanged += (_, _) => Arrange(table, table.ActualWidth);
    }));
    public static bool GetWatch(DependencyObject table) => (bool)table.GetValue(WatchProperty);
    public static void SetWatch(DependencyObject table, bool value) => table.SetValue(WatchProperty, value);

    internal static void Arrange(DataGrid table, double width)
    {
        foreach (var column in table.Columns)
            if (GetFrom(column) is > 0 and var from) column.Visibility = width >= from ? Visibility.Visible : Visibility.Collapsed;
    }
}
