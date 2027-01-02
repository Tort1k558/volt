using System.Collections.ObjectModel;
using System.Windows;
using Volt.Bench;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Gpu;

namespace Volt.Desktop.ViewModels;

/// <summary>A ready-made stability check: what is loaded and for how long.</summary>
public sealed class StabilityProfile(string id, string glyph, TimeSpan duration, bool cpu, bool memory, bool gpu, bool recommended = false, bool oneCore = false, bool jumps = false) : ObservableObject
{
    private bool _selected;
    public string Id { get; } = id;
    public string Glyph { get; } = glyph;
    public TimeSpan Duration { get; } = duration;
    public bool Cpu { get; } = cpu;
    public bool Memory { get; } = memory;
    public bool Gpu { get; } = gpu;
    public bool Recommended { get; } = recommended;
    public bool OneCore { get; } = oneCore;
    /// <summary>Rest and full load in turn instead of a steady load.</summary>
    public bool Jumps { get; } = jumps;
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
    public string Title => Loc.T($"stab.profile.{Id}");
    public string Description => Loc.T($"stab.profile.{Id}.desc");
    public string DurationText => Duration.TotalMinutes >= 60 ? Loc.F("stress.hours", (int)Duration.TotalHours) : Loc.F("stress.minutes", (int)Duration.TotalMinutes);
    public (string Kind, string Key) Evaluate(StressStopReason cpu, long cpuErrors, GpuStressStop gpu, long gpuErrors)
    {
        bool host = Cpu || Memory;
        if (Gpu && gpu == GpuStressStop.DeviceLost) return ("bad", "driver");
        if (host && cpuErrors > 0) return ("bad", "cpuErrors");
        if (Gpu && gpuErrors > 0) return ("bad", "gpuErrors");
        if ((host && cpu == StressStopReason.Temperature) || (Gpu && gpu == GpuStressStop.Temperature)) return ("warn", "hot");
        if ((host && cpu == StressStopReason.SensorLost) || (Gpu && gpu == GpuStressStop.SensorLost)) return ("warn", "sensor");
        if (host && cpu == StressStopReason.OutOfMemory) return ("warn", "memory");
        if (host && cpu == StressStopReason.Hung) return ("warn", "hung");
        if ((host && cpu is StressStopReason.Error or StressStopReason.None)
            || (Gpu && gpu is GpuStressStop.Error or GpuStressStop.None or GpuStressStop.Failed)) return ("warn", "partial");
        if ((host && cpu == StressStopReason.User) || (Gpu && gpu == GpuStressStop.User)) return ("info", "stopped");
        return (!host || cpu == StressStopReason.TimeLimit) && (!Gpu || gpu == GpuStressStop.TimeLimit)
            ? ("ok", "ok") : ("warn", "partial");
    }

    /// <summary>Under the title of the card. What is loaded stands there only where the title does not say it already.</summary>
    public string Line => Cpu && Memory && Gpu ? $"{DurationText}  ·  {Loc.T("stab.parts.all")}" : DurationText;
    /// <summary>For the question before the load starts: everything that will be loaded, by name.</summary>
    public string Parts => string.Join(", ", new[] { Cpu ? "cpu" : null, Memory ? "memory" : null, Gpu ? "gpu" : null }.Where(s => s is not null).Select(s => Loc.T("stab.comp." + s).ToLower(Loc.Instance.Localizer.Culture)));
    public void Refresh() { Raise(nameof(Title)); Raise(nameof(Description)); Raise(nameof(DurationText)); Raise(nameof(Line)); }
}

/// <summary>One component during a run: CPU, memory or graphics card.</summary>
public sealed class ComponentTile(string nameKey, string glyph) : ObservableObject
{
    private string _work = "", _status = "", _kind = "none";
    private bool _active;
    public string Name => Loc.T(nameKey);
    public string Glyph { get; } = glyph;
    public void Refresh() => Raise(nameof(Name));
    public bool Active { get => _active; set => Set(ref _active, value); }
    public string Work { get => _work; set => Set(ref _work, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public string Kind { get => _kind; set => Set(ref _kind, value); }
}

/// <summary>
/// Stability page flow: choose a profile → one start button → live progress with per-component state → a verdict with
/// the next step. The individual CPU/RAM and GPU tests keep their own settings under "Parameters".
/// </summary>
public sealed partial class StressViewModel
{
    private StabilityProfile? _profile, _runProfile;
    private DateTime _runStartedUtc;
    private readonly Volt.Core.Sampling.AwakeClock _runClock = new();
    private bool _profileActive, _hasVerdict, _verdictOk;
    private long _lastCpuErrors, _lastMemoryErrors;
    private bool _processorErred, _memoryErred;
    /// <summary>The test knows which part was wrong, and the next step depends on it.</summary>
    internal static string PartKey(long errors, long ofMemory) => ofMemory == 0 ? "processorErrors" : ofMemory == errors ? "memoryErrors" : "cpuErrors";
    private IReadOnlyList<int> _lastFailedCores = [];
    private (int Checked, int All) _lastCores;
    private double _lastShare = 1;
    private (long Covered, long Total) _lastMemory;
    private bool _lastTemperatureSeen = true;
    /// <summary>How much of the memory "no errors" is about.</summary>
    internal static string MemoryText(long covered, long total) => total <= 0 ? "" : " " + Loc.F("stab.v.ram", ValueFormatter.Bytes(covered, Loc.Instance.Localizer.Culture), ValueFormatter.Bytes(total, Loc.Instance.Localizer.Culture));
    private bool _startedOnBattery;

    // ---- what was running when the PC went down ----
    private string MarkerFile => System.IO.Path.Combine(Services.DataDirectory, "stability.running");
    private void Mark(string profile, int core)
    {
        try
        {
            // On disk at once: a PC with too little voltage gives no second chance to write.
            using var file = new System.IO.FileStream(MarkerFile, System.IO.FileMode.Create);
            file.Write(System.Text.Encoding.UTF8.GetBytes($"{profile}|{core}|{DateTime.UtcNow.Ticks}"));
            file.Flush(flushToDisk: true);
        }
        catch (Exception) { /* only the hint after a crash is missing */ }
    }
    private void Unmark() { try { System.IO.File.Delete(MarkerFile); } catch (Exception) { } }

    /// <summary>
    /// Only a restart of Windows since the note was written means that the PC gave up; Volt itself may simply have been closed.
    /// </summary>
    public static (string Profile, int Core)? ParseMarker(string text, DateTime bootUtc)
    {
        var p = text.Split('|');
        return p.Length == 3 && int.TryParse(p[1], out int core) && long.TryParse(p[2], out long ticks) && bootUtc.Ticks > ticks ? (p[0], core) : null;
    }

    /// <summary>After a restart in the middle of a check: which check, and which core was being tested. Null when nothing happened.</summary>
    /// <param name="end">How the run of Volt before ended. Also when not the PC but Volt itself went down: an unstable processor does that as well.</param>
    public string? Interrupted(Volt.Desktop.Services.RunEnd? end)
    {
        try
        {
            if (!System.IO.File.Exists(MarkerFile)) return null;
            string text = System.IO.File.ReadAllText(MarkerFile);
            Unmark();
            if (!Volt.Desktop.Services.RunEnd.PcWentDown(end) || ParseMarker(text, DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64)) is not { } m)
                return end is { Kind: "crashed" } && text.Split('|') is [var profile, ..] && Loc.Instance.Localizer.Has("stab.profile." + profile) ? Loc.F("stab.crashed", Loc.T("stab.profile." + profile)) : null;
            KeepCut(m.Profile, text);
            return BiosNote.With(Loc.F("stab.interrupted", Loc.T("stab.profile." + m.Profile)) + " " + (m.Core >= 0 ? Loc.F("stab.interrupted.core", m.Core) : Loc.T(m.Profile == "jumps" ? "stab.interrupted.jumps" : "stab.interrupted.text")));
        }
        catch (Exception) { return null; }
    }
    /// <summary>A check the PC did not survive says more than one that ended, so it belongs into the history and into the plan on Crashes.</summary>
    private void KeepCut(string profile, string marker)
    {
        if (Services.Database.InMemory) return;
        try
        {
            var at = new DateTime(long.Parse(marker.Split('|')[2], System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);
            Services.Database.SaveRunDurable(RunKind, at, Loc.F("stab.interrupted", Loc.T("stab.profile." + profile)), System.Text.Json.JsonSerializer.Serialize(new { format = "volt-stress", schema = 1, startedUtc = at, errors = 0, interrupted = true, profile }));
            LoadHistory();
        }
        catch (Exception) { /* history is optional */ }
    }
    private StressStopReason _lastCpuReason;
    private string _verdictTitle = "", _verdictText = "", _verdictAdvice = "", _verdictKind = "ok";
    private RelayCommand? _startProfile, _stopAll, _select, _again, _openSession;
    private long _resultSession;
    public bool HasResultSession => _resultSession > 0;
    public RelayCommand OpenResultCommand => _openSession ??= new RelayCommand(() =>
    {
        Main.Sessions.SelectSession(_resultSession);
        Main.Navigate(Main.Sessions);
    }, () => HasResultSession);

    public ObservableCollection<StabilityProfile> Profiles { get; } =
    [
        new("quick", "\uE916", TimeSpan.FromMinutes(5), true, true, true),
        new("full", "\uE9F5", TimeSpan.FromMinutes(15), true, true, true, recommended: true),
        new("long", "\uE823", TimeSpan.FromHours(1), true, true, true),
        new("jumps", "\uE945", TimeSpan.FromMinutes(10), true, false, true, jumps: true),
        new("cpu", "\uE950", TimeSpan.FromMinutes(15), true, false, false),
        new("cores", "\uE9D9", TimeSpan.FromMinutes(20), true, false, false, oneCore: true),
        new("gpu", "\uE7F4", TimeSpan.FromMinutes(15), false, false, true),
    ];

    public ObservableCollection<ComponentTile> Components { get; } =
    [
        new("stab.comp.cpu", "\uE950"), new("stab.comp.memory", "\uE964"), new("stab.comp.gpu", "\uE7F4"),
    ];

    public StabilityProfile? SelectedProfile
    {
        get => _profile ??= Profiles.First(p => p.Recommended);
        set
        {
            if (value is null) return;
            foreach (var p in Profiles) p.IsSelected = p == value;
            _profile = value;
            Raise();
            Raise(nameof(ProfileNote)); Raise(nameof(RestartHelps));
        }
    }

    public RelayCommand SelectProfileCommand => _select ??= new RelayCommand(p => { if (p is StabilityProfile sp && !AnyRunning) SelectedProfile = sp; });
    public RelayCommand StartProfileCommand => _startProfile ??= new RelayCommand(() => _ = StartProfileAsync(), () => Main.SensorsReady && !AnyRunning && !Main.IsRecording && !Main.Overclock.Tune.Running);
    public RelayCommand StopAllCommand => _stopAll ??= new RelayCommand(StopAll, () => AnyRunning);
    public RelayCommand NewRunCommand => _again ??= new RelayCommand(() => { _hasVerdict = false; RaisePhase(); });

    public bool AnyRunning => _test is not null || Gpu.Running || CombinedRunning;
    public string ProfileNote => SelectedProfile?.Id == "gpu" ? Loc.T("stab.gpuNote") : TemperatureNote;
    public bool ShowChooser => !AnyRunning && !_hasVerdict;
    public bool ShowRun => _profileActive && AnyRunning;
    public bool ShowVerdict => !AnyRunning && _hasVerdict;
    public bool AllowManual => !_profileActive;
    public bool RecordingBlocks => !AnyRunning && Main.IsRecording;

    public double RunProgress { get; private set; }
    public string RunTitle => _runProfile?.Title ?? "";
    public string RunElapsed { get; private set; } = "";
    public string RunRemaining { get; private set; } = "";

    public string VerdictTitle { get => _verdictTitle; private set => Set(ref _verdictTitle, value); }
    public string VerdictText { get => _verdictText; private set => Set(ref _verdictText, value); }
    public string VerdictAdvice { get => _verdictAdvice; private set => Set(ref _verdictAdvice, value); }
    public string VerdictKind { get => _verdictKind; private set => Set(ref _verdictKind, value); }
    public bool VerdictOk { get => _verdictOk; private set => Set(ref _verdictOk, value); }
    public string VerdictBrush => VerdictKind switch { "ok" => "OkBrush", "warn" => "WarningBrush", "info" => "Line0Brush", _ => "CriticalBrush" };
    public string VerdictBackground => VerdictKind switch { "ok" => "OkBgBrush", "warn" => "WarnBgBrush", "info" => "InfoBgBrush", _ => "BadBgBrush" };
    public string VerdictGlyph => VerdictKind switch { "ok" => "\uE73E", "warn" => "\uE7BA", "info" => "\uE946", _ => "\uE711" };

    private async Task StartProfileAsync()
    {
        var p = SelectedProfile!;
        if (AnyRunning || Main.IsRecording || !Main.SensorsReady) return;
        if (p.Gpu && !Gpu.HasAdapter) { Main.ShowBanner(Loc.T("gpustress.noGpu"), error: true); return; }
        if (!Confirm.Ask(Loc.F("stab.confirm", p.Title, p.DurationText, p.Parts), MessageBoxImage.Warning)) return;
        if (AnyRunning || Main.IsRecording) return;
        _resultSession = 0;
        Raise(nameof(HasResultSession));
        _runProfile = p;
        _runStartedUtc = DateTime.UtcNow;
        _runClock.Restart();
        Gpu.ResetResult();
        _lastCpuErrors = _lastMemoryErrors = 0;
        _processorErred = _memoryErred = false;
        _lastCpuReason = StressStopReason.None;
        _hasVerdict = false;
        _profileActive = true;
        _lastFailedCores = []; _lastCores = default; _lastShare = 1; _lastMemory = default; _lastTemperatureSeen = true;
        _startedOnBattery = Volt.Windows.Inventory.InventoryService.OnBattery();
        Mark(p.Id, -1);
        ErrorLines.Clear();
        try
        {
            if ((p.Cpu || p.Memory) && p.Gpu) await StartCombinedAsync(p.Duration);
            else if (p.Gpu) Gpu.StartSilently(p.Duration);
            else
            {
                _durationOverride = p.Duration;
                Start(confirm: false);
            }
        }
        catch (Exception ex)
        {
            Main.ShowBanner(Loc.F("stress.failed", ex.Message), error: true);
            StopAll();
            await CheckCombinedDoneAsync();
        }
        if (!AnyRunning && _profileActive)
        {
            _profileActive = false;
            BuildVerdict();
        }
        RaisePhase();
        TickProfile();
    }

    private void StopAll()
    {
        if (CombinedRunning) { StopCombined(); return; }
        try { Gpu.StopCommand.Execute(null); } catch (Exception) { }
        try { _test?.Stop(); } catch (Exception) { }
    }

    private void RaisePhase()
    {
        foreach (string n in new[] { nameof(AllowManual), nameof(AnyRunning), nameof(ShowChooser), nameof(ShowRun), nameof(ShowVerdict), nameof(RecordingBlocks), nameof(RunTitle) }) Raise(n);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    private void TickProfile()
    {
        if (!_profileActive || _runProfile is null) return;
        if (!AnyRunning)
        {
            _profileActive = false;
            BuildVerdict();
            RaisePhase();
            return;
        }
        var elapsed = _runClock.Elapsed;
        RunProgress = Math.Clamp(elapsed.TotalSeconds / Math.Max(1, _runProfile.Duration.TotalSeconds) * 100, 0, 100);
        RunElapsed = ValueFormatter.Duration((long)elapsed.TotalMilliseconds);
        RunRemaining = Loc.F("stab.remaining", ValueFormatter.Duration((long)Math.Max(0, (_runProfile.Duration - elapsed).TotalMilliseconds)));
        Raise(nameof(RunProgress)); Raise(nameof(RunElapsed)); Raise(nameof(RunRemaining));

        bool cpuOn = _test is not null && _runProfile.Cpu, memOn = _test is not null && _runProfile.Memory, gpuOn = Gpu.Running;
        Fill(Components[0], _runProfile.Cpu, cpuOn, CpuWork, _processorErred, _lastCpuReason == StressStopReason.TimeLimit);
        Fill(Components[1], _runProfile.Memory, memOn, MemoryWork, _memoryErred, _lastCpuReason == StressStopReason.TimeLimit);
        Fill(Components[2], _runProfile.Gpu, gpuOn, _runProfile.Jumps ? Gpu.ComputeText : Gpu.ComputeText + " · " + Gpu.VramText, Gpu.HasErrors, Gpu.LastReason == GpuStressStop.TimeLimit);
    }

    private static void Fill(ComponentTile tile, bool planned, bool running, string work, bool errors, bool done)
    {
        tile.Active = planned;
        tile.Work = !planned ? Loc.T("stab.comp.notIncluded") : running || done ? work : "";
        (tile.Kind, tile.Status) = !planned ? ("none", Loc.T("stab.state.off"))
            : errors ? ("bad", Loc.T("stab.state.errors"))
            : running ? ("info", Loc.T("stab.state.running"))
            : done ? ("ok", Loc.T("stab.state.done")) : ("none", Loc.T("stab.pending"));
    }

    private void BuildVerdict()
    {
        Unmark();
        var p = _runProfile!;
        var elapsed = _runClock.Elapsed;
        long cpuErrors = p.Cpu || p.Memory ? _lastCpuErrors : 0, gpuErrors = p.Gpu ? Gpu.LastErrors : 0;
        var gpuReason = p.Gpu ? Gpu.LastReason : GpuStressStop.None;
        string time = ValueFormatter.Duration((long)elapsed.TotalMilliseconds);
        var result = p.Evaluate(_lastCpuReason, cpuErrors, gpuReason, gpuErrors);
        if (result.Key == "cpuErrors") result.Key = PartKey(cpuErrors, _lastMemoryErrors);
        VerdictKind = result.Kind;
        VerdictTitle = Loc.T("stab.v." + result.Key);
        VerdictAdvice = Loc.T("stab.v." + result.Key + ".advice" + (result.Key == "ok" ? "." + p.Id : ""));
        VerdictText = Loc.F("stab.v.summary", p.Title, time, cpuErrors + gpuErrors);
        if (_lastFailedCores.Count > 0)
        {
            VerdictTitle = Loc.F(_lastFailedCores.Count == 1 ? "stab.v.core" : "stab.v.cores", string.Join(", ", _lastFailedCores));
            VerdictAdvice = Loc.T("stab.v.cores.advice");
        }
        if (VerdictKind == "ok" && p.OneCore && _lastCores.Checked < _lastCores.All)
        {
            VerdictKind = "warn";
            VerdictTitle = Loc.F("stab.v.someCores", _lastCores.Checked, _lastCores.All);
            VerdictAdvice = Loc.T("stab.v.someCores.advice");
        }
        else if (VerdictKind == "ok" && (p.Cpu || p.Memory) && _lastShare < 0.75) VerdictAdvice = Loc.F("stab.v.busy", Math.Round(_lastShare * 100)) + " " + VerdictAdvice;
        if (p.Jumps) VerdictText += " " + Loc.F("stab.v.jumps", LoadJumps(elapsed));
        else if (VerdictKind == "ok" && p.Gpu)
        {
            var (seen, all) = Gpu.LastVram;
            if (seen == 0)
            {
                VerdictKind = "warn";
                VerdictTitle = Loc.T("stab.v.noVram");
                VerdictAdvice = Loc.T("stab.v.noVram.advice");
            }
            else if (all > 0) VerdictText += " " + Loc.F("stab.v.vram", ValueFormatter.Bytes(seen, Loc.Instance.Localizer.Culture), ValueFormatter.Bytes(all, Loc.Instance.Localizer.Culture));
        }
        if (VerdictKind == "ok" && (_startedOnBattery || Volt.Windows.Inventory.InventoryService.OnBattery())) VerdictAdvice = Loc.T("stab.v.battery") + " " + VerdictAdvice;
        if (p.Memory && cpuErrors == 0)
        {
            if (VerdictKind == "ok" && _lastMemory.Covered == 0) (VerdictKind, VerdictTitle, VerdictAdvice) = ("warn", Loc.T("stab.v.noRam"), Loc.T("stab.v.memory.advice"));
            else VerdictText += MemoryText(_lastMemory.Covered, _lastMemory.Total);
        }
        if (VerdictKind == "ok" && (p.Cpu || p.Memory) && !_lastTemperatureSeen) VerdictText += " " + Loc.T("stab.v.noTemperature");
        VerdictAdvice = BiosNote.With(VerdictAdvice);
        VerdictOk = VerdictKind == "ok";
        Raise(nameof(VerdictGlyph));
        Raise(nameof(VerdictBrush));
        Raise(nameof(VerdictBackground));
        _hasVerdict = true;

    }

    private static string LoadJumps(TimeSpan time) => Volt.Core.Sampling.LoadRhythm.JumpsIn(time).ToString("N0", Loc.Instance.Localizer.Culture);

    private void RefreshProfiles()
    {
        foreach (var p in Profiles) p.Refresh();
        foreach (var c in Components) c.Refresh();
        Raise(nameof(ProfileNote)); Raise(nameof(RestartHelps));
    }
}
