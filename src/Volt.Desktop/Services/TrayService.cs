using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Forms = System.Windows.Forms;

namespace Volt.Desktop.Services;

/// <summary>
/// Notification-area icon: shows the CPU temperature (or load) as a number, a tooltip with key values, a menu for
/// recording, and balloon alerts for high temperatures and hardware errors.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly AppServices _services;
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripMenuItem _recordItem, _markerItem, _saveItem, _lastItem, _silenceItem;
    private readonly Forms.ToolStripSeparator _lastLine;
    private readonly FanWatch _fans = new();
    /// <summary>The last warning, for the menu; and what a click on the notification that is shown leads to.</summary>
    private Warning? _last, _shown;
    private IntPtr _iconHandle;
    private string _lastText = "";
    private DateTime _lastEventCheck = DateTime.UtcNow;
    private readonly Volt.Windows.Crashes.MemoryWatch _memory = new();
    /// <summary>NaN until it is known: without the answer every busy PC would raise an alarm.</summary>
    private double _growth = double.NaN;
    private DateTime _growthAsked, _spaceAsked;
    private readonly Volt.Windows.Space.SpaceWatch _space = new();
    private readonly Dictionary<CustomAlert, int> _alertRuns = [];

    /// <summary>Copies started by the benches in tools/dev must not bother whoever works at the PC: no icon, no notifications.</summary>
    private static readonly bool Quiet = Environment.GetEnvironmentVariable("VOLT_START_MINIMIZED") == "1";

    public TrayService(AppServices services, Action open, Action toggleRecording, Action addMarker, Action saveLast, Action exit, Action<Warning> show)
    {
        _services = services;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(new Forms.ToolStripMenuItem("Volt", null, (_, _) => open()) { Font = new Font(Forms.Control.DefaultFont, System.Drawing.FontStyle.Bold) });
        menu.Items.Add(new Forms.ToolStripSeparator());
        _recordItem = new Forms.ToolStripMenuItem("", null, (_, _) => toggleRecording());
        _markerItem = new Forms.ToolStripMenuItem("", null, (_, _) => addMarker());
        _saveItem = new Forms.ToolStripMenuItem("", null, (_, _) => saveLast());
        menu.Items.Add(_recordItem);
        menu.Items.Add(_markerItem);
        menu.Items.Add(_saveItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        _lastItem = new Forms.ToolStripMenuItem("", null, (_, _) => { if (_last is { } w) show(w); });
        _silenceItem = new Forms.ToolStripMenuItem("", null, (_, _) => Silence());
        _lastLine = new Forms.ToolStripSeparator();
        menu.Items.AddRange([_lastItem, _silenceItem, _lastLine]);
        var exitItem = new Forms.ToolStripMenuItem("", null, (_, _) => exit()) { Tag = "tray.exit" };
        menu.Items.Add(exitItem);
        menu.Opening += (_, _) => RefreshMenu(exitItem);

        _icon = new Forms.NotifyIcon { ContextMenuStrip = menu, Text = "Volt", Visible = services.Settings.TrayIcon && !Quiet };
        _icon.Icon = LoadAppIcon();
        _icon.DoubleClick += (_, _) => open();
        _icon.BalloonTipClicked += (_, _) => { if (_shown is { } w) show(w); else open(); };
    }

    public bool Visible { get => _icon.Visible; set => _icon.Visible = value && !Quiet; }

    private static Icon LoadAppIcon()
    {
        var stream = System.Windows.Application.GetResourceStream(new Uri("/Volt;component/Assets/volt.ico", UriKind.Relative))?.Stream;
        return stream is null ? SystemIcons.Application : new Icon(stream, 32, 32);
    }

    private void RefreshMenu(Forms.ToolStripMenuItem exit)
    {
        bool recording = _services.Recorder.IsRecording;
        _recordItem.Text = Infrastructure.Loc.T(recording ? "record.stop" : "record.start");
        _markerItem.Text = Infrastructure.Loc.T("record.marker") + "  (Ctrl+Alt+M)";
        _markerItem.Enabled = recording;
        _saveItem.Text = Infrastructure.Loc.F("tray.saveLast", 5);
        _saveItem.Visible = _services.Settings.BackgroundRecording;
        exit.Text = Infrastructure.Loc.T("tray.exit");
        _lastItem.Visible = _silenceItem.Visible = _lastLine.Visible = _last is not null;
        if (_last is null) return;
        // "&" would underline a letter of the name of a drive.
        _lastItem.Text = Infrastructure.Loc.F("tray.lastWarning", _last.Name).Replace("&", "&&");
        _silenceItem.Text = Infrastructure.Loc.T(!_last.Serious ? "tray.silence" : _last.Level > 0 ? "tray.silence.drive" : "tray.silence.week");
    }

    private void Silence()
    {
        if (_last is not { } w) return;
        _services.Settings.SilencedAlerts[w.Key] = w.Silence(DateTime.UtcNow);
        _services.Settings.Save();
        _last = null;
        Notify(Infrastructure.Loc.F(w.Serious ? "tray.silenced.week" : "tray.silenced", w.Name));
    }

    /// <summary>Called once a second on the UI thread.</summary>
    public void Tick()
    {
        if (!_services.Hub.IsOpen) return;
        var metrics = _services.Hub.Metrics;
        var live = _services.Hub.Live.Snapshot();
        string? card = Volt.Core.Analysis.MainGpu.Now(metrics, k => k < live.Length && live[k].Status == SampleStatus.Ok ? live[k].Value : null);
        double? Value(MetricRole role)
        {
            for (int i = 0; i < metrics.Count && i < live.Length; i++)
                if (metrics[i].Role == role && (card is null || !Volt.Core.Analysis.MainGpu.IsGpuRole(role) || metrics[i].DeviceKey == card) && live[i].Status == SampleStatus.Ok) return live[i].Value;
            return null;
        }
        double? cpuTemp = Value(MetricRole.CpuTemperature), cpuLoad = Value(MetricRole.CpuLoadTotal);
        double? gpuTemp = Value(MetricRole.GpuHotspot) ?? Value(MetricRole.GpuTemperature), gpuLoad = Value(MetricRole.GpuLoad);

        if (_icon.Visible)
        {
            string text = cpuTemp is { } t ? $"{t:0}" : cpuLoad is { } l ? $"{l:0}" : "";
            if (text != _lastText) { SetIconText(text, cpuTemp is not null); _lastText = text; }
            string tip = "Volt";
            if (cpuLoad is { } cl) tip += $"\nCPU {cl:0}%" + (cpuTemp is { } ct ? $" {ct:0}°C" : "");
            if (gpuLoad is { } gl) tip += $"\nGPU {gl:0}%" + (gpuTemp is { } gt ? $" {gt:0}°C" : "");
            if (_services.Recorder.IsRecording) tip += "\n● REC " + Core.Localization.ValueFormatter.Duration(_services.Recorder.ElapsedMs);
            _icon.Text = tip.Length > 127 ? tip[..127] : tip;
        }

        if (!_services.Settings.Alerts) { _services.MemoryLow = false; return; }
        CheckCustomAlerts(metrics, live);
        if (Value(MetricRole.CommitUsed) is { } promised && Value(MetricRole.CommitLimit) is { } limit) WatchMemory(promised, limit);
        WatchSpace();
        var now = DateTime.UtcNow;
        var limits = _services.Settings.UsesOwnLimits ? _services.Limits : TemperatureLimits.Unknown;
        var cpu = AlertPolicy.TooHot(cpuTemp, limits.Cpu, _services.Settings.AlertCpuTemperature);
        bool AtLimit(string key, bool hit)
        {
            if (!_policy.AtLimit(key, hit, now, _services.Settings.LimitsTold)) return false;
            _services.Settings.Save();
            return true;
        }
        if (limits.Cpu is not null ? AtLimit("cpu", cpu.Hit) : _policy.Lasts("cpu", cpu.Hit, now, cpu.Lasting))
            Show(new("cpu", limits.Cpu is { } own ? Infrastructure.Loc.F("alert.cpuLimit", cpuTemp!.Value.ToString("0"), own.ToString("0")) : Infrastructure.Loc.F("alert.cpuTemp", cpuTemp!.Value.ToString("0"))));
        // The limit of the driver is that of the ordinary temperature, the one from the settings that of the hottest point.
        double? core = Value(MetricRole.GpuTemperature), coreLimit = card is not null && limits.Cards.TryGetValue(card, out double told) ? told : null;
        var chip = AlertPolicy.TooHot(core, coreLimit, double.PositiveInfinity);
        if (AtLimit("gpu:own", chip.Hit)) Show(new("gpu", Infrastructure.Loc.F("alert.gpuLimit", core!.Value.ToString("0"), coreLimit!.Value.ToString("0"))));
        else if (_policy.Lasts("gpu", gpuTemp >= _services.Settings.AlertGpuTemperature && !chip.Hit, now)) Show(new("gpu", Infrastructure.Loc.F("alert.gpuTemp", gpuTemp!.Value.ToString("0"))));
        WatchFans(metrics, live, cpuTemp, now);
        for (int i = 0; i < metrics.Count && i < live.Length; i++)
            if (metrics[i].Role == MetricRole.DiskHealth && live[i].Status == SampleStatus.Ok && live[i].Value >= 1 && _policy.Now($"disk:{metrics[i].DeviceKey}:{live[i].Value:0}", TimeSpan.FromDays(1), now))
                Show(DiskWarning(metrics[i].DeviceKey, DeviceName(metrics[i].DeviceKey), (int)live[i].Value));

        if (_services.Settings.AlertHardwareErrors && (DateTime.UtcNow - _lastEventCheck).TotalSeconds >= 60)
        {
            var from = _lastEventCheck;
            _lastEventCheck = DateTime.UtcNow;
            _ = Task.Run(() =>
            {
                long a = new DateTimeOffset(from).ToUnixTimeMilliseconds(), b = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var news = AlertPolicy.Of(Volt.Windows.Inventory.SystemEventCollector.Collect([a, b], [0, b - a]));
                if (news.Count == 0) return;
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    foreach (var n in news) if (_policy.Now(n.Key, AlertPolicy.EventsApart(n.Rule), DateTime.UtcNow)) Show(new(n.Key, n.Text, n.Subject));
                });
            });
        }
    }

    private string DeviceName(string key) => _services.Hub.Devices.FirstOrDefault(d => d.Key == key)?.Name ?? "";
    internal static Warning DiskWarning(string device, string name, int state) => new("disk:" + device, Infrastructure.Loc.F(state >= DiskHealthValue.Critical ? "alert.disk.critical" : "alert.disk", name), name, state);

    private void WatchFans(IReadOnlyList<MetricInfo> metrics, LiveValue[] live, double? cpuTemp, DateTime now)
    {
        var readings = new List<FanReading>();
        for (int i = 0; i < metrics.Count && i < live.Length; i++)
        {
            if (metrics[i].Kind != MetricKind.FanSpeed) continue;
            double? heat = cpuTemp, limit = _services.Limits.Cpu;
            bool ofCard = false;
            // A card cools itself: its fans have nothing to do with the processor.
            if (_services.Hub.Devices.FirstOrDefault(d => d.Key == metrics[i].DeviceKey)?.Kind == DeviceKind.Gpu)
            {
                (heat, ofCard) = (null, true);
                limit = _services.Limits.Cards.TryGetValue(metrics[i].DeviceKey, out double told) ? told : null;
                for (int k = 0; k < metrics.Count && k < live.Length; k++)
                    if (metrics[k].Role == MetricRole.GpuTemperature && metrics[k].DeviceKey == metrics[i].DeviceKey && live[k].Status == SampleStatus.Ok) heat = live[k].Value;
            }
            readings.Add(new(metrics[i].Key, metrics[i].DeviceKey, live[i].Status == SampleStatus.Ok ? live[i].Value : null, heat, ofCard, limit));
        }
        var stopped = _fans.Look(readings, now);
        _services.StoppedFans = [.. _fans.Standing.Select(k => metrics.FirstOrDefault(m => m.Key == k)).OfType<MetricInfo>().Select(m => ViewModels.SensorNames.Of(m, _services.Hub.Devices.FirstOrDefault(d => d.Key == m.DeviceKey)?.Kind ?? DeviceKind.Other))];
        foreach (string key in stopped)
        {
            var fan = metrics.First(m => m.Key == key);
            string name = ViewModels.SensorNames.Of(fan, _services.Hub.Devices.FirstOrDefault(d => d.Key == fan.DeviceKey)?.Kind ?? DeviceKind.Other);
            Show(new("fan:" + key, Infrastructure.Loc.F("alert.fan", name, readings.First(r => r.Key == key).Heat!.Value.ToString("0")), name));
        }
    }

    /// <summary>In a full-screen game Windows holds notifications back; there the overlay says it, if it is on.</summary>
    private void WatchMemory(double promised, double limit)
    {
        // How far the page file can grow costs a question to WMI; far from the limit nobody needs to know.
        if (promised > limit * 0.8 && DateTime.UtcNow - _growthAsked > TimeSpan.FromMinutes(1))
        {
            _growthAsked = DateTime.UtcNow;
            _ = Task.Run(() => Volatile.Write(ref _growth, Volt.Windows.Crashes.MemoryWatch.GrowthMB()));
        }
        double growth = Volatile.Read(ref _growth);
        if (double.IsNaN(growth)) return;
        bool begins = _memory.Look(promised, limit, growth);
        _services.MemoryLow = _memory.Warning;
        if (!begins) return;
        _ = Task.Run(() =>
        {
            _ = GetWindowThreadProcessId(GetForegroundWindow(), out int front);
            var other = Volt.Windows.Crashes.MemoryWatch.LargestBesides(front);
            string text = Infrastructure.Loc.T("alert.memory") + (other is { GB: >= 1 } o ? " " + Infrastructure.Loc.F("alert.memory.close", ViewModels.FreezeReport.Friendly(o.Name), o.GB.ToString("0", Infrastructure.Loc.Instance.Localizer.Culture)) : "");
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Alert("memory", text));
        });
    }

    private void WatchSpace()
    {
        if (DateTime.UtcNow - _spaceAsked < TimeSpan.FromSeconds(30)) return;
        _spaceAsked = DateTime.UtcNow;
        _ = Task.Run(() =>
        {
            try
            {
                var drive = new System.IO.DriveInfo(Environment.SystemDirectory[..3]);
                long free = drive.AvailableFreeSpace;
                if (!_space.Look(free, drive.TotalSize)) return;
                var culture = Infrastructure.Loc.Instance.Localizer.Culture;
                string text = Infrastructure.Loc.F("alert.space", drive.Name.TrimEnd('\\'), (free / (double)(1L << 30)).ToString("0.0", culture)) + PageFileNote();
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Alert("space", text));
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { /* next time */ }
        });
    }

    /// <summary>" The page file has grown to 34 GB; most memory is used by python (16 GB)." or nothing.</summary>
    internal static string PageFileNote()
    {
        try
        {
            var state = Volt.Windows.Optimization.PageFile.Read();
            char system = Environment.SystemDirectory[0];
            double size = state.Usage.Where(u => u.Path.Length > 0 && char.ToUpperInvariant(u.Path[0]) == char.ToUpperInvariant(system)).Sum(u => (double)u.AllocatedMB);
            if (!Volt.Windows.Space.SpaceWatch.PageFileHasGrown(size, state.RamMB)) return "";
            var culture = Infrastructure.Loc.Instance.Localizer.Culture;
            string grown = (size / 1024).ToString("0", culture);
            return " " + (Volt.Windows.Crashes.MemoryWatch.LargestBesides(-1) is { GB: >= 4 } o
                ? Infrastructure.Loc.F("pagefile.grown.by", grown, ViewModels.FreezeReport.Friendly(o.Name), o.GB.ToString("0", culture)) : Infrastructure.Loc.F("pagefile.grown", grown));
        }
        catch (Exception) { return ""; }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);

    /// <summary>Counts consecutive polls in which the condition holds; a missing value resets the count.</summary>
    private void CheckCustomAlerts(IReadOnlyList<MetricInfo> metrics, LiveValue[] live)
    {
        foreach (var a in _services.Settings.CustomAlerts)
        {
            int i = -1;
            for (int k = 0; k < metrics.Count; k++) if (metrics[k].Key == a.MetricKey) { i = k; break; }
            string key = "custom:" + a.MetricKey + a.Above + a.Threshold;
            if (i < 0 || i >= live.Length || live[i].Status != SampleStatus.Ok) { _alertRuns[a] = 0; _policy.Lasts(key, false, DateTime.UtcNow); continue; }
            double v = live[i].Value;
            bool hit = a.Above ? v > a.Threshold : v < a.Threshold;
            int run = hit ? _alertRuns.GetValueOrDefault(a) + 1 : 0;
            _alertRuns[a] = run;
            // What simply stays so is told once and not every ten minutes.
            if (_policy.Lasts(key, run >= Math.Max(1, a.Seconds * 1000 / Math.Max(1, _services.Hub.PeriodMs)), DateTime.UtcNow, TimeSpan.Zero))
                Show(new(key, Infrastructure.Loc.F(a.Above ? "alert.custom.above" : "alert.custom.below",
                    Infrastructure.Loc.Said(a.Title), v.ToString("0.#", Infrastructure.Loc.Instance.Localizer.Culture), a.Threshold.ToString("0.#", Infrastructure.Loc.Instance.Localizer.Culture), Infrastructure.Loc.Unit(metrics[i].Unit)), a.Title));
        }
    }

    private readonly AlertPolicy _policy = new();
    private void Alert(string key, string text) { if (_policy.Now(key, AlertPolicy.Apart, DateTime.UtcNow)) Show(new(key, text)); }
    private void Show(Warning w)
    {
        if (!_icon.Visible || w.IsSilenced(_services.Settings.SilencedAlerts, DateTime.UtcNow)) return;
        // Its time is over, or it has become worse.
        if (_services.Settings.SilencedAlerts.Remove(w.Key)) _services.Settings.Save();
        _last = _shown = w;
        _icon.ShowBalloonTip(5000, "Volt", w.Text, Forms.ToolTipIcon.Warning);
    }

    public void Notify(string text) { _shown = null; if (_icon.Visible) _icon.ShowBalloonTip(4000, "Volt", text, Forms.ToolTipIcon.Info); }

    private void SetIconText(string text, bool isTemperature)
    {
        if (text.Length == 0) { _icon.Icon = LoadAppIcon(); return; }
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var back = isTemperature
                ? (double.TryParse(text, out double t) && t >= 85 ? Color.FromArgb(198, 40, 40) : t >= 70 ? Color.FromArgb(200, 120, 0) : Color.FromArgb(17, 94, 196))
                : Color.FromArgb(17, 94, 196);
            using (var brush = new SolidBrush(back)) g.FillRectangle(brush, 0, 0, 32, 32);
            float size = text.Length >= 3 ? 15 : 19;
            using var font = new Font("Segoe UI", size, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            var measured = g.MeasureString(text, font);
            g.DrawString(text, font, Brushes.White, (32 - measured.Width) / 2, (32 - measured.Height) / 2);
        }
        IntPtr handle = bmp.GetHicon();
        var old = _iconHandle;
        _icon.Icon = Icon.FromHandle(handle);
        _iconHandle = handle;
        if (old != IntPtr.Zero) DestroyIcon(old);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        if (_iconHandle != IntPtr.Zero) DestroyIcon(_iconHandle);
    }
}
