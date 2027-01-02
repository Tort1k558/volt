using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Gpu;

namespace Volt.Desktop.ViewModels;

public sealed record TuneFigure(string Label, string Before, string After, string Change, string Kind) : SpokenRecord;

/// <summary>"Cooler and quieter": the automatic undervolt of the graphics card.</summary>
public sealed class GpuTunePanel : ObservableObject
{
    public const string RunKind = "gputune";
    private readonly OverclockViewModel _owner;
    private CancellationTokenSource? _run;
    private Task _work = Task.CompletedTask;
    private TuneResult? _result;
    private int _goal;
    private string _step = "", _error = "";
    private double _percent;

    public GpuTunePanel(OverclockViewModel owner)
    {
        _owner = owner;
        StartCommand = new RelayCommand(() => _ = StartAsync(), () => CanStart);
        StopCommand = new RelayCommand(() => { _run?.Cancel(); Step = Loc.T("tune.stopping"); }, () => Running);
        UndoCommand = new RelayCommand(() => _ = UndoAsync(), () => Applied && !Running);
        AgainCommand = new RelayCommand(() => { _result = null; Refresh(); }, () => !Running);
    }

    public RelayCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand UndoCommand { get; }
    public RelayCommand AgainCommand { get; }

    private AppServices Services => _owner.Services;
    private string Marker => MarkerPath(Services);
    public static string MarkerPath(AppServices services) => Path.Combine(services.DataDirectory, "gpu-tuning.running");

    /// <summary>0 = cooler and quieter, 1 = faster.</summary>
    public int Goal { get => _goal; set => Set(ref _goal, value); }
    public bool Running => _run is not null;
    public bool Available => Services.Settings.Experimental && _owner.HasGpuTuning && _owner.HasVoltage;
    private bool CanStart => Available && !Running && Services.Elevated && _owner.Main.SensorsReady && !_owner.Main.Stress.AnyRunning && !_owner.Main.IsRecording;
    public bool ShowStart => Available && !Running && _result is null;
    public bool ShowResult => !Running && _result is not null;
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public string Step { get => _step; private set => Set(ref _step, value); }
    public string Error { get => _error; private set => Set(ref _error, value); }

    // ---- result ----
    private bool Applied => _result?.End == TuneEnd.Done;
    public bool ResultApplied => Applied;
    public string ResultKind => _result?.End switch { TuneEnd.Done => "ok", TuneEnd.Cancelled or TuneEnd.NoReserve => "info", _ => "warn" };
    public string ResultLabel => _result is null ? "" : Loc.T(Applied ? "tune.applied" : "tune.factory");
    public string ResultTitle => _result is null ? "" : Loc.T("tune.end." + _result.End);
    public string ResultText => _result switch
    {
        null => "",
        { End: TuneEnd.Done } r => Loc.F(r.ReachedLimit ? "tune.found" : "tune.foundDepth", r.FactoryVoltage, r.Voltage, r.FactoryVoltage - r.Voltage, r.Limit)
            + (r.PowerLimit != 0 ? " " + Loc.F("tune.power", r.PowerLimit) : ""),
        { End: TuneEnd.Failed } r => Loc.T("tune.end.Failed.text") + " " + r.Detail,
        { } r => Loc.T($"tune.end.{r.End}.text"),
    };

    public IReadOnlyList<TuneFigure> Figures
    {
        get
        {
            if (_result is not { End: TuneEnd.Done, Before: { } b, After: { } a }) return [];
            var culture = Loc.Instance.Localizer.Culture;
            var list = new List<TuneFigure>();
            void Add(string key, double before, double after, string unit, double noise, bool lowerIsBetter)
            {
                if (!double.IsFinite(before) || !double.IsFinite(after)) return;
                double d = after - before;
                bool same = Math.Abs(d) < noise;
                list.Add(new(Loc.T("tune.fig." + key), $"{before.ToString("0", culture)} {Loc.Unit(unit)}", $"{after.ToString("0", culture)} {Loc.Unit(unit)}",
                    same ? Loc.T("tune.same") : $"{d.ToString("+0;−0", culture)} {Loc.Unit(unit)}", same ? "none" : d < 0 == lowerIsBetter ? "ok" : "warn"));
            }
            Add("power", b.PowerW, a.PowerW, "W", 2, true);
            Add("temp", b.Temperature, a.Temperature, "°C", 1, true);
            Add("hotspot", b.Hotspot, a.Hotspot, "°C", 1, true);
            Add("fan", b.FanRpm, a.FanRpm, Loc.T("tune.rpm"), 30, true);
            // Speed as percent of the original: the test's own unit means nothing to anyone.
            if (b.Score > 0) Add("speed", 100, a.Score / b.Score * 100, "%", 1, false);
            return list;
        }
    }

    private void Refresh()
    {
        foreach (string p in new[] { nameof(Running), nameof(Available), nameof(ShowStart), nameof(ShowResult), nameof(ResultApplied), nameof(ResultKind), nameof(ResultLabel), nameof(ResultTitle), nameof(ResultText), nameof(Figures) }) Raise(p);
        CommandManager.InvalidateRequerySuggested();
    }

    public void OnOwnerLoaded() => Refresh();

    private GpuReading ReadSensors(string? device)
    {
        var hub = Services.Hub;
        var live = hub.Live.Snapshot();
        double power = double.NaN, temp = double.NaN, hot = double.NaN, fan = double.NaN, clock = double.NaN;
        for (int i = 0; i < hub.Metrics.Count && i < live.Length; i++)
        {
            var m = hub.Metrics[i];
            if (m.DeviceKey != device || live[i].Status != SampleStatus.Ok) continue;
            switch (m.Role)
            {
                case MetricRole.GpuPower: power = live[i].Value; break;
                case MetricRole.GpuTemperature: temp = live[i].Value; break;
                case MetricRole.GpuHotspot: hot = live[i].Value; break;
                case MetricRole.GpuFrequency: clock = live[i].Value; break;
                case MetricRole.FanSpeed when !(fan > live[i].Value): fan = live[i].Value; break;
            }
        }
        return new(power, temp, hot, fan, clock);
    }

    private double GpuLoad(string? device)
    {
        var hub = Services.Hub;
        var live = hub.Live.Snapshot();
        for (int i = 0; i < hub.Metrics.Count && i < live.Length; i++)
            if (hub.Metrics[i].Role == MetricRole.GpuLoad && hub.Metrics[i].DeviceKey == device && live[i].Status == SampleStatus.Ok) return live[i].Value;
        return 0;
    }

    private async Task StartAsync()
    {
        if (!CanStart) return;
        Error = "";
        if (Volt.Core.Sampling.LostWorkers.Any) { Error = Loc.T("test.held"); return; }
        string name = AmdTuning.Shared?.GpuName ?? "";
        // Tuning, load and sensors must belong to the same card; with several cards that is not a given.
        var adapter = (await Task.Run(GpuDevice.Enumerate)).FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        string? device = Services.Hub.Devices.FirstOrDefault(d => d.Kind == DeviceKind.Gpu && d.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Key;
        if (adapter is null || device is null) { Error = Loc.T("tune.noMatch"); return; }
        if (!double.IsFinite(ReadSensors(device).Temperature) && !double.IsFinite(ReadSensors(device).Hotspot)) { Error = Loc.T("tune.noSensor"); return; }
        if (GpuLoad(device) > 25) { Error = Loc.T("tune.busy"); return; }
        if (!Confirm.Ask(Loc.T("tune.confirm"), MessageBoxImage.Warning) || !CanStart) return;
        // There is one card, and somebody else may be signed in with a Volt of their own.
        using var alone = Volt.Core.Files.OnlyOnce.Take(GpuTuneGuard.Name);
        if (alone is null) { Error = Loc.T("tune.elsewhere"); return; }
        try { GpuTuneGuard.Arm(Marker, Environment.ProcessPath!); }
        catch (Exception ex) { Error = Loc.F("tune.noGuard", ex.Message); return; } // without the safety net nothing starts
        await RunAsync(() => new AmdTunableGpu(AmdTuning.Shared!, adapter, () => ReadSensors(device)), new TuneOptions { Quiet = Goal == 0 }, save: true);
    }

    /// <summary>Shows the page with a simulated card (design checks); nothing real is touched.</summary>
    public Task SimulateAsync(TimeSpan delay) => RunAsync(() => new SimulatedGpu { Delay = delay }, new TuneOptions { Verify = TimeSpan.FromSeconds(5) }, save: false);

    private async Task RunAsync(Func<ITunableGpu> create, TuneOptions options, bool save)
    {
        using var source = new CancellationTokenSource();
        _run = source;
        _result = null;
        Percent = 0;
        Step = Loc.T("tune.phase.Baseline");
        Refresh();
        var started = DateTime.UtcNow;
        var work = Task.Factory.StartNew(() =>
        {
            const uint continuous = 0x80000000, systemRequired = 1;
            SetThreadExecutionState(continuous | systemRequired); // no sleep in the middle of the run
            try
            {
                return new GpuAutoTuner(create(), options, p => Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (source.IsCancellationRequested) return;
                    Percent = p.Percent;
                    Step = Loc.F("tune.phase." + p.Phase, p.Voltage, p.PowerLimit);
                })).Run(source.Token);
            }
            finally { SetThreadExecutionState(continuous); }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        _work = work;
        try
        {
            _result = await work;
            if (save)
            {
                GpuTuneGuard.Disarm(Marker);
                try { Services.Database.SaveRun(RunKind, started, ResultTitle, JsonSerializer.Serialize(_result, new JsonSerializerOptions { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals })); }
                catch (Exception) { /* history is optional */ }
            }
        }
        // The marker stays: the card could not be reset, so the next start must try again.
        catch (Exception ex) { Error = Loc.F("tune.resetFailed", ex.Message); }
        finally
        {
            _run = null;
            Refresh();
            if (save) { await _owner.ReloadGpuAsync(); _owner.Remember(Applied); }
        }
    }

    private async Task UndoAsync()
    {
        try
        {
            await Task.Run(() => AmdTuning.Shared!.ResetToFactory());
            _result = null;
            _owner.Remember(false);
            Error = Loc.T("oc.gpu.reset");
        }
        catch (Exception ex) { Error = Loc.F("oc.gpu.failed", ex.Message); }
        Refresh();
        await _owner.ReloadGpuAsync();
    }

    /// <summary>Closing Volt stops the run and waits until the card is back at factory settings.</summary>
    public void Shutdown()
    {
        if (_run is null) return;
        _run.Cancel();
        try { if (_work.Wait(TimeSpan.FromSeconds(40))) GpuTuneGuard.Disarm(Marker); } catch (Exception) { /* the marker stays for the next start */ }
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
