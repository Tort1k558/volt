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
}
