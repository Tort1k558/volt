using System.Windows;
using System.Windows.Controls;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop.Views;

public partial class CleanerView : UserControl
{
    public CleanerView() => InitializeComponent();

    private void OnCheck(object sender, RoutedEventArgs e) => (DataContext as CleanerViewModel)?.OnSelectionChanged();
}
