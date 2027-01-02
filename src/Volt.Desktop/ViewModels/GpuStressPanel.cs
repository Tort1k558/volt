using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Gpu;
using Volt.Storage;

namespace Volt.Desktop.ViewModels;

/// <summary>GPU compute and video memory stability test, shown as the second tab of the Stability page.</summary>
public sealed class GpuStressPanel : ObservableObject
{
    public const string RunKind = "gpustress";
    private readonly StressViewModel _owner;
    private GpuStressTest? _test;
    private GpuAdapterInfo? _adapter;
    private bool _compute = true, _vram = true, _stopOnError = true;
    private double _vramShare = 70, _temperatureLimit = 90;
    private int _durationIndex = 1;
    private string _state = "", _elapsed = "", _computeText = "", _vramText = "", _errors = "", _temperature = "";
    private DateTime _startedUtc;

    public GpuStressPanel(StressViewModel owner)
    {
        _owner = owner;
        StartCommand = new RelayCommand(Start, () => !_owner.AnyRunning && Adapter is not null && (Compute || Vram));
        StopCommand = new RelayCommand(() => _test?.Stop(), () => _test is not null);
        _ = LoadAdaptersAsync();
    }

    public RelayCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public ObservableCollection<GpuAdapterInfo> Adapters { get; } = [];
    public GpuAdapterInfo? Adapter { get => _adapter; set => Set(ref _adapter, value); }
    public bool Compute { get => _compute; set => Set(ref _compute, value); }
    public bool Vram { get => _vram; set => Set(ref _vram, value); }
    public bool StopOnError { get => _stopOnError; set => Set(ref _stopOnError, value); }
    public double VramShare { get => _vramShare; set { if (Set(ref _vramShare, value)) Raise(nameof(VramShareText)); } }
    public string VramShareText => Loc.F("gpustress.vramShare", VramShare.ToString("0"));
    public double TemperatureLimit { get => _temperatureLimit; set { if (Set(ref _temperatureLimit, value)) Raise(nameof(TemperatureLimitText)); } }
    public string TemperatureLimitText => $"{TemperatureLimit:0} °C";
    public int DurationIndex { get => _durationIndex; set => Set(ref _durationIndex, value); }
    private TimeSpan Duration => DurationIndex switch { 0 => TimeSpan.FromMinutes(5), 2 => TimeSpan.FromMinutes(30), 3 => TimeSpan.FromHours(1), 4 => TimeSpan.FromHours(3), _ => TimeSpan.FromMinutes(15) };

    public bool Running => _test is not null;
    public bool NotRunning => _test is null;
    public string State { get => _state; private set => Set(ref _state, value); }
    public string Elapsed { get => _elapsed; private set => Set(ref _elapsed, value); }
    public string ComputeText { get => _computeText; private set => Set(ref _computeText, value); }
    public string VramText { get => _vramText; private set => Set(ref _vramText, value); }
    public string Errors { get => _errors; private set => Set(ref _errors, value); }
    public string Temperature { get => _temperature; private set => Set(ref _temperature, value); }

    private async Task LoadAdaptersAsync()
    {
        try
        {
            var list = await Task.Run(GpuDevice.Enumerate);
            Adapters.Clear();
            foreach (var a in list) Adapters.Add(a);
            Adapter = Adapters.FirstOrDefault();
            State = Adapter is null ? Loc.T("gpustress.noGpu") : Loc.T("stress.idle");
        }
        catch (Exception ex)
        {
            State = Loc.F("gpustress.noGpuError", ex.Message);
        }
    }

    /// <summary>GPU temperature of the device with this name (hot spot preferred), if a sensor delivers it.</summary>
    private double? GpuTemperature()
    {
        var hub = _owner.Services.Hub;
        var live = hub.Live.Snapshot();
        // Drivers and Windows may write the name a little differently. When it stays unclear, the hottest card counts: the limit
        // must not watch over the wrong one.
        var cards = hub.Devices.Where(d => d.Kind == DeviceKind.Gpu).ToList();
        string name = Adapter?.Name ?? "";
        string? deviceKey = (cards.FirstOrDefault(d => d.Name == name) ?? cards.FirstOrDefault(d => name.Length > 0 && (d.Name.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(d.Name, StringComparison.OrdinalIgnoreCase))))?.Key;
        var keys = cards.Where(d => deviceKey is null || d.Key == deviceKey).Select(d => d.Key).ToHashSet();
        double? best = null;
        for (int i = 0; i < hub.Metrics.Count && i < live.Length; i++)
        {
            var m = hub.Metrics[i];
            if (!keys.Contains(m.DeviceKey) || m.Role is not (MetricRole.GpuHotspot or MetricRole.GpuTemperature) || live[i].Status != SampleStatus.Ok) continue;
            best = Math.Max(best ?? double.MinValue, live[i].Value);
        }
        return best;
    }

    private void Start()
    {
        if (Adapter is null) return;
        if (Volt.Core.Sampling.LostWorkers.Any) { _owner.Main.ShowBanner(Loc.T("test.held"), error: true); return; }
        if (MessageBox.Show(Loc.T("gpustress.confirm"), "Volt", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        StartCore(Duration, Compute, Vram);
    }

    /// <summary>Errors and stop reason of the last finished run (for the verdict of a stability profile).</summary>
    public long LastErrors { get; private set; }
    public GpuStressStop LastReason { get; private set; }
    /// <summary>Differences that only the new comparisons have seen; see KnownAnswers.Proved.</summary>
    public long LastUnproved { get; private set; }
    /// <summary>Video memory that was checked at least once in the last run, and all the card has (0 = shares the memory of the PC).</summary>
    public (long Checked, long All) LastVram { get; private set; }
    public bool LastTemperatureSeen { get; private set; } = true;
    public bool HasAdapter => Adapter is not null;

    public bool HasErrors { get; private set; }
    private bool _activeCompute, _activeVram;
    public void ResetResult()
    {
        LastReason = GpuStressStop.None;
        LastErrors = LastUnproved = 0;
        LastVram = default;
        LastTemperatureSeen = true;
        HasErrors = false;
    }

    /// <summary>Starts compute + video memory without asking (used by the stability profiles).</summary>
    /// <param name="jumps">Rest and full load in turn. Without the video memory, whose long passes would blur the jumps.</param>
    public void StartSilently(TimeSpan duration, bool jumps = false)
    {
        if (Adapter is null || _test is not null) { _owner.OnGpuStopped(); return; }
        StartCore(duration, compute: true, vram: !jumps, jumps);
    }

    private TimeSpan _activeDuration;

    private void StartCore(TimeSpan duration, bool compute, bool vram, bool jumps = false)
    {
        ResetResult();
        _activeCompute = compute;
        _activeVram = vram;
        _activeDuration = duration;
        _test = new GpuStressTest(Adapter!, new GpuStressOptions
        {
            Compute = compute, Vram = vram, VramShare = VramShare / 100, Duration = duration,
            TemperatureLimit = TemperatureLimit, StopOnError = StopOnError, Jumps = jumps, SensorStuck = Volt.Core.Sampling.TemperatureGuard.Stuck,
        }, GpuTemperature);
        _test.Stopped += reason => Application.Current?.Dispatcher.BeginInvoke(() => OnStopped(reason));
        _startedUtc = DateTime.UtcNow;
        Volt.Windows.Sources.LhmSource.GraphicsNeeded = true;
        try { _test.Start(); }
        catch (Exception ex)
        {
            _test.Dispose();
            _test = null;
            LastReason = GpuStressStop.Error;
            Volt.Windows.Sources.LhmSource.GraphicsNeeded = false;
            State = Loc.F("stress.failed", ex.Message);
            _owner.Main.ShowBanner(State, error: true);
            _owner.OnGpuStopped();
            return;
        }
        _owner.OnGpuStarted();
        State = Loc.T("stress.running");
        RaiseRunning();
    }

    private void OnStopped(GpuStressStop reason)
    {
        Volt.Windows.Sources.LhmSource.GraphicsNeeded = false;
        if (_test is null) return;
        var s = _test.Status();
        Update(s);
        long errors = s.ComputeErrors + s.VramErrors;
        LastErrors = errors;
        LastUnproved = s.Unproved;
        string maybe = errors == 0 && s.Unproved > 0 ? " " + Loc.T("stab.v.unproved") + "." : "";
        LastReason = reason;
        LastTemperatureSeen = s.TemperatureSeen;
        LastVram = (s.VramPasses > 0 ? s.VramOnCard : 0, Adapter is { Integrated: false } a ? a.DedicatedBytes : 0);
        State = Loc.T("gpustress.stop." + reason) + StressViewModel.Found(errors, reason == GpuStressStop.TimeLimit && maybe.Length == 0) + maybe
                + (reason switch
                {
                    GpuStressStop.Error => " " + Loc.F("gpustress.errorDetail", s.ComputeErrors, s.VramErrors),
                    GpuStressStop.DeviceLost or GpuStressStop.Failed when s.Detail is { Length: > 0 } d => $" ({d})",
                    _ => "",
                });
        try
        {
            string summary = $"{Adapter?.Name}: " + Loc.F("stress.summary", ValueFormatter.Duration((long)s.Elapsed.TotalMilliseconds), errors, Loc.T("gpustress.stop." + reason)) + maybe;
            _owner.Services.Database.SaveRun(RunKind, _startedUtc, summary, JsonSerializer.Serialize(new
            {
                format = "volt-gpustress", schema = 1, adapter = Adapter?.Name, startedUtc = _startedUtc, durationSeconds = s.Elapsed.TotalSeconds,
                stopReason = reason.ToString(), s.ComputePasses, s.ComputeErrors, s.VramPasses, s.VramErrors, s.VramBytes, s.VramOnCard, s.KnownChecks, s.Doubts, s.Unproved, s.FoundBy, detail = s.Detail,
            }));
            _owner.ReloadHistory();
        }
        catch (Exception) { /* history is optional */ }
        _test.Dispose();
        _test = null;
        RaiseRunning();
        _owner.OnGpuStopped();
    }

    private void RaiseRunning()
    {
        Raise(nameof(Running));
        Raise(nameof(NotRunning));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    public void Tick()
    {
        if (_test is not null) Update(_test.Status());
    }

    private void Update(GpuStressStatus s)
    {
        var culture = Loc.Instance.Localizer.Culture;
        Elapsed = $"{ValueFormatter.Duration((long)s.Elapsed.TotalMilliseconds)} / {ValueFormatter.Duration((long)(_activeDuration > TimeSpan.Zero ? _activeDuration : Duration).TotalMilliseconds)}";
        ComputeText = _activeCompute ? Loc.F("gpustress.computeWork", s.ComputePasses.ToString("N0", culture)) : "—";
        VramText = _activeVram ? Loc.F("gpustress.vramWork", ValueFormatter.Bytes(s.VramBytes, culture), s.VramPasses.ToString("N0", culture)) : "—";
        long errors = s.ComputeErrors + s.VramErrors;
        HasErrors = errors > 0;
        Errors = errors == 0 && s.Unproved > 0 ? "⚠ " + Loc.T("stab.v.unproved") : errors == 0 ? "✓ 0" : $"⚠ {errors} ({Loc.F("gpustress.errorsSplit", s.ComputeErrors, s.VramErrors)})";
        Temperature = s.Temperature is { } t ? $"{t:0.0} °C" : Loc.T("status.NotSupported");
    }

    public void Shutdown() => _test?.Dispose();
    public void RefreshTexts() { Raise(nameof(VramShareText)); if (_test is null && Adapter is not null) State = Loc.T("stress.idle"); }
}
