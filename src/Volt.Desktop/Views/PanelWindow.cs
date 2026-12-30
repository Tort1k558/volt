using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Services;
using Volt.Windows.Frames;

namespace Volt.Desktop.Views;

/// <summary>
/// "Second screen" panel: large tiles with the key values, for a spare monitor or a small screen inside the case. The numbers are as large
/// as the window allows. Double-click toggles full screen on the monitor the window is on; Esc leaves full screen. It comes back where it
/// was, also after Volt was started anew.
/// </summary>
public sealed class PanelWindow : Window
{
    /// <param name="Needs">What the PC must be able to tell; without it the tile would show a dash for ever.</param>
    private sealed record Tile(MetricRole Needs, Func<double?> Value, string Format, string Unit, Func<double> Max, Border Frame, TextBlock Title, TextBlock Text, Border Bar);

    private static readonly Brush Blue = Frozen(90, 160, 255), Orange = Frozen(240, 160, 40), Red = Frozen(230, 70, 60), Grey = Frozen(165, 172, 188), Track = Frozen(40, 42, 50), Card = Frozen(24, 26, 32);
    private static SolidColorBrush Frozen(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    /// <summary>So long the tiles of a game stay after its last frame.</summary>
    private static readonly TimeSpan GameStays = TimeSpan.FromSeconds(10);

    private readonly AppServices _services;
    private readonly List<Tile> _tiles = [];
    private readonly UniformGrid _grid = new() { Margin = new Thickness(6) };
    private readonly DispatcherTimer _timer;
    private bool _full;
    private DateTime _gameSeen;
    private Dictionary<MetricRole, double>? _example;

    public PanelWindow(AppServices services)
    {
        _services = services;
        Title = "Volt — " + Infrastructure.Loc.T("panel.title");
        Width = 900;
        Height = 520;
        MinWidth = 220;
        MinHeight = 140;
        Background = Frozen(12, 13, 16);
        Content = _grid;

        Add("FPS", MetricRole.Fps, () => V(MetricRole.Fps), "0", "", () => 240);
        Add("1 % low", MetricRole.Fps, Low, "0", "", () => 240);
        Add("CPU", MetricRole.CpuLoadTotal, () => V(MetricRole.CpuLoadTotal), "0", "%", () => 100);
        Add("CPU", MetricRole.CpuTemperature, () => V(MetricRole.CpuTemperature), "0", "°C", () => 100);
        Add("CPU", MetricRole.CpuFrequency, () => V(MetricRole.CpuFrequency) / 1000, "0.00", Infrastructure.Loc.T("overlay.unit.ghz").Trim(), () => 6);
        Add("GPU", MetricRole.GpuLoad, () => V(MetricRole.GpuLoad), "0", "%", () => 100);
        Add("GPU", MetricRole.GpuTemperature, () => V(MetricRole.GpuTemperature), "0", "°C", () => 100);
        Add("GPU", MetricRole.GpuPower, () => V(MetricRole.GpuPower), "0", Infrastructure.Loc.T("overlay.unit.w").Trim(), () => 400);
        Add("VRAM", MetricRole.GpuMemoryUsed, () => V(MetricRole.GpuMemoryUsed) / 1024, "0.0", Infrastructure.Loc.T("overlay.unit.gb").Trim(), () => Math.Max(1, (V(MetricRole.GpuMemoryTotal) ?? 8192) / 1024));
        Add("RAM", MetricRole.RamUsed, () => V(MetricRole.RamUsed) is { } u && V(MetricRole.RamTotal) is { } t && t > 0 ? 100 * u / t : null, "0", "%", () => 100);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();
        SourceInitialized += (_, _) => ComeBack();
        Loaded += (_, _) => { _timer.Start(); Refresh(); };
        SizeChanged += (_, _) => Fit(_grid.ActualWidth, _grid.ActualHeight);
        Closing += (_, _) => Remember();
        Closed += (_, _) => _timer.Stop();
        MouseDoubleClick += (_, _) => ToggleFull();
        KeyDown += (_, e) => { if (e.Key == Key.Escape && _full) ToggleFull(); };
    }

    // ---- where it stands ----
    private void ComeBack()
    {
        var all = Monitors();
        IntPtr self = new WindowInteropHelper(this).Handle;
        if (PanelLayout.Place(_services.Settings.PanelPlace, all.Select(m => m.Whole).ToList()) is { } r)
        {
            SetWindowPos(self, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, NoZOrder | NoActivate);
            if (_services.Settings.PanelFull) ToggleFull();
        }
        // The first time: on the monitor on which nobody works.
        else if (all.Where(m => !m.First).Select(m => m.Work).FirstOrDefault() is { Width: > 0 } other && GetWindowRect(self, out var own))
        {
            int w = Math.Min(own.Right - own.Left, other.Width), h = Math.Min(own.Bottom - own.Top, other.Height);
            SetWindowPos(self, IntPtr.Zero, other.Left + (other.Width - w) / 2, other.Top + (other.Height - h) / 2, w, h, NoZOrder | NoActivate);
        }
        _services.Settings.PanelOpen = true;
        _services.Settings.Save();
    }

    private void Remember()
    {
        var s = _services.Settings;
        s.PanelFull = _full;
        // Of a window that fills the monitor the place before that is kept, and it lies on the same monitor.
        if (!_full && WindowState == WindowState.Normal && GetWindowRect(new WindowInteropHelper(this).Handle, out var r)) s.PanelPlace = PanelLayout.Text(new(r.Left, r.Top, r.Right, r.Bottom));
        // Closed together with Volt it comes back; the main window has gone by then.
        s.PanelOpen = Application.Current?.MainWindow is null;
        s.Save();
    }

    private void ToggleFull()
    {
        if (!_full && WindowState == WindowState.Normal && GetWindowRect(new WindowInteropHelper(this).Handle, out var r)) _services.Settings.PanelPlace = PanelLayout.Text(new(r.Left, r.Top, r.Right, r.Bottom));
        _full = !_full;
        // One that is large already would keep the task bar visible.
        if (_full && WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        WindowStyle = _full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = _full ? WindowState.Maximized : WindowState.Normal;
    }

    private static List<(PixelRect Whole, PixelRect Work, bool First)> Monitors()
    {
        var all = new List<(PixelRect, PixelRect, bool)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, IntPtr _, IntPtr _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info)) all.Add((Of(info.Monitor), Of(info.Work), (info.Flags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        return all;
        static PixelRect Of(Rect r) => new(r.Left, r.Top, r.Right, r.Bottom);
    }

    // ---- tiles ----
    private void Add(string title, MetricRole needs, Func<double?> value, string format, string unit, Func<double> max)
    {
        var text = new TextBlock { FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Text = "—" };
        var name = new TextBlock { Text = title, Foreground = Grey };
        var bar = new Border { Background = Blue, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var track = new Grid { Children = { new Border { Background = Track }, bar } };
        var frame = new Border
        {
            Margin = new Thickness(PanelLayout.Around / 2), Padding = new Thickness(PanelLayout.Across / 2, PanelLayout.Down / 2, PanelLayout.Across / 2, PanelLayout.Down / 2), CornerRadius = new CornerRadius(8),
            Background = Card, Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, text, track } },
        };
        _tiles.Add(new Tile(needs, value, format, unit, max, frame, name, text, bar));
    }

    /// <summary>Makes the numbers as large as this window allows.</summary>
    internal void Fit(double width, double height)
    {
        if (_grid.Children.Count == 0 || width <= 0 || height <= 0) return;
        var (columns, letters) = PanelLayout.Fit(_grid.Children.Count, width, height);
        _grid.Columns = columns;
        foreach (var t in _tiles)
        {
            (t.Text.FontSize, t.Title.FontSize) = (letters, Math.Max(10, letters * 0.36));
            var track = (Grid)t.Bar.Parent;
            (track.Height, track.Margin) = (Math.Max(3, letters * 0.11), new Thickness(0, letters * 0.12, 0, 0));
        }
    }

    /// <summary>Has told a value since the panel was opened. A sensor may be in the list and stay silent for ever, for example without administrator rights.</summary>
    private bool Known(MetricRole role) => _spoken.Contains(role) || V(role) is not null && _spoken.Add(role);
    private readonly HashSet<MetricRole> _spoken = [];

    private double? V(MetricRole role)
    {
        if (_example is not null) return _example.TryGetValue(role, out double made) ? made : null;
        var hub = _services.Hub;
        if (!hub.IsOpen) return null;
        var live = hub.Live.Snapshot();
        string? card = MainGpu.Now(hub.Metrics, k => k < live.Length && live[k].Status == SampleStatus.Ok ? live[k].Value : null);
        for (int i = 0; i < hub.Metrics.Count && i < live.Length; i++)
            if (hub.Metrics[i].Role == role && (card is null || !MainGpu.IsGpuRole(role) || hub.Metrics[i].DeviceKey == card) && live[i].Status == SampleStatus.Ok) return live[i].Value;
        return null;
    }

    /// <summary>The same as in the overlay: of the last 30 seconds.</summary>
    private double? Low()
    {
        if (_example is not null) return 97;
        if (_services.Frames.CurrentTarget is not { } game) return null;
        var times = _services.Capture.Since(PresentMonCapture.NowQpcMs() - 30_000).Where(f => f.ProcessId == game).Select(f => f.FrameTimeMs).ToList();
        return times.Count >= 100 ? FrameStats.Compute(times).Low1Fps : null;
    }

    internal void Refresh()
    {
        if (V(MetricRole.Fps) is > 0) _gameSeen = DateTime.UtcNow;
        bool game = DateTime.UtcNow - _gameSeen < GameStays;
        // Without a game two tiles would show nothing, and what this PC cannot measure never shows anything.
        var wanted = _tiles.Where(t => t.Needs == MetricRole.Fps ? game : Known(t.Needs)).ToList();
        if (!wanted.Select(t => t.Frame).SequenceEqual(_grid.Children.Cast<Border>()))
        {
            _grid.Children.Clear();
            foreach (var t in wanted) _grid.Children.Add(t.Frame);
            Fit(_grid.ActualWidth, _grid.ActualHeight);
        }
        foreach (var t in wanted)
        {
            double? v = t.Value() is { } x && double.IsFinite(x) ? x : null;
            string text = v is { } n ? n.ToString(t.Format, Infrastructure.Loc.Instance.Localizer.Culture) + (t.Unit.Length > 0 ? "\u00A0" + t.Unit : "") : "—";
            if (t.Text.Text != text) t.Text.Text = text;
            t.Bar.Width = v is { } y ? Math.Clamp(y / t.Max(), 0, 1) * ((Grid)t.Bar.Parent).ActualWidth : 0;
            if (t.Unit == "°C") t.Bar.Background = v >= 90 ? Red : v >= 75 ? Orange : Blue;
        }
    }

    /// <summary>Made-up values, for design checks. Some PCs tell no power and no clock.</summary>
    internal void ShowExample(bool game, bool poor)
    {
        _example = new()
        {
            [MetricRole.CpuLoadTotal] = 47, [MetricRole.CpuTemperature] = 78, [MetricRole.CpuFrequency] = 4850, [MetricRole.GpuLoad] = 98, [MetricRole.GpuTemperature] = 71, [MetricRole.GpuPower] = 243,
            [MetricRole.GpuMemoryUsed] = 11_400, [MetricRole.GpuMemoryTotal] = 16_384, [MetricRole.RamUsed] = 19_000, [MetricRole.RamTotal] = 32_000,
        };
        if (game) _example[MetricRole.Fps] = 144;
        if (poor) foreach (var r in new[] { MetricRole.CpuFrequency, MetricRole.GpuPower, MetricRole.CpuTemperature }) _example.Remove(r);
        Refresh();
    }

    private const uint NoZOrder = 4, NoActivate = 0x10;
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr area, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr parameter);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
