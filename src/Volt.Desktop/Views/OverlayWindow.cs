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
    private readonly TextBlock _text;
    private readonly DispatcherTimer _timer;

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
        _text = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            Margin = new Thickness(8, 4, 8, 4), LineHeight = 18,
        };
        Content = new Border { Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), CornerRadius = new CornerRadius(4), Child = _text };
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { MakeClickThrough(); _timer.Start(); Refresh(); };
        Closed += (_, _) => _timer.Stop();
    }

    private void MakeClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int style = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    private void Refresh()
    {
        var hub = _services.Hub;
        if (!hub.IsOpen) return;
        var metrics = hub.Metrics;
        var live = hub.Live.Snapshot();
        double? V(MetricRole role, DeviceKind? kind = null)
        {
            for (int i = 0; i < metrics.Count && i < live.Length; i++)
            {
                if (metrics[i].Role != role || live[i].Status != SampleStatus.Ok) continue;
                if (kind is not null && hub.Devices.FirstOrDefault(d => d.Key == metrics[i].DeviceKey)?.Kind != kind) continue;
                return live[i].Value;
            }
            return null;
        }
        var lines = new List<string>();
        if (V(MetricRole.Fps) is { } fps)
        {
            string app = _services.Frames.CurrentTargetName ?? "";
            lines.Add($"FPS {fps,5:0}  {V(MetricRole.FrameTime) ?? 0,5:0.0} ms  max {V(MetricRole.FrameTimeMax) ?? 0,4:0}");
            if (app.Length > 0) lines.Add(app.Length > 28 ? app[..28] : app);
        }
        else if (!_services.Capture.Running)
        {
            lines.Add(PresentMonHint());
        }
        string cpu = $"CPU {V(MetricRole.CpuLoadTotal) ?? 0,3:0}%";
        if (V(MetricRole.CpuTemperature) is { } ct) cpu += $" {ct,3:0}°C";
        if (V(MetricRole.CpuFrequency) is { } cf) cpu += $" {cf / 1000,4:0.00} GHz";
        lines.Add(cpu);
        if (V(MetricRole.GpuLoad) is { } gl)
        {
            string gpu = $"GPU {gl,3:0}%";
            if (V(MetricRole.GpuTemperature) is { } gt) gpu += $" {gt,3:0}°C";
            if (V(MetricRole.GpuPower) is { } gp) gpu += $" {gp,3:0} W";
            lines.Add(gpu);
        }
        if (V(MetricRole.RamUsed) is { } ru) lines.Add($"RAM {ru / 1024,4:0.0} GB" + (V(MetricRole.GpuMemoryUsed) is { } vu ? $"  VRAM {vu / 1024,4:0.0} GB" : ""));
        if (_services.Recorder.IsRecording) lines.Add("● REC " + Core.Localization.ValueFormatter.Duration(_services.Recorder.ElapsedMs));
        _text.Text = string.Join("\n", lines);
    }

    private static string PresentMonHint() => Infrastructure.Loc.T("overlay.noFrames");

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
