using System.Windows;
using System.Windows.Input;
using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Fans;

namespace Volt.Desktop.ViewModels;

public sealed record FanRow(string Percent, string Rpm, double Loudness, string Level, string Hum, bool Quiet)
{
    public string BrushKey => Hum.Length > 0 ? "WarningBrush" : Quiet ? "OkBrush" : "Line0Brush";
    public string AccessibleName => $"{Percent}, {Rpm}, {Level} {Hum}";
}

/// <summary>Finds out by microphone up to which speed a fan is silent and where it hums.</summary>
public sealed class FansViewModel : PageViewModel
{
    private IReadOnlyList<BoardFan> _fans = [];
    private CancellationTokenSource? _run;
    private Task _work = Task.CompletedTask;
    private FanNoiseResult? _result;
    private MicrophoneInfo? _microphone;
    private int _fan;
    private double _percent;
    private string _step = "", _error = "", _name = "";
    private bool _loaded;

    public FansViewModel(MainViewModel main) : base(main)
    {
        StartCommand = new RelayCommand(() => _ = StartAsync(), () => !Running && _fans.Count > 0 && Microphone is not null && !Main.Stress.AnyRunning && !Main.Overclock.Tune.Running);
        StopCommand = new RelayCommand(() => _run?.Cancel(), () => Running);
    }

    public RelayCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public List<string> Fans => _fans.Select(f => double.IsFinite(f.Rpm) ? $"{f.Name}  ·  {f.Rpm:0} {Loc.T("tune.rpm")}" : f.Name).ToList();
    public int FanIndex { get => _fan; set { if (value >= 0) Set(ref _fan, value); } }
    public List<MicrophoneInfo> Microphones { get; private set; } = [];
    public MicrophoneInfo? Microphone { get => _microphone; set { if (Set(ref _microphone, value)) Raise(nameof(VirtualMicrophone)); } }
    public bool VirtualMicrophone => Microphone?.Virtual == true;
    public bool Running => _run is not null;
    public bool Idle => !Running;
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public string Step { get => _step; private set => Set(ref _step, value); }
    public string Error { get => _error; private set => Set(ref _error, value); }
    public string Unavailable => !_loaded || _fans.Count > 0 ? "" : Loc.T(Services.Elevated && Services.KernelDriverAvailable ? "fan.none" : "fan.needsAccess");

    // ---- result ----
    public bool HasResult => !Running && _result is not null;
    public string ResultTitle => _result switch
    {
        null => "",
        { Verdict: FanVerdict.Measured, QuietPercent: { } q } r => Loc.F("fan.title.Measured", _name, q, r.QuietRpm.ToString("0", Loc.Instance.Localizer.Culture)),
        { Verdict: FanVerdict.Measured } => Loc.F("fan.title.Loud", _name),
        { } r => Loc.F("fan.title." + r.Verdict, _name),
    };
    public string ResultText
    {
        get
        {
            if (_result is null) return "";
            if (_result.Verdict == FanVerdict.Failed) return _result.Detail;
            if (_result.Verdict != FanVerdict.Measured) return Loc.T("fan.text." + _result.Verdict);
            var parts = new List<string>();
            if (_result.QuietPercent is { } q) parts.Add(Loc.F("fan.text.Measured", q));
            if (_result.Hums.Count > 0) parts.Add(Loc.F("fan.text.hum", string.Join(", ", _result.Hums.Select(h => $"{h.Percent} %"))));
            return string.Join(" ", parts);
        }
    }
    public List<FanRow> Rows
    {
        get
        {
            if (_result is not { Steps.Count: > 1 } r) return [];
            double floor = r.Steps.Min(s => s.Noise.LevelDb), span = Math.Max(6, r.Steps.Max(s => s.Noise.LevelDb) - floor);
            return r.Steps.OrderBy(s => s.Percent).Select(s => new FanRow($"{s.Percent} %", $"{s.Rpm:0} {Loc.T("tune.rpm")}", 4 + 96 * (s.Noise.LevelDb - floor) / span,
                s.Noise.LevelDb - floor < 0.5 ? Loc.T("fan.quietest") : $"+{(s.Noise.LevelDb - floor).ToString("0", Loc.Instance.Localizer.Culture)} dB",
                r.Hums.Where(h => h.Percent == s.Percent).Select(h => Loc.F("fan.hum", h.Hz.ToString("0", Loc.Instance.Localizer.Culture))).FirstOrDefault() ?? "", s.Percent <= r.QuietPercent)).ToList();
        }
    }

    public override void OnShown()
    {
        if (Running || !Main.SensorsReady) return;
        _loaded = true;
        _fans = Services.Lhm.Fans();
        Microphones = Volt.Windows.Fans.Microphone.List();
        Microphone = Microphones.FirstOrDefault(m => m.Name == Microphone?.Name) ?? Microphones.FirstOrDefault();
        RaiseAll();
    }

    private double Temperature()
    {
        var hub = Services.Hub;
        var live = hub.Live.Snapshot();
        double cpu = double.NaN, gpu = double.NaN;
        for (int i = 0; i < hub.Metrics.Count && i < live.Length; i++)
        {
            if (live[i].Status != SampleStatus.Ok) continue;
            if (hub.Metrics[i].Role == MetricRole.CpuTemperature && !(cpu > live[i].Value)) cpu = live[i].Value;
            if (hub.Metrics[i].Role == MetricRole.GpuTemperature && !(gpu > live[i].Value)) gpu = live[i].Value;
        }
        // The processor's sensor is required; the card has its own fans.
        return double.IsNaN(cpu) ? double.NaN : double.IsNaN(gpu) ? cpu : Math.Max(cpu, gpu);
    }

    private async Task StartAsync()
    {
        Error = "";
        if (double.IsNaN(Temperature())) { Error = Loc.T("fan.noTemperature"); return; }
        if (!Confirm.Ask(Loc.F("fan.confirm", Microphone!.Name), MessageBoxImage.Information)) return;
        _name = _fans[FanIndex].Name;
        await RunAsync(new BoardFanRig(_fans, Microphone.Id, Temperature), FanIndex);
    }

    private async Task RunAsync(IFanRig rig, int fan)
    {
        using var source = new CancellationTokenSource();
        _run = source;
        _result = null;
        Percent = 0;
        Step = Loc.T("fan.starting");
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
        var work = Task.Run(() => new FanNoiseSweep(rig, (p, rpm) => Ui(() =>
        {
            Percent = (110 - p) / 70.0 * 100;
            Step = Loc.F("fan.step", p, rpm.ToString("0", Loc.Instance.Localizer.Culture));
        })).Run(fan, source.Token));
        _work = work;
        try { _result = await work; }
        // Only giving the fan back can fail here.
        catch (Exception ex) { Error = Loc.F("fan.notRestored", ex.Message); }
        finally
        {
            _run = null;
            RaiseAll();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>A made-up measurement for design checks; no fan and no microphone is used.</summary>
    public void ShowExample()
    {
        _name = "Fan #2";
        _result = FanNoiseSweep.Judge(Enumerable.Range(4, 7).Select(i => i * 10).Select(p => new FanStep(p, p * 18.4, new(-62 + Math.Max(0, p - 60) * 0.42 + p % 3 * 0.2, p == 80 ? 312 : 120, p == 80 ? 19 : 4))).ToList());
        RaiseAll();
    }

    /// <summary>The fan must be back under the control of the board before Volt ends.</summary>
    public void Shutdown()
    {
        _run?.Cancel();
        try { _work.Wait(TimeSpan.FromSeconds(8)); } catch (AggregateException) { /* reported on the page */ }
    }
}
