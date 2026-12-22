using System.Windows.Controls;
using Volt.Desktop.Controls;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop.Views;

public partial class OverlayView : UserControl
{
    private OverlayViewModel? _vm;

    public OverlayView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Connect();
        Loaded += (_, _) => Connect();
        Unloaded += (_, _) => { if (_vm is not null) _vm.Changed -= Redraw; _vm = null; };
    }

    private void Connect()
    {
        if (_vm is not null || DataContext is not OverlayViewModel vm) return;
        _vm = vm;
        PreviewHost.Child = new OverlayPanel(vm.Services, preview: true);
        vm.Changed += Redraw;
    }

    private void Redraw() => (PreviewHost.Child as OverlayPanel)?.Apply();
}
