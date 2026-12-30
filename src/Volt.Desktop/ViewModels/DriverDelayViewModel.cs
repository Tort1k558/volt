using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Latency;

namespace Volt.Desktop.ViewModels;

public sealed class DriverDelayRow(DriverLatency d, double seconds) : SpokenItem
{
    private static System.Globalization.CultureInfo C => Loc.Instance.Localizer.Culture;
    private static string Us(double v) => v <= 0 ? "—" : v.ToString(v >= 100 ? "N0" : "0.0", C);
    public string Driver => d.Driver;
    public string About { get; } = DriverDelayViewModel.About(d.Driver);
    public string Max => Us(d.MaxUs);
    public string Long => d.Long.ToString("N0", C);
    public string Average => d.DpcCount + d.IsrCount == 0 ? "—" : Us((d.DpcTotalUs + d.IsrTotalUs) / (d.DpcCount + d.IsrCount));
    public string Count => (d.DpcCount + d.IsrCount).ToString("N0", C);
    public string Cpu => (d.CpuShare(seconds) * 100).ToString("0.00", C) + " %";
}

/// <summary>Sound crackles, the mouse or the picture hitches: finds the driver that keeps the processor for too long.</summary>
public sealed class DriverDelayViewModel : PageViewModel
{
    private CancellationTokenSource? _run;
    private DpcReport? _report;
    private string _status = "";
    private double _percent;
    private int _duration = 1;

    public DriverDelayViewModel(MainViewModel main) : base(main)
    {
        StartCommand = new RelayCommand(() => _ = MeasureAsync(), () => !Running && Elevated);
        StopCommand = new RelayCommand(() => _run?.Cancel(), () => Running);
    }

    public RelayCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand RestartAdminCommand => Main.Overview.RestartElevatedCommand;
    private static System.Globalization.CultureInfo C => Loc.Instance.Localizer.Culture;

    public bool Elevated => Services.Elevated;
    public bool Running => _run is not null;
    public bool Idle => !Running;
    public bool CanBegin => Idle && Elevated;
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string[] Durations => [Loc.F("dpc.seconds", 30), Loc.F("stress.minutes", 2), Loc.F("stress.minutes", 5)];
    public int Duration { get => _duration; set { if (value >= 0) Set(ref _duration, value); } }

    // ---- "now it crackled" ----
    private readonly List<DateTime> _said = [];
    private RelayCommand? _mark;
    public RelayCommand MarkCommand => _mark ??= new RelayCommand(Mark, () => Running);
    public string SaidText { get { lock (_said) return _said.Count == 0 ? "" : Loc.F("dpc.said", _said.Count); } }
    public string RunningText => Loc.T(Services.Settings.MarkerHotkey ? "dpc.running.key" : "dpc.running");

    /// <summary>By the button or the key that works everywhere.</summary>
    internal void Mark()
    {
        if (!Running) return;
        lock (_said)
        {
            // Pressed twice for the same crackle.
            if (_said.Count > 0 && (DateTime.UtcNow - _said[^1]).Duration() < TimeSpan.FromSeconds(1)) return;
            _said.Add(DateTime.UtcNow);
        }
        Raise(nameof(SaidText));
    }

    // ---- answer ----
    internal const string RunKind = "dpc";
    /// <summary>What is kept of a measurement, to see whether a change has helped.</summary>
    internal sealed record Stored(double Seconds, long Long, string Kind, string Culprit)
    {
        /// <summary>Measurements differ in length.</summary>
        public double PerMinute => Seconds <= 0 ? 0 : Long / Seconds * 60;
    }

    private DriverDelayVerdict? _verdict;
    private HeardMoments _heard = HeardMoments.None;
    private (string Driver, double Share)? _behind;
    private string _output = "";
    private bool _onBattery;
    private (DateTime AtUtc, Stored Run)? _before;

    private void Judge(DpcReport report)
    {
        _report = report;
        _heard = DriverDelays.Match(report.SaidMs, report.Delays, report.Seconds);
        _verdict = DriverDelays.Judge(report.Drivers.Select(d => new DriverDelay(d.Driver, d.MaxUs, d.Long, d.VeryLong, d.CpuShare(report.Seconds))).ToList(), report.Seconds, _heard);
        _behind = DriverDelays.IsCarrier(_verdict.Culprit) && report.Inside.TryGetValue(_verdict.Culprit, out var looks) ? DriverDelays.Behind(_verdict.Culprit, looks) : null;
    }

    /// <summary>The driver to do something about: the one at work and not the part of Windows that called it.</summary>
    private string Culprit => _behind?.Driver ?? _verdict?.Culprit ?? "";
    private bool Blames => _verdict?.Kind is "heard" or "bad" or "busy" or "warn";

    public bool HasResult => _report is not null && !Running;
    public string Kind => _verdict?.Kind switch { "ok" => "ok", "rare" or "elsewhere" => "info", "warn" or "busy" => "warn", "bad" or "heard" => "bad", _ => "none" };
    public string Badge => _verdict is { } v ? Loc.T("dpc.kind." + v.Kind) : "";
    public string Title => _verdict is { } v ? Loc.F("dpc.title." + v.Kind, Culprit) : "";
    public string Text
    {
        get
        {
            if (_verdict is not { } v || _report is not { } r) return "";
            if (v.Kind == "ok") return Loc.F("dpc.text.ok", v.MaxUs.ToString("N0", C));
            string about = About(Culprit) is { Length: > 0 } known ? known : Culprit, ms = (v.MaxUs / 1000).ToString("0.0", C);
            return v.Kind switch
            {
                "elsewhere" => Loc.F(_heard.Met == 0 ? "dpc.text.elsewhere.none" : "dpc.text.elsewhere", _heard.Said, _heard.Met),
                "heard" => Loc.F("dpc.text.heard", about, _heard.ByDriver, _heard.Said, ms),
                "busy" => Loc.F("dpc.text.busy", about, (r.Drivers.First(d => d.Driver == v.Culprit).CpuShare(r.Seconds) * 100).ToString("0", C)),
                _ => Loc.F("dpc.text." + v.Kind, about, ms, v.Times.ToString("N0", C), r.Seconds.ToString("0", C)),
            };
        }
    }
    /// <summary>Why the name differs from the one LatencyMon shows, or that the one shown is not the culprit.</summary>
    public string BehindText => !Blames || _verdict is not { } v || !DriverDelays.IsCarrier(v.Culprit) ? "" : _behind is { } b ? Loc.F("dpc.behind", v.Culprit, (b.Share * 100).ToString("0", C), b.Driver) : Loc.F("dpc.behind.unknown", v.Culprit);
    /// <summary>What the user noticed did not decide the answer; said all the same.</summary>
    public string HeardText => _heard.Said == 0 || _verdict?.Kind is "heard" or "elsewhere" ? "" : Loc.F("dpc.heard", _heard.Said, _heard.Met) + (_heard.Met > 0 && _heard.Chance > 0.5 ? " " + Loc.T("dpc.heard.chance") : "");
    /// <summary>Where to look when no driver is behind it: that depends on the way the sound takes.</summary>
    public string SoundText => _verdict?.Kind is "ok" or "rare" or "elsewhere" ? Loc.T("dpc.sound" + (_output.Length > 0 ? "." + _output : "")) : "";
    public string BatteryText => _onBattery && Blames ? Loc.T("dpc.battery") : "";
    public string BeforeText => _before is { } b && _report is { } r ? Loc.F("dpc.before", b.AtUtc.ToLocalTime().ToString("g", C), b.Run.PerMinute.ToString("0.#", C), Now(r).PerMinute.ToString("0.#", C)) : "";
    public string Advice => Blames ? Loc.T("dpc.advice." + DriverDelays.KindOf(Culprit)) + " " + Loc.T("dpc.advice.again") : "";
    private Stored Now(DpcReport r) => new(r.Seconds, r.Drivers.Sum(d => d.Long), _verdict?.Kind ?? "", Culprit);

    /// <summary>Finds the measurement before this one and keeps this one for the next.</summary>
    private void Remember(DpcReport report, DateTime started)
    {
        _before = null;
        if (report.Seconds < 20) return; // says too little to be compared
        try
        {
            foreach (var run in Services.Database.ListRuns(RunKind).OrderByDescending(r => r.StartedUtc))
                if (System.Text.Json.JsonSerializer.Deserialize<Stored>(run.Json) is { Seconds: > 0 } s) { _before = (run.StartedUtc, s); break; }
            Services.Database.SaveRun(RunKind, started, Title, System.Text.Json.JsonSerializer.Serialize(Now(report)));
        }
        catch (Exception) { /* the comparison is an addition */ }
    }

    /// <summary>"bluetooth", "virtual", "usb" or "" for the output that sound goes to.</summary>
    internal static string OutputOf(SoundState s) => s.Outputs.FirstOrDefault(o => o.IsDefault) switch { { Bluetooth: true } => "bluetooth", { Virtual: true } => "virtual", { Usb: true } => "usb", _ => "" };

    public List<DriverDelayRow> Rows => _report is null ? [] : _report.Drivers.Where(d => d.DpcCount + d.IsrCount > 0).Take(25).Select(d => new DriverDelayRow(d, _report.Seconds)).ToList();

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Files = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>What people know the driver by: "Realtek, Wi-Fi"; otherwise what its file says of itself. Empty when nobody knows.</summary>
    internal static string Known(string driver) => KnownDrivers.Of(driver) is { } d ? $"{d.Maker}, {Loc.T("drv.kind." + d.Kind)}" : Files.GetOrAdd(driver, About);

    /// <summary>Name and maker from the driver file itself.</summary>
    internal static string About(string driver)
    {
        try
        {
            string system = Environment.SystemDirectory;
            string? file = new[] { Path.Combine(system, "drivers", driver), Path.Combine(system, driver) }.FirstOrDefault(File.Exists);
            // Graphics and sound drivers live in the driver store.
            file ??= Directory.EnumerateDirectories(Path.Combine(system, "DriverStore", "FileRepository"), "*.inf_*").Select(d => Path.Combine(d, driver)).FirstOrDefault(File.Exists)
                ?? Directory.EnumerateDirectories(Path.Combine(system, "DriverStore", "FileRepository"), "u*.inf_*").SelectMany(Directory.EnumerateDirectories).Select(d => Path.Combine(d, driver)).FirstOrDefault(File.Exists);
            if (file is null) return "";
            var info = FileVersionInfo.GetVersionInfo(file);
            string name = info.FileDescription?.Trim() ?? "", maker = info.CompanyName?.Trim() ?? "";
            return name.Length == 0 ? maker : maker.Length == 0 || name.Contains(maker, StringComparison.OrdinalIgnoreCase) ? name : $"{name} ({maker})";
        }
        catch (Exception) { return ""; }
    }

    internal async Task MeasureAsync(TimeSpan? time = null)
    {
        if (Running) return;
        using var source = new CancellationTokenSource();
        _run = source;
        _report = null;
        Percent = 0;
        Status = "";
        (_verdict, _before) = (null, null);
        lock (_said) _said.Clear();
        Changed();
        var started = DateTime.UtcNow;
        var duration = time ?? TimeSpan.FromSeconds(Duration switch { 0 => 30, 2 => 300, _ => 120 });
        try
        {
            var progress = new Progress<double>(p => { if (Running) Percent = p * 100; });
            var measuring = Task.Run(() => DpcMonitor.Measure(duration, source.Token, progress, () => { lock (_said) return [.. _said]; }));
            _measuring = measuring;
            var report = await measuring;
            if (report.Error is not null) Status = Loc.F("dpc.failed", report.Error);
            else if (report.Seconds < 5) Status = Loc.T("dpc.tooShort");
            else if (report.TotalDpc + report.TotalIsr == 0) Status = Loc.T("dpc.empty"); // every PC has thousands; none means nothing was measured
            else
            {
                Judge(report);
                await Task.Run(() =>
                {
                    try { _output = OutputOf(Volt.Windows.Audio.SoundCheck.Look(TimeSpan.Zero)); } catch (Exception) { _output = ""; }
                    try { _onBattery = Services.SnapshotNow().Conditions.OnAcPower == false; } catch (Exception) { _onBattery = false; }
                    Remember(report, started);
                });
            }
        }
        catch (Exception ex) { Status = Loc.F("dpc.failed", ex.Message); }
        finally { _run = null; Changed(); }
    }

    private void Changed() { RaiseAll(); CommandManager.InvalidateRequerySuggested(); Main.RaiseKeysChanged(); }

    /// <summary>A made-up measurement for design checks.</summary>
    public void ShowExample(bool elsewhere = false)
    {
        var drivers = new List<DriverLatency> { new() { Driver = "dxgkrnl.sys", DpcCount = 21400, DpcTotalUs = 214_000, DpcMaxUs = 312, OwnUs = 214_000 }, new() { Driver = "HDAudBus.sys", IsrCount = 12000, IsrTotalUs = 40_000, IsrMaxUs = 41, OwnUs = 40_000 } };
        if (!elsewhere) drivers.Insert(0, new() { Driver = "ndis.sys", DpcCount = 48210, DpcTotalUs = 610_000, DpcMaxUs = 1900, StretchMaxUs = 2840, OwnUs = 600_000, Long = 6, VeryLong = 4 });
        var report = new DpcReport { Seconds = 120, Drivers = drivers, SaidMs = [20_000, 47_000, 70_000, 101_000, 112_000] };
        if (!elsewhere)
        {
            report.Delays = new[] { 18_500, 45_800, 69_000, 99_400, 110_900, 60_000 }.Select(at => new LongDelay(at, 2200, "ndis.sys")).ToList();
            report.Inside["ndis.sys"] = new() { ["Netwtw10.sys"] = 41, ["ndis.sys"] = 6 };
        }
        _output = elsewhere ? "bluetooth" : "";
        Judge(report);
        _before = (DateTime.UtcNow.AddDays(-1), new(120, 38, "bad", "Netwtw10.sys"));
        _onBattery = !elsewhere;
        Changed();
    }

    private Task? _measuring;

    /// <summary>Waits for the end: a trace belongs to Windows and not to Volt, so one that is left goes on until the PC is switched off.</summary>
    public void Shutdown()
    {
        if (_run is not { } run) return;
        run.Cancel();
        try { _measuring?.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { /* it has ended all the same */ }
    }
}
