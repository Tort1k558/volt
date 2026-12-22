using System.Windows.Controls;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop.Views;

public partial class SessionsView : UserControl
{
    public SessionsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => (DataContext as SessionsViewModel)?.UpdateLayout(e.NewSize.Width);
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
