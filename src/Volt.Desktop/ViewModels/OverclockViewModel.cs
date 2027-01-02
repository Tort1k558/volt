using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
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
        ApplyGpuCommand = new RelayCommand(() => _ = ApplyGpuAsync(), () => _gpu is not null && !_example && !_gpuBusy && !Tune.Running && Services.Elevated);
        ResetGpuCommand = new RelayCommand(() => _ = ResetGpuAsync(), () => _gpu is not null && !_example && !_gpuBusy && !Tune.Running && Services.Elevated);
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

    // ---- every card of this PC, whoever made it ----
    /// <summary>A made-up PC for design checks: nothing can be applied then.</summary>
    private bool _example;
    public sealed record HelpStep(string Text) : SpokenRecord;
    public System.Collections.ObjectModel.ObservableCollection<GpuCardStatus> Cards { get; } = [];
    public IReadOnlyList<HelpStep> Help { get; private set; } = [];
    public bool HasHelp => Help.Count > 0;
    /// <summary>Nothing to tune and nothing to say, for example in a virtual machine.</summary>
    public bool Nothing => NoTuning && !HasHelp;
    private string? _card;
    public string HelpTitle => Loc.F("gpu.help.title", _card ?? "");
    public bool HasTool => GpuHelp.Tool(_card) is not null;
    public string ToolName => GpuHelp.Tool(_card)?.Name ?? "";
    private RelayCommand? _tool, _which;
    public RelayCommand ToolCommand => _tool ??= new RelayCommand(() => { if (GpuHelp.Tool(_card) is { } t) Open(t.Page); });
    /// <summary>The page of Windows on which a program gets the fast or the economical card.</summary>
    public RelayCommand WhichCommand => _which ??= new RelayCommand(() => Open("ms-settings:display-advancedgraphics"));
    public bool SeveralCards => Cards.Count > 1;
    private void Open(string address)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true }); }
        catch (Exception ex) { Main.ShowBanner(ex.Message, error: true); }
    }

    private Dictionary<string, (double? Limit, double? Factory)> _watts = [];

    private void ShowCards(IReadOnlyList<GpuFacts> facts)
    {
        // The rows stay while only their values change, or a screen reader would begin anew every second.
        if (facts.Count == Cards.Count && facts.Zip(Cards).All(x => x.First.Name == x.Second.Name)) { foreach (var (f, c) in facts.Zip(Cards)) c.Facts = f; return; }
        Cards.Clear();
        foreach (var f in facts) Cards.Add(new(f));
        Raise(nameof(SeveralCards));
    }

    private void ReadCards()
    {
        if (_example || !Main.SensorsReady) return;
        var hub = Services.Hub;
        var live = hub.Live.Snapshot();
        ShowCards(hub.Devices.Where(d => d.Kind == DeviceKind.Gpu).Select(d => GpuFacts.Of(d, hub.Metrics, live, Services.Limits.Cards.TryGetValue(d.Key, out double l) ? l : null, _watts.GetValueOrDefault(d.Key)) with { Course = _courses.GetValueOrDefault(d.Key) }).ToList());
    }

    public override void OnTick()
    {
        ReadCards();
        // Whoever leaves this page open, plays and comes back does not open it anew; the last half hour is another one then.
        if (!_example && Main.SensorsReady && DateTime.UtcNow - _lookedBack > TimeSpan.FromMinutes(1)) _ = LookBackAsync();
    }

    private DateTime _lookedBack = DateTime.UtcNow;

    /// <summary>The driver of NVIDIA tells how much power a card may take. Asking would wake a card that sleeps, so that one is left alone.</summary>
    private async Task AskPowerAsync()
    {
        if (_example || !Main.SensorsReady) return;
        await Services.LimitsAsync();
        ReadCards();
        var awake = Services.Hub.Devices.Where(d => d.Kind == DeviceKind.Gpu && d.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)).ToList();
        if (awake.Count == 0 || Cards.Any(c => c.Facts.Asleep)) { await LookBackAsync(); return; }
        var told = await Task.Run(() => { try { return NvidiaTelemetry.Read(); } catch (Exception) { return []; } });
        static Dictionary<string, double> By(IEnumerable<DeviceInfo> cards, IEnumerable<(string, uint?)> values) => TemperatureLimits.Match(cards, values.Where(v => v.Item2 > 0).Select(v => (v.Item1, v.Item2!.Value / 1000.0)));
        var (limit, factory) = (By(awake, told.Select(t => (t.Name, t.LimitMilliwatts))), By(awake, told.Select(t => (t.Name, t.DefaultMilliwatts))));
        _watts = awake.ToDictionary(d => d.Key, d => (limit.TryGetValue(d.Key, out double a) ? a : (double?)null, factory.TryGetValue(d.Key, out double b) ? b : (double?)null));
        await LookBackAsync();
    }

    private Dictionary<string, GpuCourse?> _courses = [];

    /// <summary>What the cards did in the last half hour, from the recording that runs in the background.</summary>
    private async Task LookBackAsync()
    {
        _lookedBack = DateTime.UtcNow;
        var watts = _watts;
        var cards = Services.Hub.Devices.Where(d => d.Kind == DeviceKind.Gpu).Select(d => (d.Key, Heat: Services.Limits.Cards.TryGetValue(d.Key, out double l) ? l : (double?)null)).ToList();
        _courses = await Task.Run(() =>
        {
            try { return Main.Background.Current() is { } data ? cards.ToDictionary(c => c.Key, c => GpuCourse.Of(data, c.Key, c.Heat, watts.GetValueOrDefault(c.Key).Limit)) : []; }
            catch (Exception) { return []; } // then the highest values have to do
        });
        ReadCards();
    }

    private void ShowHelp(string? card, int cards)
    {
        _card = card;
        Help = _gpu is null ? GpuHelp.Steps(card, cards).Select(s => new HelpStep(Loc.T("gpu.help." + s))).ToList() : [];
        foreach (string p in new[] { nameof(Help), nameof(HasHelp), nameof(HelpTitle), nameof(HasTool), nameof(ToolName), nameof(Nothing) }) Raise(p);
    }

    // ---- settings that have disappeared ----
    private string? _lost;
    public bool HasLost => _lost is not null;
    public string LostTitle => _lost is null ? "" : Loc.T($"health.gpu.lost.{_lost}.title");
    public string LostText => _lost is null ? "" : Loc.T($"health.gpu.lost.{_lost}.detail");
    public string LostAction => Loc.T(_lost == "crash" ? "gpu.lost.careful" : "gpu.lost.again");
    private RelayCommand? _again, _forget;
    /// <summary>Only moves the sliders; the user looks at them and presses "Apply" as always.</summary>
    public RelayCommand AgainCommand => _again ??= new RelayCommand(() =>
    {
        if (_gpu is null || _lost is null || _saved is not { } saved) return;
        TakeCurrent();
        var (power, clock, voltage, vram) = TuningLoss.Again(saved, _gpu, _lost);
        (Power, MaxClock, Voltage, Vram) = (power ?? Power, clock ?? MaxClock, voltage ?? Voltage, vram ?? Vram);
        GpuStatus = Loc.T(_lost == "crash" ? "gpu.lost.filled.crash" : "oc.gpu.presetHint");
    }, () => HasLost);
    public RelayCommand ForgetCommand => _forget ??= new RelayCommand(() => Remember(false), () => HasLost);
    private GpuTuned? _saved;

    private static string DriverOf(ConfigSnapshot s, string card) => s.Gpus.Find(g => g.Name.Equals(card, StringComparison.OrdinalIgnoreCase))?.DriverVersion ?? "";

    /// <summary>Last time the driver of the graphics card or the whole PC went down.</summary>
    private static DateTime? LastCrash()
    {
        try
        {
            var stops = Volt.Windows.Crashes.StopHistory.Read();
            return stops.UnexpectedUtc.Concat(stops.Hangs).Select(t => (DateTime?)t).Max();
        }
        catch (Exception) { return null; }
    }

    private static string? Lost(AppServices services, AmdTuningState? now)
    {
        if (services.Settings.GpuTuned is not { } saved || now is null) return null;
        string driver = DriverOf(services.Snapshot(), saved.Card);
        if (now.AtFactory) return TuningLoss.Judge(saved, now, driver, LastCrash());
        var after = TuningLoss.After(saved, now, driver, DateTime.UtcNow);
        // The settings belong to the thread of the window, and this one comes from the checks in the background.
        if (!ReferenceEquals(after, saved))
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!ReferenceEquals(services.Settings.GpuTuned, saved)) return; // applied or reset meanwhile
                services.Settings.GpuTuned = after;
                services.Settings.Save();
            });
        return null;
    }

    /// <summary>For the health check, so that it is noticed without opening the page. The card is only asked when something was set through Volt.</summary>
    internal static IEnumerable<Volt.Windows.Inventory.HealthItem> LossCheck(AppServices services)
    {
        if (services.Settings.GpuTuned is null || AmdTuning.Shared?.Read() is not { } now) return [];
        return Lost(services, now) is { } reason ? [new("graphics", "gpu.lost." + reason, Volt.Windows.Inventory.HealthLevel.Warning, now.GpuName)] : [];
    }

    /// <param name="tuned">The card works with settings made here now; false = nothing is to be missed any more.</param>
    internal void Remember(bool tuned)
    {
        if (_example) return;
        Services.Settings.GpuTuned = tuned && _gpu is { AtFactory: false } g ? GpuTuned.Of(g, DriverOf(Services.Snapshot(), g.GpuName), DateTime.UtcNow) : null;
        Services.Settings.Save();
        ShowLost(null, null);
    }

    private void ShowLost(string? reason, GpuTuned? saved)
    {
        (_lost, _saved) = (reason, saved);
        foreach (string p in new[] { nameof(HasLost), nameof(LostTitle), nameof(LostText), nameof(LostAction) }) Raise(p);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>A laptop with two cards ("nvidia"), or an AMD card whose settings are gone ("amd"), for design checks. Nothing real is touched.</summary>
    public void ShowExample(string kind)
    {
        _example = true;
        _gpu = kind == "amd" ? new("AMD Radeon RX 6700 XT", true, new(-6, 15, 1), 0, new(500, 2800, 5), 2622, new(500, 2700, 5), 500, new(800, 1200, 1), 1200, new(1000, 1075, 1), 1000, false, false, false) : null;
        NoTuning = _gpu is null;
        TakeCurrent();
        GpuStatus = "";
        ShowCards(kind == "amd" ? [new("AMD Radeon RX 6700 XT") { Temperature = 52, Hottest = 74, Power = 31, MostPower = 186, MostLoad = 99, Course = new(1500, 200, 0, 0) }]
            : [new("Intel(R) Iris(R) Xe Graphics") { Temperature = 48, Hottest = 61, Power = 4, MostPower = 11, MostLoad = 34 }, new("NVIDIA GeForce RTX 3070") { Temperature = 71, Hottest = 80, Limit = 93, Power = 138, MostPower = 219, PowerLimit = 220, FactoryPower = 220, MostLoad = 99 }]);
        ShowHelp(kind == "amd" ? "AMD Radeon RX 6700 XT" : "NVIDIA GeForce RTX 3070", Cards.Count);
        RaiseAll();
        ShowLost(kind == "amd" ? "crash" : null, kind == "amd" ? new() { Card = "AMD Radeon RX 6700 XT", PowerLimit = 0, MaxClock = 2622, Voltage = 1100, VramClock = 1000 } : null);
        Tune.OnOwnerLoaded();
    }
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
    public string ClockText => Loc.Said($"{MaxClock} MHz") + Was(_gpu?.MaxClock, MaxClock);
    public string VoltageText => Loc.Said($"{Voltage} mV") + Was(_gpu?.Voltage, Voltage);
    public string VramText => Loc.Said($"{Vram} MHz") + Was(_gpu?.VramClock, Vram);
    private static string Was(int? current, int value) => current is { } c && c != value ? $"  ({Loc.F("oc.was", c)})" : "";

    public override void OnLanguageChanged()
    {
        foreach (var c in Cards) c.Refresh();
        ShowHelp(_card, Cards.Count);
        base.OnLanguageChanged();
    }

    public override void OnShown()
    {
        ReadCards();
        _ = AskPowerAsync();
        if (!_loaded) _ = LoadAsync();
    }

    public async Task LoadAsync()
    {
        if (_example) return;
        _loaded = true;
        // GPU tuning through ADLX (AMD only for now).
        _gpu = await Task.Run(() => { try { return AmdTuning.Shared?.Read(); } catch (Exception) { return null; } });
        if (_gpu is not null) TakeCurrent();
        var snapshot = await Task.Run(() => Services.Snapshot());
        string? card = _gpu is null ? snapshot.LargestGpu()?.Name : _gpu.GpuName;
        GpuStatus = _gpu is null ? Loc.F(AdviceKey(card), card ?? "") : "";
        ShowHelp(card, snapshot.Gpus.Count);
        var now = _gpu;
        ShowLost(await Task.Run(() => Lost(Services, now)), Services.Settings.GpuTuned);
        NoTuning = _gpu is null;
        foreach (string p in new[] { nameof(NoTuning), nameof(NeedsAdmin), nameof(Nothing) }) Raise(p);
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
        using var alone = Volt.Core.Files.OnlyOnce.Take(Volt.Gpu.GpuTuneGuard.Name);
        if (alone is null) { GpuStatus = Loc.T("tune.elsewhere"); return; }
        _gpuBusy = true;
        bool done = false;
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
            done = true;
        }
        catch (Exception ex) { GpuStatus = Loc.F("oc.gpu.failed", ex.Message); }
        finally
        {
            _gpuBusy = false;
            await ReloadGpuAsync();
            if (done) Remember(true);
        }
    }

    private async Task ResetGpuAsync()
    {
        _gpuBusy = true;
        try
        {
            await Task.Run(() => { var a = AmdTuning.Shared ?? throw new InvalidOperationException(Loc.T("oc.gpu.unavailable")); a.ResetToFactory(); });
            GpuStatus = Loc.T("oc.gpu.reset");
            Remember(false); // wanted, so nobody has to be told that it is gone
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
