using Volt.Gpu;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using Volt.Bench;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Controls;
using Volt.Desktop.Infrastructure;
using Volt.Storage;

namespace Volt.Desktop.ViewModels;

public sealed partial class StressViewModel : PageViewModel
{
    public const string RunKind = "stress";
    private StressTest? _test;
    private DateTime _startedUtc;
    private bool _cpu = true, _memory = true, _stopOnError = true;
    private double _memoryShare = 60, _temperatureLimit = 95;
    private int _durationIndex = 1;
    private string _state = "", _elapsed = "", _cpuWork = "", _memoryWork = "", _errors = "", _temperature = "";
    private bool _hasErrors;
    private ChartSeries? _loadChart, _tempChart;
    private double _from, _to = 1, _cursor = double.NaN;

    public StressViewModel(MainViewModel main) : base(main)
    {
        StartCommand = new RelayCommand(Start, () => !AnyRunning && (Cpu || Memory) && Main.SensorsReady);
        StopCommand = new RelayCommand(() => _test?.Stop(), () => _test is not null);
        Gpu = new GpuStressPanel(this);
        LoadHistory();
        SelectedProfile = Profiles.First(p => p.Recommended);
    }

    public RelayCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public GpuStressPanel Gpu { get; }
    public void ReloadHistory() => LoadHistory();
    public ObservableCollection<string> ErrorLines { get; } = [];
    public ObservableCollection<VoltDatabase.TestRun> History { get; } = [];

    public bool Cpu { get => _cpu; set => Set(ref _cpu, value); }
    public bool Memory { get => _memory; set => Set(ref _memory, value); }
    public bool StopOnError { get => _stopOnError; set => Set(ref _stopOnError, value); }
    public double MemoryShare { get => _memoryShare; set { if (Set(ref _memoryShare, value)) Raise(nameof(MemoryShareText)); } }
    public string MemoryShareText => Loc.F("stress.memoryShare", MemoryShare.ToString("0"), ValueFormatter.Bytes((long)(Services.AvailableMemoryBytes() * MemoryShare / 100), Loc.Instance.Localizer.Culture));
    public double TemperatureLimit { get => _temperatureLimit; set { if (Set(ref _temperatureLimit, value)) Raise(nameof(TemperatureLimitText)); } }
    public string TemperatureLimitText => $"{TemperatureLimit:0} °C";
    public string[] Durations => [Loc.F("stress.minutes", 5), Loc.F("stress.minutes", 15), Loc.F("stress.minutes", 30), Loc.F("stress.hours", 1), Loc.F("stress.hours", 3)];
    public int DurationIndex { get => _durationIndex; set => Set(ref _durationIndex, value); }
    private TimeSpan? _durationOverride;
    private TimeSpan Duration => _durationOverride ?? DurationIndex switch { 0 => TimeSpan.FromMinutes(5), 2 => TimeSpan.FromMinutes(30), 3 => TimeSpan.FromHours(1), 4 => TimeSpan.FromHours(3), _ => TimeSpan.FromMinutes(15) };

    public bool Running => _test is not null;
    public bool NotRunning => _test is null;
    public bool TemperatureAvailable => Services.CpuTemperature() is not null;
    public string TemperatureNote => TemperatureAvailable ? Loc.T("stress.tempActive") : Loc.T(Volt.Desktop.Services.AppServices.AccessKey(Services.Elevated ? "stress.tempMissing" : "stress.tempMissing.admin", Volt.Desktop.Services.AppServices.Arm));
    public bool RestartHelps => !Services.Elevated && !TemperatureAvailable && SelectedProfile?.Id != "gpu";
    public RelayCommand RestartAdminCommand => Main.Overview.RestartElevatedCommand;

    public string State { get => _state; private set => Set(ref _state, value); }
    public string Elapsed { get => _elapsed; private set => Set(ref _elapsed, value); }
    public string CpuWork { get => _cpuWork; private set => Set(ref _cpuWork, value); }
    public string MemoryWork { get => _memoryWork; private set => Set(ref _memoryWork, value); }
    public string Errors { get => _errors; private set => Set(ref _errors, value); }
    public bool HasErrors { get => _hasErrors; private set => Set(ref _hasErrors, value); }
    public string Temperature { get => _temperature; private set => Set(ref _temperature, value); }

    public ChartSeries? LoadChart { get => _loadChart; set => Set(ref _loadChart, value); }
    public ChartSeries? TempChart { get => _tempChart; set => Set(ref _tempChart, value); }
    public double From { get => _from; set => Set(ref _from, value); }
    public double To { get => _to; set => Set(ref _to, value); }
    public double Cursor { get => _cursor; set => Set(ref _cursor, value); }

    /// <summary>"No errors were found" only behind a test that went to its end.</summary>
    internal static string Found(long errors, bool ended) => errors > 0 ? " " + Loc.F("stress.errorsFound", errors) : ended ? " " + Loc.T("stress.noErrors") : "";

    private void Start() => Start(confirm: true);

    private StressOptions? _activeOptions;
    private void Start(bool confirm)
    {
        if (confirm)
        {
            if (LostWorkers.Any) { Main.ShowBanner(Loc.T("test.held"), error: true); return; }
            var answer = MessageBox.Show(Loc.T("stress.confirm"), "Volt", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
            if (answer != MessageBoxResult.OK) return;
            _durationOverride = null;
        }

        bool oneCore = _profileActive && _runProfile!.OneCore;
        var options = new StressOptions
        {
            Cpu = _profileActive ? _runProfile!.Cpu : Cpu, Memory = _profileActive ? _runProfile!.Memory : Memory,
            MemoryShare = (CombinedRunning ? Math.Min(50, MemoryShare) : MemoryShare) / 100, Duration = Duration,
            StopOnError = StopOnError && !oneCore, TemperatureLimit = TemperatureLimit, OneCoreAtATime = oneCore, Jumps = _profileActive && _runProfile!.Jumps,
        };
        _activeOptions = options;
        _test = new StressTest(options, () => Services.CpuTemperature());
        _test.Stopped += reason => Ui(() => OnStopped(reason));
        if (oneCore) _test.CoreChanged += core => Mark("cores", core);
        ErrorLines.Clear();
        _startedUtc = DateTime.UtcNow;
        try
        {
            _test.Start(Services.AvailableMemoryBytes());
        }
        catch (Exception ex)
        {
            _test.Dispose();
            _test = null;
            if (ex is OutOfMemoryException) _lastCpuReason = StressStopReason.OutOfMemory;
            // So wrong that it cannot even begin is the clearest result of all.
            if (ex is UnstableProcessorException) (_lastCpuErrors, _lastMemoryErrors, _lastCpuReason) = (1, 0, StressStopReason.Error);
            State = ex is OutOfMemoryException ? Loc.T("stab.v.memory") : Loc.F("stress.failed", ex.Message);
            if (_profileActive) Main.ShowBanner(State, error: true);
            return;
        }
        State = Loc.T("stress.running");
        RaiseRunning();
        OnTick();
    }

    private void OnStopped(StressStopReason reason)
    {
        if (_test is null) return;
        var status = _test.Status();
        Update(status);
        _lastCpuErrors = status.Errors;
        _lastMemoryErrors = status.MemoryErrors;
        _lastCpuReason = reason;
        _lastFailedCores = status.FailedCores;
        _lastCores = (status.CoresChecked, status.Cores);
        _lastShare = status.Share;
        _lastMemory = (status.MemoryBytesCovered, MemoryTest.Total());
        _lastTemperatureSeen = status.TemperatureSeen;
        State = Loc.T("stress.stop." + reason) + Found(status.Errors, reason == StressStopReason.TimeLimit);
        var record = new
        {
            format = "volt-stress", schema = 1, startedUtc = _startedUtc, durationSeconds = status.Elapsed.TotalSeconds,
            stopReason = reason.ToString(), errors = status.Errors, cpuChunks = status.CpuChunks, memoryPasses = status.MemoryPasses,
            memoryBytesTested = status.MemoryBytesTested, cpu = _activeOptions!.Cpu, memory = _activeOptions.Memory, memoryShare = _activeOptions.MemoryShare * 100,
            temperatureLimit = TemperatureLimit, recentErrors = status.RecentErrors, share = status.Share, memoryCovered = status.MemoryBytesCovered, memoryTotal = MemoryTest.Total(), appVersion = Volt.Desktop.Services.AppServices.AppVersion,
        };
        try
        {
            string summary = Loc.F("stress.summary", ValueFormatter.Duration((long)status.Elapsed.TotalMilliseconds), status.Errors, Loc.T("stress.stop." + reason));
            Services.Database.SaveRun(RunKind, _startedUtc, summary, JsonSerializer.Serialize(record));
            LoadHistory();
        }
        catch (Exception) { /* history is optional */ }
        _test.Dispose();
        _test = null;
        RaiseRunning();
        _ = CheckCombinedDoneAsync();
    }

    // ---- "Everything at once": CPU + RAM + GPU + VRAM with a recording ----

    private bool _combinedRunning;
    private string _combinedState = "";
    private long _combinedSessionId;
    public bool CombinedRunning { get => _combinedRunning; private set => Set(ref _combinedRunning, value); }
    public string CombinedState { get => _combinedState; private set => Set(ref _combinedState, value); }
    private bool _cancelCombined;
    private void StopCombined()
    {
        _cancelCombined = true;
        CombinedState = Loc.T("combined.stopping");
        // GPU first: stopping the CPU test runs its completion handler synchronously on this thread.
        try { Gpu.StopCommand.Execute(null); } catch (Exception ex) { CombinedState = Loc.F("stress.failed", ex.Message); }
        try { _test?.Stop(); } catch (Exception ex) { CombinedState = Loc.F("stress.failed", ex.Message); }
    }

    private async Task StartCombinedAsync(TimeSpan duration)
    {
        _cancelCombined = false;
        _combinedSessionId = 0;
        CombinedRunning = true;
        RaisePhase();
        CombinedState = Loc.T("combined.starting");
        await Main.StartRecordingAsync(Loc.F("combined.sessionName", DateTime.Now.ToString("g", Loc.Instance.Localizer.Culture)));
        _combinedSessionId = Services.Recorder.IsRecording ? Services.Recorder.SessionId : 0;
        if (_cancelCombined || _combinedSessionId == 0)
        {
            if (_cancelCombined) _lastCpuReason = StressStopReason.User;
            await CheckCombinedDoneAsync();
            return;
        }
        _runStartedUtc = DateTime.UtcNow;
        _runClock.Restart();
        // Memory share is lowered so that the GPU test and Windows keep enough RAM.
        _durationOverride = duration;
        Start(confirm: false);
        if (_test is null)
        {
            await CheckCombinedDoneAsync();
            return;
        }
        CombinedState = Loc.F("combined.running", ValueFormatter.Duration((long)duration.TotalMilliseconds));
        Gpu.StartSilently(duration, _runProfile?.Jumps == true);
    }

    private async Task CheckCombinedDoneAsync()
    {
        if (CombinedRunning)
        {
            if (_lastCpuReason is not (StressStopReason.None or StressStopReason.TimeLimit) && Gpu.Running)
                Gpu.StopCommand.Execute(null);
            if (Gpu.LastReason is not (GpuStressStop.None or GpuStressStop.TimeLimit) && !Gpu.Running)
                _test?.Stop();
        }
        if (!CombinedRunning || _test is not null || Gpu.Running)
        {
            TickProfile();
            RaisePhase();
            return;
        }
        CombinedRunning = false;
        _durationOverride = null;
        string cpuResult = State, gpuResult = Gpu.State;
        TickProfile();
        RaisePhase();
        if (Main.IsRecording && _combinedSessionId != 0 && Services.Recorder.SessionId == _combinedSessionId)
        {
            long id = _combinedSessionId;
            try
            {
                await Main.StopRecordingAsync(openSession: false);
                if (_combinedSessionId != id || AnyRunning) return;
                _resultSession = id;
                Raise(nameof(HasResultSession));
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
            catch (Exception ex) { Main.ShowBanner(Loc.F("banner.recordFailed", ex.Message), error: true); }
        }
        CombinedState = Loc.F("combined.done", cpuResult, gpuResult);
    }

    private void RaiseRunning()
    {
        RaisePhase();
        Raise(nameof(Running));
        Raise(nameof(NotRunning));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    public override void OnShown()
    {
        if (_test is null && State.Length == 0) State = Loc.T("stress.idle");
        Raise(nameof(TemperatureAvailable));
        Raise(nameof(TemperatureNote));
        Raise(nameof(MemoryShareText));
        OnTick();
    }

    public void OnGpuStarted() => RaisePhase();
    public void OnGpuStopped() => _ = CheckCombinedDoneAsync();

    public LiveGauge[] Gauges { get; } =
    [
        new("stress.gauge.cpuLoad", "Line0Brush"), new("stress.gauge.cpuTemp", "Line1Brush"),
        new("stress.gauge.gpuLoad", "Line3Brush"), new("stress.gauge.gpuTemp", "WarningBrush"),
    ];

    public override bool TicksHidden => true;
    public override void OnTick()
    {
        if (_test is not null) Update(_test.Status());
        Gpu.Tick();
        TickProfile();
        Raise(nameof(RecordingBlocks));
        Raise(nameof(ProfileNote)); Raise(nameof(RestartHelps));
        if (!Main.SensorsReady) return;
        var hub = Services.Hub;
        long now = hub.Live.LastOffsetMs;
        From = Math.Max(0, now - LiveStore.WindowMs);
        To = Math.Max(From + 1000, now);
        LoadChart = Chart(MetricRole.CpuLoadTotal, Loc.T("stress.chart.load"));
        // Live gauges at the top of the page.
        var live = hub.Live.Snapshot();
        string? card = Volt.Core.Analysis.MainGpu.Now(hub.Metrics, k => k < live.Length && live[k].Status == Volt.Core.Model.SampleStatus.Ok ? live[k].Value : null);
        double? Now(MetricRole role)
        {
            for (int i = 0; i < hub.Metrics.Count && i < live.Length; i++)
                if (hub.Metrics[i].Role == role && (card is null || !Volt.Core.Analysis.MainGpu.IsGpuRole(role) || hub.Metrics[i].DeviceKey == card) && live[i].Status == Volt.Core.Model.SampleStatus.Ok) return live[i].Value;
            return null;
        }
        Gauges[0].Set(Now(MetricRole.CpuLoadTotal), "%", 100);
        var temp = Now(MetricRole.CpuTemperature);
        if (temp is not null) Gauges[1].Set(temp, "°C", 100, Loc.T("stress.gauge.cpuTemp"));
        else Gauges[1].Set(Now(MetricRole.CpuFrequency), "MHz", 5500, Loc.T("stress.gauge.cpuFreq"));
        Gauges[2].Set(Now(MetricRole.GpuLoad), "%", 100);
        Gauges[3].Set(Now(MetricRole.GpuTemperature), "°C", 100);
        TempChart = Chart(MetricRole.CpuTemperature, Loc.T("stress.chart.temp")) ?? Chart(MetricRole.CpuFrequency, Loc.T("stress.chart.freq"));
    }

    private ChartSeries? Chart(MetricRole role, string title)
    {
        var hub = Services.Hub;
        int index = Enumerable.Range(0, hub.Metrics.Count).FirstOrDefault(i => hub.Metrics[i].Role == role, -1);
        if (index < 0) return null;
        var (t, v) = hub.Live.GetWindow(index);
        if (!v.Any(x => !double.IsNaN(x))) return null;
        var m = hub.Metrics[index];
        return ChartSeries.FromRaw(title, m.Unit, m.Kind, t, v, (long)From, (long)To, 3L * hub.PeriodMs, 300);
    }

    private void Update(StressStatus s)
    {
        var culture = Loc.Instance.Localizer.Culture;
        Elapsed = $"{ValueFormatter.Duration((long)s.Elapsed.TotalMilliseconds)} / {ValueFormatter.Duration((long)Duration.TotalMilliseconds)}";
        CpuWork = _activeOptions!.OneCoreAtATime ? Loc.F("stab.coreWork", s.Core, s.Cores, s.FailedCores.Count == 0 ? "—" : string.Join(", ", s.FailedCores)) : _activeOptions.Cpu ? Loc.F("stress.cpuWork", s.CpuChunks.ToString("N0", culture)) : "—";
        MemoryWork = _activeOptions.Memory ? Loc.F("stress.memoryWork", ValueFormatter.Bytes(s.MemoryBytesAllocated, culture), ValueFormatter.Bytes(s.MemoryBytesTested, culture), s.MemoryPasses) : "—";
        Errors = s.Errors == 0 ? "✓ 0" : $"⚠ {s.Errors}";
        HasErrors = s.Errors > 0;
        (_processorErred, _memoryErred) = (s.Errors > s.MemoryErrors, s.MemoryErrors > 0);
        Temperature = s.Temperature is { } t ? $"{t:0.0} °C" : Loc.T("status.NotSupported");
        if (s.RecentErrors.Count != ErrorLines.Count)
        {
            ErrorLines.Clear();
            foreach (var e in s.RecentErrors) ErrorLines.Add($"{e.Utc.ToLocalTime():T} {(e.Core >= 0 ? $"Core {e.Core}" : e.Worker)} [{e.Kind}] {e.Detail}");
        }
    }

    private void LoadHistory()
    {
        History.Clear();
        try
        {
            foreach (var run in Services.Database.ListRuns(RunKind).Concat(Services.Database.ListRuns(GpuStressPanel.RunKind)).OrderByDescending(r => r.StartedUtc))
                History.Add(run);
        }
        catch (Exception ex) { Main.NoticeDamage(ex); }
    }

    public override void OnLanguageChanged()
    {
        Raise(nameof(Durations));
        Gpu.RefreshTexts();
        RefreshProfiles();
        base.OnLanguageChanged();
    }

    public void Shutdown()
    {
        if (AnyRunning) Unmark(); // closed on purpose: the next start of Windows is no crash
        Gpu.Shutdown();
        _test?.Stop();
        _test?.Dispose();
    }
}

/// <summary>One ring on the Stability page: current value, its maximum for the ring and a caption.</summary>
public sealed class LiveGauge(string captionKey, string brushKey) : ObservableObject
{
    private double _value;
    private string _text = "—", _caption = "";
    public string BrushKey { get; } = brushKey;
    public double Value { get => _value; private set => Set(ref _value, value); }
    public double Maximum { get; private set; } = 100;
    public string Text { get => _text; private set => Set(ref _text, value); }
    public string Caption { get => _caption.Length > 0 ? _caption : Loc.T(captionKey); private set => Set(ref _caption, value); }

    public void Set(double? value, string unit, double maximum, string? caption = null)
    {
        Maximum = maximum;
        Raise(nameof(Maximum));
        Value = value ?? 0;
        Text = value is { } v ? (unit == "MHz" ? $"{v:0}" : $"{v:0}{(unit == "%" ? "%" : "°")}") : "—";
        if (caption is not null) Caption = caption;
    }
}
