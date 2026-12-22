using System.Windows.Controls;
using System.Windows.Input;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop.Views;

public partial class RecoveryView : UserControl
{
    public RecoveryView() => InitializeComponent();

    private void OnOpen(object sender, MouseButtonEventArgs e) => (DataContext as RecoveryViewModel)?.EnterCommand.Execute(null);

    /// <summary>Like Explorer: Enter opens a folder, Backspace leaves it, Space ticks.</summary>
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (DataContext is not RecoveryViewModel vm) return;
        if (e.Key == Key.Enter) vm.EnterCommand.Execute(null);
        else if (e.Key == Key.Back && vm.CanGoUp) vm.UpCommand.Execute(null);
        else if (e.Key == Key.Space && vm.Current is { } row) row.Selected = row.Selected != true;
        else return;
        e.Handled = true;
    }
}
