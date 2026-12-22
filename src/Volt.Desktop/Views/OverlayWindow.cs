using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Services;

namespace Volt.Desktop.Views;

/// <summary>
/// Small always-on-top, click-through window with FPS, frame time and key temperatures. Works over borderless and
/// windowed games; exclusive full-screen games draw over it (a Windows limitation for normal windows).
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly AppServices _services;
    private readonly Volt.Desktop.Controls.OverlayPanel _panel;

    public OverlayWindow(AppServices services)
    {
        _services = services;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Left = 12;
        Top = 12;
        _panel = new Volt.Desktop.Controls.OverlayPanel(services, preview: false);
        Content = _panel;
        Loaded += (_, _) => { MakeClickThrough(); Place(); };
        SizeChanged += (_, _) => Place();
    }

    /// <summary>Applies everything that was changed on the overlay page.</summary>
    public void ApplySettings()
    {
        _panel.Apply();
        Place();
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        int corner = _services.Settings.OverlayCorner;
        Left = corner is 1 or 3 ? area.Right - ActualWidth - 12 : area.Left + 12;
        Top = corner is 2 or 3 ? area.Bottom - ActualHeight - 12 : area.Top + 12;
    }

    private void MakeClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int style = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}

/// <summary>Frame times of the last seconds as bars: taller = slower frame; red bars are stutters (≥ 2.5 × median, ≥ 40 ms).</summary>
public sealed class FrameGraph : FrameworkElement
{
    private double[] _frames = [];
    public double[] Frames { get => _frames; set { _frames = value; InvalidateVisual(); } }

    protected override void OnRender(DrawingContext dc)
    {
        if (_frames.Length < 2) return;
        double w = ActualWidth, h = ActualHeight;
        var sorted = _frames.Order().ToArray();
        double median = sorted[sorted.Length / 2];
        double top = Math.Max(median * 3, 20);
        double threshold = Math.Max(median * Volt.Core.Analysis.FrameStats.StutterFactor, Volt.Core.Analysis.FrameStats.StutterMinMs);
        var normal = new Pen(new SolidColorBrush(Color.FromRgb(120, 200, 255)), 1);
        var bad = new Pen(new SolidColorBrush(Color.FromRgb(255, 90, 80)), 1.5);
        int n = _frames.Length;
        for (int i = 0; i < n; i++)
        {
            double x = Math.Round(i * w / n) + 0.5;
            double v = Math.Min(_frames[i], top);
            dc.DrawLine(_frames[i] >= threshold ? bad : normal, new Point(x, h), new Point(x, h - v / top * h));
        }
        var mid = new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 1) { DashStyle = DashStyles.Dot };
        double my = h - median / top * h;
        dc.DrawLine(mid, new Point(0, my), new Point(w, my));
    }
}
