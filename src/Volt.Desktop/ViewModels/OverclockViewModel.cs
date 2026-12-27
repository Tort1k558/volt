using Volt.Desktop.Infrastructure;
using Volt.Gpu;

namespace Volt.Desktop.ViewModels;

/// <summary>Graphics card tuning through AMD's own ADLX (automatic and manual) and advice for processor tuning in the BIOS.</summary>
public sealed class OverclockViewModel : PageViewModel
{
    private bool _loaded, _gpuBusy;
    private string _gpuStatus = "";
    private AmdTuningState? _gpu;
    private int _power, _maxClock, _voltage, _vram;

    public OverclockViewModel(MainViewModel main) : base(main)
    {
        Tune = new GpuTunePanel(this);
        RefreshCommand = new RelayCommand(() => _ = LoadAsync(), () => !Tune.Running);
        ApplyGpuCommand = new RelayCommand(() => _ = ApplyGpuAsync(), () => _gpu is not null && !_gpuBusy && !Tune.Running && Services.Elevated);
        ResetGpuCommand = new RelayCommand(() => _ = ResetGpuAsync(), () => _gpu is not null && !_gpuBusy && !Tune.Running && Services.Elevated);
        UndervoltPresetCommand = new RelayCommand(() => Preset("undervolt"), () => _gpu is not null);
        PerformancePresetCommand = new RelayCommand(() => Preset("performance"), () => _gpu is not null);
        StressGpuCommand = new RelayCommand(() => Main.Navigate(Main.Stress));
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand ApplyGpuCommand { get; }
    public RelayCommand ResetGpuCommand { get; }
    public RelayCommand UndervoltPresetCommand { get; }
    public RelayCommand PerformancePresetCommand { get; }
    public RelayCommand StressGpuCommand { get; }

    public GpuTunePanel Tune { get; }
    public string CpuAdvice { get; private set; } = "";
    public bool HasCpuAdvice { get; private set; }
    public void Shutdown() => Tune.Shutdown();

    // ---- Graphics card ----
    public bool HasGpuTuning => _gpu is not null;
    public bool NeedsAdmin => !Services.Elevated && HasGpuTuning;
    public RelayCommand RestartAdminCommand => Main.Overview.RestartElevatedCommand;
    /// <summary>Looked, and there is nothing to set here: then the page leads to what works with every card.</summary>
    public bool NoTuning { get; private set; }
    public RelayCommand SensorsCommand => _sensors ??= new RelayCommand(() => Main.Navigate(Main.Sensors));
    private RelayCommand? _sensors;

    /// <summary>Text about the card that is there, not about all makers.</summary>
    internal static string AdviceKey(string? card)
    {
        bool Has(params string[] words) => card is not null && words.Any(w => card.Contains(w, StringComparison.OrdinalIgnoreCase));
        return "oc.gpu.other." + (Has("nvidia", "geforce", "quadro") ? "nvidia" : Has("radeon", "amd") ? "amd" : Has("intel") ? "intel" : "none");
    }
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

    public override void OnShown()
    {
        if (!_loaded) _ = LoadAsync();
    }

    public async Task LoadAsync()
    {
        _loaded = true;
        // GPU tuning through ADLX (AMD only for now).
        _gpu = await Task.Run(() => { try { return AmdTuning.Shared?.Read(); } catch (Exception) { return null; } });
        if (_gpu is not null) TakeCurrent();
        string? card = _gpu is null ? await Task.Run(() => Services.Snapshot().LargestGpu()?.Name) : null;
        GpuStatus = _gpu is null ? Loc.F(AdviceKey(card), card ?? "") : "";
        NoTuning = _gpu is null;
        foreach (string p in new[] { nameof(NoTuning), nameof(NeedsAdmin) }) Raise(p);
        foreach (string p in new[] { nameof(HasGpuTuning), nameof(GpuTitle), nameof(PowerRange), nameof(ClockRange), nameof(VoltageRange), nameof(VramRange),
                     nameof(HasPower), nameof(HasClock), nameof(HasVoltage), nameof(HasVram), nameof(NeedsAdmin) })
            Raise(p);

        Tune.OnOwnerLoaded();

        string cpu = Services.Snapshot().Cpu.Name;
        CpuAdvice = Loc.T(cpu.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "oc.weak.cpu.intel.detail" : "oc.weak.cpu.ryzen.detail");
        HasCpuAdvice = cpu.Contains("Intel", StringComparison.OrdinalIgnoreCase) || cpu.Contains("Ryzen", StringComparison.OrdinalIgnoreCase);
        Raise(nameof(CpuAdvice));
        Raise(nameof(HasCpuAdvice));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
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
}
