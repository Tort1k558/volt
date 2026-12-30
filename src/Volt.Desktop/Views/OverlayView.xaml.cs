using System.Windows;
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
        Loaded += (_, _) => { Connect(); FitPreview(); };
        SizeChanged += (_, _) => FitPreview();
        Unloaded += (_, _) => { if (_vm is not null) _vm.Changed -= Redraw; _vm = null; };
    }

    private void Connect()
    {
        if (_vm is not null || DataContext is not OverlayViewModel vm) return;
        _vm = vm;
        PreviewHost.Child = new OverlayPanel(vm.Services, preview: true);
        vm.Changed += Redraw;
    }

    /// <summary>What is seen here has to be as large as what appears over the game.</summary>
    private void FitPreview()
    {
        if (PreviewHost.Child is not OverlayPanel panel) return;
        panel.OnPage((Application.Current?.TryFindResource("TextSize") as System.Windows.Media.ScaleTransform)?.ScaleX ?? 1);
        if (PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource source) panel.Enlarge(OverlayWindow.SizeAt(source.Handle));
    }

    private void Redraw() => (PreviewHost.Child as OverlayPanel)?.Apply();
}
