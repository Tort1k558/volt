using System.Collections.ObjectModel;
using Volt.Bench;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Gpu;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

/// <summary>One finding of the weak-link search: level symbol, text and the page that helps.</summary>
public sealed record WeakLink(string Symbol, string Title, string Detail)
{
    public string Kind => Symbol switch { "⚠" => "warn", "✓" => "ok", _ => "info" };
    public string KindText => Loc.T(Kind switch { "warn" => "oc.kind.warn", "ok" => "oc.kind.ok", _ => "oc.kind.info" });
    public string Glyph => Kind switch { "warn" => "\uE7BA", "ok" => "\uE73E", _ => "\uE946" };
    public bool StartExpanded => Kind == "warn";
}

public sealed record ModuleRow(string Slot, string Name, string Speed, string Note, bool Warn);

/// <summary>
/// Overclocking assistant: finds the weak link of the PC (memory speed and kits, recordings that show what limits the
/// frame rate), tests RAM like MemTest inside Windows and tunes AMD graphics cards through the driver's own ADLX.
/// </summary>
public sealed class OverclockViewModel : PageViewModel
{
    private bool _loaded, _gpuBusy;
    private string _gpuStatus = "", _bottleneckText = "", _memStatus = "";
    private AmdTuningState? _gpu;
    private int _power, _maxClock, _voltage, _vram;
    private MemoryTest? _memTest;
    private int _memPasses = 4;
    private double _memShare = 0.8;

    public OverclockViewModel(MainViewModel main) : base(main)
    {
        Tune = new GpuTunePanel(this);
        RefreshCommand = new RelayCommand(() => _ = LoadAsync(), () => !Tune.Running);
        ApplyGpuCommand = new RelayCommand(() => _ = ApplyGpuAsync(), () => _gpu is not null && !_gpuBusy && !Tune.Running && Services.Elevated);
        ResetGpuCommand = new RelayCommand(() => _ = ResetGpuAsync(), () => _gpu is not null && !_gpuBusy && !Tune.Running && Services.Elevated);
        UndervoltPresetCommand = new RelayCommand(() => Preset("undervolt"), () => _gpu is not null);
        PerformancePresetCommand = new RelayCommand(() => Preset("performance"), () => _gpu is not null);
        StressGpuCommand = new RelayCommand(() => Main.Navigate(Main.Stress));
        StartMemCommand = new RelayCommand(StartMemTest, () => _memTest is null);
        StopMemCommand = new RelayCommand(() => _memTest?.Stop(), () => _memTest is not null);
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand ApplyGpuCommand { get; }
    public RelayCommand ResetGpuCommand { get; }
    public RelayCommand UndervoltPresetCommand { get; }
    public RelayCommand PerformancePresetCommand { get; }
    public RelayCommand StressGpuCommand { get; }
    public RelayCommand StartMemCommand { get; }
    public RelayCommand StopMemCommand { get; }

    public ObservableCollection<WeakLink> WeakLinks { get; } = [];
    public ObservableCollection<ModuleRow> Modules { get; } = [];
    public string BottleneckText { get => _bottleneckText; private set => Set(ref _bottleneckText, value); }
    public ObservableCollection<Volt.Desktop.Controls.ShareSegment> Limiters { get; } = [];
    public bool HasLimiters => Limiters.Count > 0;

    public GpuTunePanel Tune { get; }
    private int _selectedTab;
    public int SelectedTab { get => _selectedTab; set => Set(ref _selectedTab, value); }
    public void Shutdown() => Tune.Shutdown();

    // ---- Graphics card ----
    public bool HasGpuTuning => _gpu is not null;
    public bool NeedsAdmin => !Services.Elevated;
    public string GpuStatus { get => _gpuStatus; private set => Set(ref _gpuStatus, value); }
    public string GpuTitle => _gpu is null ? "" : Loc.F("oc.gpu.title", _gpu.GpuName, Loc.T(_gpu.AtFactory ? "oc.gpu.factory" : "oc.gpu.tuned"));
    public TuningRange PowerRange => _gpu?.PowerRange ?? default;
    public TuningRange ClockRange => _gpu?.MaxClockRange ?? default;
    public TuningRange VoltageRange => _gpu?.VoltageRange ?? default;
    public TuningRange VramRange => _gpu?.VramRange ?? default;
    public bool HasPower => _gpu?.PowerRange is not null;
    public bool HasClock => _gpu?.MaxClockRange is not null;
    public bool HasVoltage => _gpu?.VoltageRange is not null;
    public bool HasVram => _gpu?.VramRange is not null;
    public int Power { get => _power; set { if (Set(ref _power, value)) Raise(nameof(PowerText)); } }
    public int MaxClock { get => _maxClock; set { if (Set(ref _maxClock, value)) Raise(nameof(ClockText)); } }
    public int Voltage { get => _voltage; set { if (Set(ref _voltage, value)) Raise(nameof(VoltageText)); } }
    public int Vram { get => _vram; set { if (Set(ref _vram, value)) Raise(nameof(VramText)); } }
    public string PowerText => $"{Power:+0;−0;0} %" + Was(_gpu?.PowerLimit, Power);
    public string ClockText => $"{MaxClock} MHz" + Was(_gpu?.MaxClock, MaxClock);
    public string VoltageText => $"{Voltage} mV" + Was(_gpu?.Voltage, Voltage);
    public string VramText => $"{Vram} MHz" + Was(_gpu?.VramClock, Vram);
    private static string Was(int? current, int value) => current is { } c && c != value ? $"  ({Loc.F("oc.was", c)})" : "";

    // ---- Memory test ----
    public int MemPasses { get => _memPasses; set => Set(ref _memPasses, Math.Clamp(value, 1, 100)); }
    public double MemShare { get => _memShare; set { if (Set(ref _memShare, Math.Clamp(value, 0.1, 0.9))) Raise(nameof(MemShareText)); } }
    public string MemShareText => Loc.F("oc.mem.share", (int)Math.Round(MemShare * 100));
    public string MemStatus { get => _memStatus; private set => Set(ref _memStatus, value); }
    public bool MemRunning => _memTest is not null;
    public double MemProgress { get; private set; }
    public ObservableCollection<string> MemErrors { get; } = [];

    public override void OnShown()
    {
        if (!_loaded) _ = LoadAsync();
    }

    public override void OnTick()
    {
        if (_memTest is null) return;
        var s = _memTest.Status();
        MemProgress = s.Progress * 100;
        Raise(nameof(MemProgress));
        MemStatus = Loc.F("oc.mem.running", s.Pass, MemPasses, Loc.T("oc.mem.test." + s.Test), ValueFormatter.Bytes(s.TestedBytes, Culture), s.Errors, s.Elapsed.ToString(@"h\:mm\:ss"));
    }

    private static System.Globalization.CultureInfo Culture => Loc.Instance.Localizer.Culture;

    public async Task LoadAsync()
    {
        _loaded = true;
        var modules = await Task.Run(MemoryModules.Read);
        Modules.Clear();
        foreach (var m in modules)
        {
            string note = m.RatedMts is null ? Loc.T("oc.mem.unknownRating")
                : m.AboveRating ? Loc.F("oc.mem.above", m.RatedMts)
                : m.BelowRating ? Loc.F("oc.mem.below", m.RatedMts)
                : Loc.F("oc.mem.atRating", m.RatedMts);
            Modules.Add(new ModuleRow(m.Slot, $"{m.Manufacturer} {m.PartNumber} · {ValueFormatter.Bytes(m.CapacityBytes, Culture)} DDR{m.DdrGeneration}",
                $"{m.ConfiguredMts} MT/s", note, m.AboveRating || m.BelowRating));
        }

        // GPU tuning through ADLX (AMD only for now).
        _gpu = await Task.Run(() => { try { return AmdTuning.Shared?.Read(); } catch (Exception) { return null; } });
        if (_gpu is not null) TakeCurrent();
        GpuStatus = _gpu is null ? Loc.T("oc.gpu.unavailable") : "";
        foreach (string p in new[] { nameof(HasGpuTuning), nameof(GpuTitle), nameof(PowerRange), nameof(ClockRange), nameof(VoltageRange), nameof(VramRange),
                     nameof(HasPower), nameof(HasClock), nameof(HasVoltage), nameof(HasVram), nameof(NeedsAdmin) })
            Raise(p);

        Tune.OnOwnerLoaded();

        // What limits games: the latest recordings with frames.
        var (bottleneck, game) = await Task.Run(() =>
        {
            foreach (var s in Services.Database.ListFrameSessions().Take(5))
            {
                if (Services.Database.LoadSession(s.Id) is not { } data) continue;
                var r = BottleneckAnalyzer.Analyze(data);
                if (r.Seconds >= 60) return (r, s.App.Length > 0 ? s.App : s.Name);
            }
            return ((BottleneckResult?)null, "");
        });
        BottleneckText = bottleneck is null ? Loc.T("oc.weak.noGame") : Loc.F("oc.weak.gameShort", game);
        Limiters.Clear();
        if (bottleneck is not null)
            foreach (var kv in bottleneck.Shares.Where(kv => kv.Value >= 0.01).OrderByDescending(kv => kv.Value))
                Limiters.Add(new(Loc.T("oc.limiter." + kv.Key), kv.Value, kv.Key switch
                {
                    Limiter.Gpu => "Line1Brush", Limiter.Cpu => "Line0Brush", Limiter.CpuThread => "Line3Brush",
                    Limiter.VideoMemory => "WarningBrush", Limiter.SystemMemory => "CriticalBrush", _ => "MutedTextBrush",
                }));
        Raise(nameof(HasLimiters));

        BuildWeakLinks(modules, bottleneck);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private void BuildWeakLinks(List<MemoryModule> modules, BottleneckResult? bottleneck)
    {
        WeakLinks.Clear();
        var snapshot = Services.Snapshot();
        if (modules.Count > 1 && modules.Select(m => m.PartNumber).Distinct().Count() > 1)
            WeakLinks.Add(new("⚠", Loc.T("oc.weak.mixed.title"), Loc.T("oc.weak.mixed.detail")));
        foreach (var m in modules.Where(m => m.AboveRating))
            WeakLinks.Add(new("⚠", Loc.F("oc.weak.above.title", m.Slot, m.PartNumber, m.ConfiguredMts, m.RatedMts), Loc.T("oc.weak.above.detail")));
        if (modules.Any(m => m.BelowRating))
            WeakLinks.Add(new("⚠", Loc.T("oc.weak.xmp.title"), Loc.T("oc.weak.xmp.detail")));
        if (modules.Count == 1)
            WeakLinks.Add(new("⚠", Loc.T("oc.weak.single.title"), Loc.T("oc.weak.single.detail")));
        long ram = modules.Sum(m => m.CapacityBytes);
        if (ram > 0 && ram < 16L << 30)
            WeakLinks.Add(new("⚠", Loc.F("oc.weak.ram.title", ValueFormatter.Bytes(ram, Culture)), Loc.T("oc.weak.ram.detail")));
        if (bottleneck is not null)
        {
            string key = bottleneck.Main switch
            {
                Limiter.Gpu => "gpu", Limiter.Cpu or Limiter.CpuThread => "cpu", Limiter.VideoMemory => "vram", Limiter.SystemMemory => "ram", _ => "other",
            };
            WeakLinks.Add(new("ℹ", Loc.T($"oc.weak.limit.{key}.title"), Loc.T($"oc.weak.limit.{key}.detail")));
        }
        if (snapshot.Cpu.Name.Contains("Ryzen", StringComparison.OrdinalIgnoreCase))
            WeakLinks.Add(new("ℹ", Loc.T("oc.weak.cpu.ryzen.title"), Loc.T("oc.weak.cpu.ryzen.detail")));
        else if (snapshot.Cpu.Name.Contains("Intel", StringComparison.OrdinalIgnoreCase))
            WeakLinks.Add(new("ℹ", Loc.T("oc.weak.cpu.intel.title"), Loc.T("oc.weak.cpu.intel.detail")));
        if (WeakLinks.All(w => w.Symbol != "⚠"))
            WeakLinks.Insert(0, new("✓", Loc.T("oc.weak.none.title"), Loc.T("oc.weak.none.detail")));
    }

    private void TakeCurrent()
    {
        if (_gpu is null) return;
        Power = _gpu.PowerLimit ?? 0;
        MaxClock = _gpu.MaxClock ?? 0;
        Voltage = _gpu.Voltage ?? 0;
        Vram = _gpu.VramClock ?? 0;
    }

    /// <summary>
    /// Conservative starting points, not a tuned result: undervolt −50 mV at stock clock (cooler and quieter, usually the
    /// same performance), or performance: +max power, +3 % clock, +2 % VRAM. Both must be checked with the GPU stress test.
    /// </summary>
    private void Preset(string kind)
    {
        if (_gpu is null) return;
        TakeCurrent();
        if (kind == "undervolt")
        {
            if (_gpu.VoltageRange is { } v) Voltage = Math.Max(v.Min, (_gpu.Voltage ?? v.Max) - 50);
        }
        else
        {
            if (_gpu.PowerRange is { } p) Power = p.Max;
            if (_gpu.MaxClockRange is { } c && _gpu.MaxClock is { } mc) MaxClock = Math.Min(c.Max, (int)(mc * 1.03));
            if (_gpu.VramRange is { } r && _gpu.VramClock is { } vc) Vram = Math.Min(r.Max, (int)(vc * 1.02) / Math.Max(1, r.Step) * Math.Max(1, r.Step));
        }
        GpuStatus = Loc.T("oc.gpu.presetHint");
    }

    private async Task ApplyGpuAsync()
    {
        if (_gpu is null || !Confirm.Ask(Loc.T("oc.gpu.applyConfirm"))) return;
        _gpuBusy = true;
        try
        {
            var before = _gpu;
            await Task.Run(() =>
            {
                var a = AmdTuning.Shared ?? throw new InvalidOperationException(Loc.T("oc.gpu.unavailable"));
                if (before.PowerRange is not null && Power != before.PowerLimit) a.SetPowerLimit(Power);
                if (before.VoltageRange is not null && Voltage != before.Voltage) a.SetVoltage(Voltage);
                if (before.MaxClockRange is not null && MaxClock != before.MaxClock) a.SetMaxClock(MaxClock);
                if (before.VramRange is not null && Vram != before.VramClock) a.SetVramClock(Vram);
            });
            GpuStatus = Loc.T("oc.gpu.applied");
        }
        catch (Exception ex) { GpuStatus = Loc.F("oc.gpu.failed", ex.Message); }
        finally
        {
            _gpuBusy = false;
            await ReloadGpuAsync();
        }
    }

    private async Task ResetGpuAsync()
    {
        _gpuBusy = true;
        try
        {
            await Task.Run(() => { var a = AmdTuning.Shared ?? throw new InvalidOperationException(Loc.T("oc.gpu.unavailable")); a.ResetToFactory(); });
            GpuStatus = Loc.T("oc.gpu.reset");
        }
        catch (Exception ex) { GpuStatus = Loc.F("oc.gpu.failed", ex.Message); }
        finally
        {
            _gpuBusy = false;
            await ReloadGpuAsync();
        }
    }

    internal async Task ReloadGpuAsync()
    {
        _gpu = await Task.Run(() => { try { return AmdTuning.Shared?.Read(); } catch (Exception) { return null; } });
        TakeCurrent();
        Raise(nameof(GpuTitle));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    public const string MemoryRunKind = "memtest";
    private DateTime _memStartedUtc;

    private void StartMemTest()
    {
        if (!Confirm.Ask(Loc.T("oc.mem.confirm"))) return;
        MemErrors.Clear();
        try
        {
            long free = FreeMemory();
            _memTest = new MemoryTest(new MemoryTestOptions { Passes = MemPasses, Share = MemShare });
            _memTest.Stopped += reason => Ui(() => OnMemStopped(reason));
            _memStartedUtc = DateTime.UtcNow;
            _memTest.Start(free);
            MemStatus = Loc.F("oc.mem.allocated", ValueFormatter.Bytes(_memTest.AllocatedBytes, Culture), ValueFormatter.Bytes(_memTest.Status().LockedBytes, Culture));
        }
        catch (Exception ex)
        {
            _memTest?.Dispose();
            _memTest = null;
            MemStatus = Loc.F("oc.mem.failed", ex.Message);
        }
        Raise(nameof(MemRunning));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private void OnMemStopped(string reason)
    {
        if (_memTest is null) return;
        var s = _memTest.Status();
        foreach (var e in s.Recent.Take(20))
            MemErrors.Add(Loc.F("oc.mem.error", Loc.T("oc.mem.test." + e.Test), e.Offset, e.Expected, e.Actual, string.Join(",", BitsOf(e.Flipped))));
        string bits = s.BitCounts.Count == 0 ? "" : " " + Loc.F("oc.mem.bits", string.Join(", ", s.BitCounts.OrderByDescending(kv => kv.Value).Take(8).Select(kv => $"{kv.Key} ×{kv.Value}")));
        MemStatus = (s.Errors == 0 && reason == "done"
            ? Loc.F("oc.mem.passed", ValueFormatter.Bytes(s.TestedBytes, Culture), s.Elapsed.ToString(@"h\:mm\:ss"))
            : s.Errors > 0 ? Loc.F("oc.mem.failedErrors", s.Errors) + bits
            : Loc.F("oc.mem.stopped", ValueFormatter.Bytes(s.TestedBytes, Culture))) ;
        // A run without errors counts only when it went to the end.
        if (s.Errors > 0 || reason == "done")
            try
            {
                Services.Database.SaveRun(MemoryRunKind, _memStartedUtc, MemStatus, System.Text.Json.JsonSerializer.Serialize(new { format = "volt-memtest", schema = 1, errors = s.Errors, bytesTested = s.TestedBytes }));
            }
            catch (Exception) { /* history is optional */ }
        _memTest.Dispose();
        _memTest = null;
        MemProgress = 0;
        Raise(nameof(MemProgress));
        Raise(nameof(MemRunning));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MemoryStatus { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    private static long FreeMemory()
    {
        var s = new MemoryStatus { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref s) ? (long)s.AvailPhys : 4L << 30;
    }

    private static IEnumerable<int> BitsOf(ulong v) => Enumerable.Range(0, 64).Where(b => (v >> b & 1) != 0);
}
