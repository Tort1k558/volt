using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Volt.Desktop.Infrastructure;

/// <summary>
/// How tables behave in a small window and with the keyboard.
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
        if (d is not DataGrid table || e.NewValue is not true) return;
        table.SizeChanged += (_, _) => Arrange(table, table.ActualWidth);
        table.PreviewKeyDown += OnKey;
    }));
    public static bool GetWatch(DependencyObject table) => (bool)table.GetValue(WatchProperty);
    public static void SetWatch(DependencyObject table, bool value) => table.SetValue(WatchProperty, value);

    /// <summary>
    /// The Tab key leaves the table. WPF would take it from cell to cell, hundreds of times before what comes behind the table; the arrows
    /// are there for that. Space or Enter presses the button in a cell.
    /// </summary>
    private static void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not UIElement at || (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0) return;
        if (e.Key == Key.Tab)
        {
            bool back = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            e.Handled = at.MoveFocus(new TraversalRequest(back ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
        }
        else if (e.Key is Key.Space or Key.Enter && at is DataGridCell cell && Button(cell) is { IsEnabled: true } button)
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(button);
            if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle) toggle.Toggle();
            else if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider press) press.Invoke();
            e.Handled = true;
        }
    }

    private static ButtonBase? Button(DependencyObject at)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var child = VisualTreeHelper.GetChild(at, i);
            if (child is ButtonBase { IsVisible: true } button) return button;
            if (Button(child) is { } inside) return inside;
        }
        return null;
    }

    internal static void Arrange(DataGrid table, double width)
    {
        foreach (var column in table.Columns)
            if (GetFrom(column) is > 0 and var from) column.Visibility = width >= from ? Visibility.Visible : Visibility.Collapsed;
    }
}
