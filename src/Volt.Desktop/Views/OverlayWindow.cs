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
    private readonly CoverWatch _cover = new();
    private bool _guessed;
    /// <summary>The game hides the overlay and there is no other monitor. False = Windows only says that a game has asked for that mode. Once per overlay.</summary>
    public event Action<bool>? ExclusiveSeen;

    private void LookForExclusive()
    {
        bool? covers = _services.Frames.Covers;
        switch (_cover.Look(covers, Monitors().Count > 1, _services.Frames.CurrentTarget ?? 0))
        {
            case CoverStep.Tell: ExclusiveSeen?.Invoke(true); return;
            case CoverStep.MoveAway:
                _services.Notice = (Infrastructure.Loc.F("overlay.moved", _services.Frames.CurrentTargetName ?? Infrastructure.Loc.T("games.unknownApp")), DateTime.UtcNow.AddSeconds(20));
                Place();
                return;
            case CoverStep.ComeBack: Place(); return;
        }
        if (covers is not null || _guessed || SHQueryUserNotificationState(out int state) != 0 || state != RunningFullScreenD3D) return;
        _guessed = true;
        ExclusiveSeen?.Invoke(false);
    }

    private static List<IntPtr> Monitors()
    {
        var all = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, IntPtr _, IntPtr _) => { all.Add(monitor); return true; }, IntPtr.Zero);
        return all;
    }

    private static PixelRect AreaOf(IntPtr monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(monitor, ref info) ? info.Monitor.Pixels : default;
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

    /// <summary>How much larger the overlay is on the monitor of this window; for the preview.</summary>
    internal static double SizeAt(IntPtr window)
    {
        IntPtr monitor = MonitorFromWindow(window, Nearest);
        return AreaOf(monitor) is { Width: > 0 } area ? OverlayPlace.AutoSize(area, GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1) : 1;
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
        if (_cover.Away && Monitors() is var all && OverlayPlace.Other(all.Select(AreaOf).ToList(), info.Monitor.Pixels) is >= 0 and var other && GetMonitorInfo(all[other], ref info)) (monitor, over) = (all[other], null);
        double scaling = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;
        _panel.Enlarge(OverlayPlace.AutoSize(info.Monitor.Pixels, scaling));
        int margin = (int)Math.Round(12 * scaling);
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
    private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr area, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr parameter);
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
    /// <summary>A shade of its own, for an overlay without a background: thin light bars cannot be seen against a bright sky.</summary>
    public bool Shaded { get; set; }
    private static readonly Brush Shade = new SolidColorBrush(Color.FromArgb(130, 0, 0, 0));

    protected override void OnRender(DrawingContext dc)
    {
        if (_frames.Length < 2) return;
        double w = ActualWidth, h = ActualHeight;
        if (Shaded) dc.DrawRectangle(Shade, null, new Rect(0, 0, w, h));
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
