using System.Windows;
using System.Windows.Controls;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop.Views;

public partial class SessionsView : UserControl
{
    public SessionsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => { (DataContext as SessionsViewModel)?.UpdateLayout(e.NewSize.Width); Arrange(e.NewSize.Width < 740); };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SessionsViewModel old) (old.ChartWanted, old.AnswerWanted) = (null, null);
            if (e.NewValue is SessionsViewModel vm) (vm.ChartWanted, vm.AnswerWanted) = (ShowChart, ShowAnswer);
        };
    }

    /// <summary>It stands below the answer, in a small window out of sight.</summary>
    private void ShowChart() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => FrameChartCard.BringIntoView());

    /// <summary>Whoever comes from "see what got in the way" wants the answer and not the list above it.</summary>
    private void ShowAnswer() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => PlayView.BringIntoView());

    private bool _stacked;

    /// <summary>In a small window the list stands above the recording: beside it, one line was left for what the recording is opened for.</summary>
    private void Arrange(bool stacked)
    {
        if (stacked == _stacked) return; // the width somebody has given the list stays
        _stacked = stacked;
        var rest = new GridLength(1, GridUnitType.Star);
        (ListColumn.Width, ListColumn.MinWidth) = stacked ? (rest, 0) : (new(260), 180);
        SplitColumn.Width = stacked ? new(0) : GridLength.Auto;
        (DetailColumn.Width, DetailColumn.MinWidth) = stacked ? (new(0), 0) : (rest, 240);
        (ListRow.Height, DetailRow.Height) = stacked ? (GridLength.Auto, rest) : (rest, new(0));
        (ListPane.MaxHeight, ListPane.Margin) = stacked ? (210, new(0, 0, 0, 12)) : (double.PositiveInfinity, default(Thickness));
        Grid.SetRow(DetailPane, stacked ? 2 : 1);
        Grid.SetColumn(DetailPane, stacked ? 0 : 2);
    }

    /// <summary>Rarely needed actions: exports and deleting.</summary>
    private void OnMore(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.DataContext = DataContext;
        menu.IsOpen = true;
    }
}
