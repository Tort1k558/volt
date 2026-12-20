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
    private readonly FrameGraph _graph = new() { Width = 220, Height = 44, Margin = new Thickness(8, 0, 8, 6) };
    private readonly Border _panel;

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
        var stack = new StackPanel();
        stack.Children.Add(_text);
        stack.Children.Add(_graph);
        _panel = new Border { CornerRadius = new CornerRadius(4), Child = stack };
        Content = _panel;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { MakeClickThrough(); ApplySettings(); _timer.Start(); Refresh(); };
        SizeChanged += (_, _) => Place();
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>Applies corner, size and background opacity from the settings.</summary>
    public void ApplySettings()
    {
        var s = _services.Settings;
        _panel.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(s.OverlayOpacity * 255, 0, 255), 0, 0, 0));
        _panel.LayoutTransform = new ScaleTransform(Math.Clamp(s.OverlayScale, 0.6, 2.5), Math.Clamp(s.OverlayScale, 0.6, 2.5));
        _graph.Visibility = s.OverlayGraph ? Visibility.Visible : Visibility.Collapsed;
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
        if (_services.Settings.OverlayGraph && _services.Frames.CurrentTarget is { } pid)
        {
            double now = Volt.Windows.Frames.PresentMonCapture.NowQpcMs();
            _graph.Frames = _services.Capture.Since(now - 4000).Where(f => f.ProcessId == pid).Select(f => f.FrameTimeMs).ToArray();
        }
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
