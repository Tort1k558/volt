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

    // ---- answer ----
    private DriverDelayVerdict? Verdict => _report is null ? null : DriverDelays.Judge(_report.Drivers.Select(d => new DriverDelay(d.Driver, d.MaxUs, d.Long, d.VeryLong)).ToList(), _report.Seconds);
    public bool HasResult => _report is not null && !Running;
    public string Kind => Verdict?.Kind switch { "ok" => "ok", "rare" => "info", "warn" => "warn", "bad" => "bad", _ => "none" };
    public string Badge => Verdict is { } v ? Loc.T("dpc.kind." + v.Kind) : "";
    public string Title => Verdict is not { } v ? "" : Loc.F("dpc.title." + v.Kind, v.Culprit);
    public string Text => Verdict is not { } v || _report is null ? "" : v.Kind == "ok" ? Loc.F("dpc.text.ok", v.MaxUs.ToString("N0", C))
        : Loc.F("dpc.text." + v.Kind, About(v.Culprit) is { Length: > 0 } about ? about : v.Culprit, (v.MaxUs / 1000).ToString("0.0", C), v.Times.ToString("N0", C), _report.Seconds.ToString("0", C));
    public string Advice => Verdict is not { Kind: "warn" or "bad" } v ? "" : Loc.T("dpc.advice." + DriverDelays.KindOf(v.Culprit));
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
        Status = Loc.T("dpc.running");
        Changed();
        var duration = time ?? TimeSpan.FromSeconds(Duration switch { 0 => 30, 2 => 300, _ => 120 });
        try
        {
            var progress = new Progress<double>(p => { if (Running) Percent = p * 100; });
            var report = await Task.Run(() => DpcMonitor.Measure(duration, source.Token, progress));
            if (report.Error is not null) Status = Loc.F("dpc.failed", report.Error);
            else if (report.Seconds < 5) Status = Loc.T("dpc.tooShort");
            else if (report.TotalDpc + report.TotalIsr == 0) Status = Loc.T("dpc.empty"); // every PC has thousands; none means nothing was measured
            else { _report = report; Status = ""; }
        }
        catch (Exception ex) { Status = Loc.F("dpc.failed", ex.Message); }
        finally { _run = null; Changed(); }
    }

    private void Changed() { RaiseAll(); CommandManager.InvalidateRequerySuggested(); }

    /// <summary>A made-up measurement for design checks.</summary>
    public void ShowExample()
    {
        _report = new() { Seconds = 120, Drivers = [new() { Driver = "ndis.sys", DpcCount = 48210, DpcTotalUs = 610_000, DpcMaxUs = 2840, Long = 61, VeryLong = 37 }, new() { Driver = "dxgkrnl.sys", DpcCount = 21400, DpcTotalUs = 214_000, DpcMaxUs = 312 }, new() { Driver = "HDAudBus.sys", IsrCount = 12000, IsrTotalUs = 40_000, IsrMaxUs = 41 }] };
        Changed();
    }

    public void Shutdown() => _run?.Cancel();
}
