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
        _panel = new Volt.Desktop.Controls.OverlayPanel(services, preview: false);
        Content = _panel;
        Loaded += (_, _) => { MakeClickThrough(); Place(); _follow.Start(); };
        SizeChanged += (_, _) => Place();
        Closed += (_, _) => _follow.Stop();
        _follow.Tick += (_, _) => { Place(); LookForExclusive(); };
    }

    /// <summary>The game may change its monitor or its window, or lay itself on top, at any time.</summary>
    private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _exclusiveReported;
    /// <summary>A game has asked for the exclusive full-screen mode, in which it may cover the overlay. Once per overlay.</summary>
    public event Action? ExclusiveSeen;

    private void LookForExclusive()
    {
        if (_exclusiveReported || SHQueryUserNotificationState(out int state) != 0 || state != RunningFullScreenD3D) return;
        _exclusiveReported = true;
        ExclusiveSeen?.Invoke();
    }

    /// <summary>The largest visible window of the program.</summary>
    private static IntPtr WindowOf(int process)
    {
        IntPtr best = IntPtr.Zero;
        long most = 0;
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window) || GetWindowThreadProcessId(window, out int owner) == 0 || owner != process || !GetWindowRect(window, out var r)) return true;
            long size = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
            if (size > most) (most, best) = (size, window);
            return true;
        }, IntPtr.Zero);
        return best;
    }

    /// <summary>Applies everything that was changed on the overlay page.</summary>
    public void ApplySettings()
    {
        _panel.Apply();
        Place();
    }

    private void Place()
    {
        var self = new WindowInteropHelper(this).Handle;
        if (self == IntPtr.Zero || !GetWindowRect(self, out var own)) return;
        IntPtr game = (_services.Frames.FixedTarget ?? _services.Frames.CurrentTarget) is { } pid ? WindowOf(pid) : IntPtr.Zero;
        // Without a game the main monitor, which begins at zero.
        IntPtr monitor = game != IntPtr.Zero ? MonitorFromWindow(game, Nearest) : MonitorFromPoint(default, Nearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        PixelRect? over = game != IntPtr.Zero && GetWindowRect(game, out var g) ? g.Pixels : null;
        int margin = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? (int)Math.Round(12 * dpi / 96.0) : 12;
        var (x, y) = OverlayPlace.Compute(info.Monitor.Pixels, info.Work.Pixels, over, own.Right - own.Left, own.Bottom - own.Top, _services.Settings.OverlayCorner, margin);
        // Also puts it above a game that has meanwhile made itself topmost.
        SetWindowPos(self, TopMost, x, y, 0, 0, NoSize | NoActivate | NoOwnerOrder);
    }

    private void MakeClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int style = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    private const int RunningFullScreenD3D = 3;
    private const uint Nearest = 2, NoSize = 1, NoActivate = 0x10, NoOwnerOrder = 0x200;
    private static readonly IntPtr TopMost = new(-1);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; public readonly PixelRect Pixels => new(Left, Top, Right, Bottom); }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct Position { public int X, Y; }
    private delegate bool WindowCallback(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Position point, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}

/// <summary>Frame times of the last seconds as bars: taller = slower frame; red bars are stutters (≥ 2.5 × median, ≥ 40 ms).</summary>
public sealed class FrameGraph : FrameworkElement
{
    private static readonly Pen Normal = Frozen(Color.FromRgb(120, 200, 255), 1), Bad = Frozen(Color.FromRgb(255, 90, 80), 1.5), Middle = Frozen(Color.FromArgb(120, 255, 255, 255), 1, DashStyles.Dot);
    private static Pen Frozen(Color c, double width, DashStyle? dash = null) { var p = new Pen(new SolidColorBrush(c), width) { DashStyle = dash ?? DashStyles.Solid }; p.Freeze(); return p; }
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
        var bars = OverlayPlace.Bars(_frames, Math.Max(1, (int)w));
        int n = bars.Length;
        for (int i = 0; i < n; i++)
        {
            double x = Math.Round(i * w / n) + 0.5;
            double v = Math.Min(bars[i], top);
            dc.DrawLine(bars[i] >= threshold ? Bad : Normal, new Point(x, h), new Point(x, h - v / top * h));
        }
        double my = h - median / top * h;
        dc.DrawLine(Middle, new Point(0, my), new Point(w, my));
    }
}
