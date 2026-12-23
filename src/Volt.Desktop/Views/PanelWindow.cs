using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Services;

namespace Volt.Desktop.Views;

/// <summary>
/// "Second screen" panel: large tiles with the key values, for a spare monitor or a small screen inside the case.
/// Double-click toggles full screen on the monitor the window is on; Esc leaves full screen.
/// </summary>
public sealed class PanelWindow : Window
{
    private sealed record Tile(string Title, Func<double?> Value, string Format, string Unit, double Max, TextBlock Text, Border Bar);

    private readonly AppServices _services;
    private readonly List<Tile> _tiles = [];
    private readonly DispatcherTimer _timer;
    private bool _full;

    public PanelWindow(AppServices services)
    {
        _services = services;
        Title = "Volt — " + Infrastructure.Loc.T("panel.title");
        Width = 900;
        Height = 520;
        Background = new SolidColorBrush(Color.FromRgb(12, 13, 16));
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(10) };
        Content = grid;

        Add(grid, "CPU", () => V(MetricRole.CpuLoadTotal), "0", "%", 100);
        Add(grid, Infrastructure.Loc.T("panel.cpuTemp"), () => V(MetricRole.CpuTemperature), "0", "°C", 100);
        Add(grid, Infrastructure.Loc.T("panel.cpuClock"), () => V(MetricRole.CpuFrequency) / 1000, "0.00", "GHz", 6);
        Add(grid, "GPU", () => V(MetricRole.GpuLoad), "0", "%", 100);
        Add(grid, Infrastructure.Loc.T("panel.gpuTemp"), () => V(MetricRole.GpuTemperature), "0", "°C", 100);
        Add(grid, Infrastructure.Loc.T("panel.gpuPower"), () => V(MetricRole.GpuPower), "0", "W", 400);
        Add(grid, "RAM", () => V(MetricRole.RamUsed) is { } u && V(MetricRole.RamTotal) is { } t && t > 0 ? 100 * u / t : null, "0", "%", 100);
        Add(grid, "FPS", () => V(MetricRole.Fps), "0", "", 240);
        Add(grid, "VRAM", () => V(MetricRole.GpuMemoryUsed) / 1024, "0.0", "GB", Math.Max(1, (V(MetricRole.GpuMemoryTotal) ?? 8192) / 1024));

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { _timer.Start(); Refresh(); };
        Closed += (_, _) => _timer.Stop();
        MouseDoubleClick += (_, _) => ToggleFull();
        KeyDown += (_, e) => { if (e.Key == Key.Escape && _full) ToggleFull(); };
    }

    private void ToggleFull()
    {
        _full = !_full;
        WindowStyle = _full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = _full ? WindowState.Maximized : WindowState.Normal;
        Topmost = false;
    }

    private void Add(Panel grid, string title, Func<double?> value, string format, string unit, double max)
    {
        var text = new TextBlock { FontSize = 46, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Text = "—" };
        var bar = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromRgb(90, 160, 255)), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var track = new Grid { Height = 6, Margin = new Thickness(0, 8, 0, 0) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromRgb(40, 42, 50)) });
        track.Children.Add(bar);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new TextBlock { Text = title, FontSize = 16, Foreground = new SolidColorBrush(Color.FromRgb(160, 165, 180)) });
        stack.Children.Add(text);
        stack.Children.Add(track);
        grid.Children.Add(new Border
        {
            Margin = new Thickness(6), Padding = new Thickness(18, 10, 18, 14), CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromRgb(24, 26, 32)), Child = stack,
        });
        _tiles.Add(new Tile(title, value, format, unit, max, text, bar));
    }

    private double? V(MetricRole role)
    {
        var hub = _services.Hub;
        if (!hub.IsOpen) return null;
        var live = hub.Live.Snapshot();
        string? card = Volt.Core.Analysis.MainGpu.Now(hub.Metrics, k => k < live.Length && live[k].Status == SampleStatus.Ok ? live[k].Value : null);
        for (int i = 0; i < hub.Metrics.Count && i < live.Length; i++)
            if (hub.Metrics[i].Role == role && (card is null || !Volt.Core.Analysis.MainGpu.IsGpuRole(role) || hub.Metrics[i].DeviceKey == card) && live[i].Status == SampleStatus.Ok) return live[i].Value;
        return null;
    }

    private void Refresh()
    {
        foreach (var t in _tiles)
        {
            double? v = null;
            try { v = t.Value(); } catch (Exception) { }
            t.Text.Text = v is { } x && double.IsFinite(x) ? x.ToString(t.Format, Infrastructure.Loc.Instance.Localizer.Culture) + (t.Unit.Length > 0 ? " " + t.Unit : "") : "—";
            double width = (t.Bar.Parent as FrameworkElement)?.ActualWidth ?? 0;
            t.Bar.Width = v is { } y && double.IsFinite(y) ? Math.Clamp(y / t.Max, 0, 1) * width : 0;
            if (t.Unit == "°C" && v is { } temp)
                t.Bar.Background = new SolidColorBrush(temp >= 90 ? Color.FromRgb(230, 70, 60) : temp >= 75 ? Color.FromRgb(240, 160, 40) : Color.FromRgb(90, 160, 255));
        }
    }
}
