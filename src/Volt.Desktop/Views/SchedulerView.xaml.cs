using System.Windows.Controls;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop.Views;

public partial class SchedulerView : UserControl
{
    public SchedulerView()
    {
        InitializeComponent();
        Loaded += (_, _) => (DataContext as SchedulerPanel)?.OnShown();
    }
}
