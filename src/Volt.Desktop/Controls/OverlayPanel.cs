using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.Views;
using Volt.Windows.Frames;

namespace Volt.Desktop.Controls;

/// <summary>
/// The content of the overlay. The window over the game and the preview on the settings page are the same control, so
/// the preview cannot differ from what appears in the game. Without a running game the preview uses sample frames.
/// </summary>
public sealed class OverlayPanel : Border
{
    private static readonly Brush Text = Frozen(255, 255, 255), Dim = Frozen(170, 180, 200), High = Frozen(255, 196, 92), TooHigh = Frozen(255, 110, 100);
    private static readonly Dictionary<string, Brush> GroupBrushes = new()
    {
        ["frames"] = Frozen(140, 235, 160), ["cpu"] = Frozen(120, 180, 255), ["gpu"] = Frozen(255, 150, 135), ["memory"] = Frozen(200, 165, 255), ["sensors"] = Frozen(130, 220, 230), ["other"] = Dim,
    };
    private readonly AppServices _services;
    private readonly bool _preview;
    private readonly OutlinedText _text = new() { Margin = new Thickness(10, 6, 10, 6) };
    private double _enlarged = 1;
    private readonly FrameGraph _graph = new() { Width = 220, Height = 44, Margin = new Thickness(10, 0, 10, 8), HorizontalAlignment = HorizontalAlignment.Left };
    /// <summary>
    /// Every new picture of the overlay makes Windows put the screen together anew, and that costs the game a frame: on a server without a
    /// graphics card 8 ms instead of 2. The values change once a second, and the graph needs no more than this.
    /// </summary>
    internal const int EveryMs = 500;
    private readonly DispatcherTimer _timer = new();
    private double _low = double.NaN;
    private DateTime _lowAt;

    public OverlayPanel(AppServices services, bool preview)
    {
        _services = services;
        _preview = preview;
        CornerRadius = new CornerRadius(6);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Child = new StackPanel { Children = { _text, _graph } };
        _timer.Interval = TimeSpan.FromMilliseconds(preview ? 250 : EveryMs);
        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { Apply(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

    private IReadOnlyCollection<string> Items => _services.Settings.OverlayItems ?? (IReadOnlyCollection<string>)OverlayLayout.Standard;

    /// <summary>For monitors with more pixels; counts unless the user wants one size everywhere.</summary>
    public void Enlarge(double factor)
    {
        if (Math.Abs(factor - _enlarged) < 0.01) return;
        _enlarged = factor;
        Apply();
    }

    /// <summary>The preview lies on a page that grows with the text size of Windows, and the overlay does not.</summary>
    public void OnPage(double enlarged)
    {
        if (Math.Abs(enlarged - _page) < 0.01) return;
        _page = enlarged;
        Apply();
    }
    private double _page = 1;

    internal static double ScaleOf(double chosen, bool grows, double monitor, double page) => Math.Clamp(chosen, 0.6, 2.5) * (grows ? monitor : 1) / page;

    /// <summary>Takes over size, background and the chosen items.</summary>
    public void Apply()
    {
        var s = _services.Settings;
        double scale = ScaleOf(s.OverlayScale, s.OverlayGrows, _enlarged, _page);
        _graph.Shaded = s.OverlayOpacity < 0.5;
        Background = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(s.OverlayOpacity * 255, 0, 255), 0, 0, 0));
        LayoutTransform = new ScaleTransform(scale, scale);
        _graph.Visibility = Items.Contains("graph") ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    private void Refresh()
    {
        var hub = _services.Hub;
        if (!hub.IsOpen) return;
        var metrics = hub.Metrics;
        var live = hub.Live.Snapshot();
        string? card = Volt.Core.Analysis.MainGpu.Now(metrics, k => k < live.Length && live[k].Status == SampleStatus.Ok ? live[k].Value : null);
        double now = PresentMonCapture.NowQpcMs();
        int? game = _services.Frames.CurrentTarget;
        double? Role(MetricRole role)
        {
            for (int i = 0; i < metrics.Count && i < live.Length; i++)
                if (metrics[i].Role == role && (card is null || !Volt.Core.Analysis.MainGpu.IsGpuRole(role) || metrics[i].DeviceKey == card) && live[i].Status == SampleStatus.Ok) return live[i].Value;
            return null;
        }
        double? GpuFan()
        {
            for (int i = 0; i < metrics.Count && i < live.Length; i++)
                if (metrics[i].Role == MetricRole.FanSpeed && live[i].Status == SampleStatus.Ok && (card is null || metrics[i].DeviceKey == card) && hub.Devices.FirstOrDefault(d => d.Key == metrics[i].DeviceKey)?.Kind == DeviceKind.Gpu) return live[i].Value;
            return null;
        }
        bool sample = _preview && Role(MetricRole.Fps) is null;
        if (Items.Contains("graph"))
        {
            _graph.Frames = sample ? Sample(now) : game is { } pid ? _services.Capture.Since(now - 4000).Where(f => f.ProcessId == pid).Select(f => f.FrameTimeMs).ToArray() : [];
            _graph.Visibility = _graph.Frames.Length > 1 ? Visibility.Visible : Visibility.Collapsed; // without a game its place would be an empty box
        }
        if (Items.Contains("low1") && !sample && game is { } target && DateTime.UtcNow - _lowAt > TimeSpan.FromSeconds(1))
        {
            _lowAt = DateTime.UtcNow;
            var times = _services.Capture.Since(now - 30_000).Where(f => f.ProcessId == target).Select(f => f.FrameTimeMs).ToList();
            _low = times.Count >= 100 ? FrameStats.Compute(times).Low1Fps : double.NaN;
        }

        var culture = Loc.Instance.Localizer.Culture;
        bool colours = _services.Settings.OverlayColors;
        string N(double v, string format, int width) => v.ToString(format, culture).PadLeft(width);
        OverlayValue? Show(double? v, string format, int width, string unit, double high = double.PositiveInfinity, double tooHigh = double.PositiveInfinity) =>
            v is not { } x || !double.IsFinite(x) ? null : new(N(x, format, width) + unit, !colours ? 0 : x >= tooHigh ? 2 : x >= high ? 1 : 0);
        double? Frames(MetricRole role, double example) => sample ? example : Role(role);

        OverlayValue? Value(string item) => item switch
        {
            "fps" => Show(Frames(MetricRole.Fps, 92), "0", 3, " FPS"),
            "frametime" => Show(Frames(MetricRole.FrameTime, 10.9), "0.0", 5, Loc.T("overlay.unit.ms")),
            "framemax" => Show(Frames(MetricRole.FrameTimeMax, 18), "0", 3, Loc.T("overlay.unit.ms")) is { } m ? m with { Text = "max " + m.Text } : null,
            "low1" => Show(sample ? 71 : _low, "0", 3, "") is { } l ? l with { Text = "1% " + l.Text } : null,
            "latency" => Show(sample ? 24 : Metric("frames/latency"), "0", 3, Loc.T("overlay.unit.ms")) is { } d ? d with { Text = "↔ " + d.Text } : null,
            "game" => (sample ? Loc.T("overlay.sampleGame") : _services.Frames.CurrentTargetName) is { Length: > 0 } n ? new OverlayValue(n.Length > 28 ? n[..27] + "…" : n) : null,
            "cpu.load" => Show(Role(MetricRole.CpuLoadTotal), "0", 3, "%"),
            "cpu.temp" => Show(Role(MetricRole.CpuTemperature), "0", 3, "°C", 80, 90),
            "cpu.clock" => Show(Role(MetricRole.CpuFrequency) / 1000, "0.00", 4, Loc.T("overlay.unit.ghz")),
            "cpu.power" => Show(Role(MetricRole.CpuPower), "0", 3, Loc.T("overlay.unit.w")),
            "gpu.load" => Show(Role(MetricRole.GpuLoad), "0", 3, "%"),
            "gpu.temp" => Show(Role(MetricRole.GpuTemperature), "0", 3, "°C", 80, 90),
            "gpu.hotspot" => Show(Role(MetricRole.GpuHotspot), "0", 3, "°C", 95, 105) is { } h ? h with { Text = "◆" + h.Text } : null,
            "gpu.clock" => Show(Role(MetricRole.GpuFrequency), "0", 4, Loc.T("overlay.unit.mhz")),
            "gpu.power" => Show(Role(MetricRole.GpuPower), "0", 3, Loc.T("overlay.unit.w")),
            "gpu.fan" => Show(GpuFan(), "0", 4, Loc.T("overlay.unit.rpm")),
            "ram" => Memory("RAM", Role(MetricRole.RamUsed), Role(MetricRole.RamTotal)),
            "vram" => Memory("VRAM", Role(MetricRole.GpuMemoryUsed), Role(MetricRole.GpuMemoryTotal)),
            "time" => new(DateTime.Now.ToString("t", culture)),
            "rec" => _services.Recorder.IsRecording ? new("● " + ValueFormatter.Duration(_services.Recorder.ElapsedMs), 2) : _preview ? new("● 12:34", 2) : null,
            _ when item.StartsWith(OverlayLayout.Sensor, StringComparison.Ordinal) => Find(item) is { } i && i < live.Length && live[i].Status == SampleStatus.Ok ? new(ValueFormatter.WithUnit(live[i].Value, metrics[i], culture)) : null,
            _ => null,
        };
        OverlayValue? Memory(string name, double? used, double? total) => used is not { } u ? null
            : new($"{name} {N(u / 1024, "0.0", 4)}{Loc.T("overlay.unit.gb")}", colours && total > 0 ? u / total >= 0.97 ? 2 : u / total >= 0.9 ? 1 : 0 : 0);
        double? Metric(string key) { int i = metrics.ToList().FindIndex(m => m.Key == key); return i >= 0 && i < live.Length && live[i].Status == SampleStatus.Ok ? live[i].Value : null; }
        int? Find(string item) { int i = metrics.ToList().FindIndex(m => m.Key == item[OverlayLayout.Sensor.Length..]); return i < 0 ? null : i; }
        string Label(string key) => key switch
        {
            "cpu" => "CPU", "gpu" => "GPU", "frames" or "memory" or "other" => "",
            _ => Find(key) is { } i ? Short(metrics[i].Name) : "",
        };

        var lines = OverlayLayout.Build(Items, _services.Settings.OverlayOrder, Value, Label);
        if (!_preview && !_services.Capture.Running && Items.Contains("fps")) lines.Insert(0, new("other", "", [new(Loc.T("overlay.noFrames"))]));
        if (_services.Run.Running) lines.Insert(0, new("other", "", [new("◉ " + Loc.F("testrun.overlay", ValueFormatter.Duration((long)_services.Run.Elapsed(now))), 1)]));
        else if (_services.RunResult is { Text.Length: > 0 } result && result.UntilUtc > DateTime.UtcNow) lines.Insert(0, new("other", "", [new(_services.Settings.OverlayOneLine ? result.Text.Replace('\n', ' ') : result.Text)]));
        if (_services.Notice is { Text.Length: > 0 } notice && notice.UntilUtc > DateTime.UtcNow) lines.Insert(0, new("other", "", [new(notice.Text, 2)]));
        if (_services.MemoryLow) lines.Insert(0, new("other", "", [new(Loc.T("overlay.memoryLow"), 2)]));
        bool oneLine = _services.Settings.OverlayOneLine;
        var parts = new List<(string Text, Brush Brush)>();
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (i > 0) parts.Add((oneLine ? "  │  " : "\n", Dim));
            var brush = colours ? GroupBrushes.GetValueOrDefault(line.Group, Dim) : Dim;
            if (line.Label.Length > 0) parts.Add((line.Label + " ", brush));
            for (int k = 0; k < line.Values.Count; k++)
                parts.Add(((k > 0 ? "  " : "") + line.Values[k].Text, line.Values[k].Level switch { 2 => TooHigh, 1 => High, _ => line.Group == "game" ? Dim : line.Group == "frames" && k == 0 && colours ? brush : Text }));
        }
        _text.Show(parts);
        _text.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Without anything to show there must be no empty dark box over the game.
        Visibility = lines.Count > 0 || Items.Contains("graph") && _graph.Frames.Length > 1 ? Visibility.Visible : Visibility.Hidden;
    }

    private static string Short(string name) => name.Length > 22 ? name[..21] + "…" : name;

    private static double[] Sample(double now)
    {
        int shift = (int)(now / 40);
        return Enumerable.Range(0, 200).Select(i => i + shift).Select(i => i % 173 == 0 ? 46 : 10.5 + Math.Sin(i * 0.7) * 1.2 + Math.Sin(i * 0.13) * 1.5).ToArray();
    }
}
