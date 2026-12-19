using System.Windows.Controls;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop.Views;

public partial class OverviewView : UserControl
{
    public OverviewView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => (DataContext as OverviewViewModel)?.UpdateLayout(e.NewSize.Width);
        DataContextChanged += (_, _) => (DataContext as OverviewViewModel)?.UpdateLayout(ActualWidth);
    }
}
