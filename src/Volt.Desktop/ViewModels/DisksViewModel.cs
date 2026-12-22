using System.Collections.ObjectModel;
using System.Globalization;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed class DiskCard(DiskDetail d, bool elevated) : ObservableObject
{
    private string _selfTest = "";
    private double _selfTestProgress = double.NaN;
    private bool _testRunning;
    private System.Windows.Threading.DispatcherTimer? _poll;

    public bool CanSelfTest => elevated && d.DiskNumber >= 0 && d.Interface is "SATA" or "NVMe" or "ATA";
    public string SelfTestText { get => _selfTest; private set => Set(ref _selfTest, value); }
    public double SelfTestProgress { get => _selfTestProgress; private set => Set(ref _selfTestProgress, value); }
    public bool TestRunning { get => _testRunning; private set { if (Set(ref _testRunning, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); } }
    public RelayCommand ShortTestCommand => _short ??= new RelayCommand(() => _ = StartAsync(SelfTestKind.Short), () => CanSelfTest && !TestRunning);
    public RelayCommand ExtendedTestCommand => _extended ??= new RelayCommand(() => _ = StartAsync(SelfTestKind.Extended), () => CanSelfTest && !TestRunning);
    private RelayCommand? _short, _extended;

    public async Task RefreshSelfTestAsync()
    {
        if (!CanSelfTest) { SelfTestText = elevated ? Loc.T("selftest.unsupported") : Loc.T("selftest.needsAdmin"); return; }
        try
        {
            var s = await Task.Run(() => DriveSelfTest.Read(d));
            TestRunning = s.Running;
            SelfTestProgress = s.Running ? s.ProgressPercent : double.NaN;
            SelfTestText = s.Running
                ? Loc.F("selftest.running", s.ProgressPercent)
                : s.LastResultCode is null ? Loc.T("selftest.never")
                : Loc.F("selftest.last", Loc.T("selftest.result." + s.LastResult),
                    s.LastKind is { } k ? Loc.T("selftest.kind." + k) : "—",
                    s.LastPowerOnHours?.ToString("N0", C) ?? "—");
            if (s.Running && _poll is null)
            {
                _poll = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                _poll.Tick += async (_, _) => await RefreshSelfTestAsync();
                _poll.Start();
            }
            else if (!s.Running && _poll is not null)
            {
                _poll.Stop();
                _poll = null;
            }
        }
        catch (Exception ex)
        {
            SelfTestText = Loc.F("selftest.failed", ex.Message);
        }
    }

    private async Task StartAsync(SelfTestKind kind)
    {
        if (kind == SelfTestKind.Extended && System.Windows.MessageBox.Show(Loc.T("selftest.extendedConfirm"), "Volt",
                System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Information) != System.Windows.MessageBoxResult.OK) return;
        try
        {
            await Task.Run(() => DriveSelfTest.Start(d, kind));
            TestRunning = true;
            SelfTestText = Loc.F("selftest.running", 0);
            await Task.Delay(1500);
            await RefreshSelfTestAsync();
        }
        catch (Exception ex)
        {
            SelfTestText = Loc.F("selftest.failed", ex.Message);
        }
    }

    public void StopPolling() { _poll?.Stop(); _poll = null; }

    private static CultureInfo C => Loc.Instance.Localizer.Culture;
    public DiskDetail Detail => d;
    public string Title => d.Model;
    public string Subtitle => string.Join(" · ", new[] { d.Interface, d.MediaType, ValueFormatter.Bytes(d.SizeBytes, C), d.Volumes.Count > 0 ? string.Join(" ", d.Volumes) : null, d.Firmware.Length > 0 ? "FW " + d.Firmware : null }.Where(s => !string.IsNullOrEmpty(s)));
    public string Health => Loc.T("disk.health." + d.Health);
    public string HealthSymbol => d.Health switch { "healthy" => "✓", "warning" => "⚠", "critical" => "⛔", _ => "?" } + (Problems.Count > 0 && d.Health == "healthy" ? " ⚠" : "");
    public List<InfoRow> Rows
    {
        get
        {
            var rows = new List<InfoRow>();
            void Add(string key, string? value) { if (!string.IsNullOrEmpty(value)) rows.Add(new InfoRow(Loc.T(key), value)); }
            Add("disk.temperature", d.Temperature is { } t ? $"{t} °C" + (d.TemperatureMax is { } m ? $" ({Loc.F("disk.limit", m)})" : "") : null);
            Add("disk.wear", d.WearPercent is { } w ? Loc.F("disk.wearValue", w, Math.Max(0, 100 - w)) : null);
            Add("disk.hours", d.PowerOnHours is { } h ? Loc.F("disk.hoursValue", h.ToString("N0", C), (h / 24.0 / 365).ToString("0.0", C)) : null);
            if (d.Nvme is { } n)
            {
                Add("disk.written", $"{n.DataWrittenTB.ToString("0.00", C)} TB");
                Add("disk.read", $"{n.DataReadTB.ToString("0.00", C)} TB");
                Add("disk.spare", $"{n.AvailableSpare} % ({Loc.F("disk.limit", n.SpareThreshold + " %")})");
                Add("disk.unsafe", n.UnsafeShutdowns.ToString("N0", C));
                Add("disk.mediaErrors", n.MediaErrors.ToString("N0", C));
                Add("disk.powerCycles", n.PowerCycles.ToString("N0", C));
                if (n.WarningTempMinutes + n.CriticalTempMinutes > 0) Add("disk.hotMinutes", Loc.F("disk.hotValue", n.WarningTempMinutes, n.CriticalTempMinutes));
            }
            Add("disk.readErrors", d.ReadErrorsUncorrected?.ToString("N0", C));
            Add("disk.writeErrors", d.WriteErrorsUncorrected?.ToString("N0", C));
            Add("disk.latency", d.ReadLatencyMaxMs is { } r ? Loc.F("disk.latencyValue", r, d.WriteLatencyMaxMs ?? 0) : null);
            return rows;
        }
    }
    public sealed record Stat(string Label, string Value);
    /// <summary>Remaining life in percent when the drive reports wear; otherwise 100 for healthy drives (ring stays full).</summary>
    public double LifeLeft => d.WearPercent is { } w ? Math.Max(0, 100 - w) : d.Health == "healthy" ? 100 : d.Health == "warning" ? 50 : 10;
    public string LifeText => d.WearPercent is { } w ? $"{Math.Max(0, 100 - w)}%" : HealthSymbol.Trim();
    public string LifeCaption => d.WearPercent is not null ? Loc.T("disk.lifeLeft") : Health;
    public string HealthKind => HasProblems || d.Health == "warning" ? "warn" : d.Health == "critical" ? "bad" : d.Health == "healthy" ? "ok" : "none";
    /// <summary>The four numbers people look for first.</summary>
    public List<Stat> Stats
    {
        get
        {
            var list = new List<Stat>();
            if (d.Temperature is { } t) list.Add(new(Loc.T("disk.temperature"), $"{t} °C"));
            if (d.PowerOnHours is { } h) list.Add(new(Loc.T("disk.hoursShort"), Loc.F("disk.yearsShort", (h / 24.0 / 365).ToString("0.0", C))));
            if (d.Nvme is { } n) list.Add(new(Loc.T("disk.written"), $"{n.DataWrittenTB.ToString("0.0", C)} TB"));
            if (d.Nvme is { } n2) list.Add(new(Loc.T("disk.unsafe"), n2.UnsafeShutdowns.ToString("N0", C)));
            else if (d.ReadErrorsUncorrected is { } re) list.Add(new(Loc.T("disk.readErrors"), re.ToString("N0", C)));
            return list;
        }
    }
    public List<SmartAttribute> Smart => d.Smart;
    public bool HasSmart => d.Smart.Count > 0;
    public List<string> Problems
    {
        get
        {
            var list = new List<string>();
            if (d.Nvme is { HasCriticalWarning: true } n) list.Add(Loc.F("disk.problem.nvmeWarning", $"0x{n.CriticalWarning:X2}"));
            if (d.Nvme is { } nv && nv.MediaErrors > 0) list.Add(Loc.F("disk.problem.mediaErrors", nv.MediaErrors));
            if (d.Nvme is { } ns && ns.AvailableSpare <= ns.SpareThreshold) list.Add(Loc.T("disk.problem.spare"));
            if (d.WearPercent >= 90) list.Add(Loc.F("disk.problem.wear", d.WearPercent));
            if (d.PredictFailure == true) list.Add(Loc.T("disk.problem.predict"));
            foreach (var a in d.Smart.Where(a => a.Failing)) list.Add(Loc.F("disk.problem.failing", a.Id, a.Name));
            foreach (var a in d.Smart.Where(a => a.Concerning)) list.Add(Loc.F("disk.problem.counter", a.Name, a.Raw));
            if (d.ReadErrorsUncorrected > 0) list.Add(Loc.F("disk.problem.readErrors", d.ReadErrorsUncorrected));
            return list;
        }
    }
    public bool HasProblems => Problems.Count > 0;
    public string NoDetails => d.ReliabilityAvailable || d.Nvme is not null || d.Smart.Count > 0 ? "" : Loc.T("disk.needsAdmin");
}

/// <summary>Disks: health, wear, temperatures, NVMe health log and SATA SMART attributes.</summary>
public sealed class DisksViewModel : PageViewModel
{
    private bool _busy, _loaded;
    private List<DiskDetail> _disks = [];

    public DisksViewModel(MainViewModel main) : base(main)
    {
        RefreshCommand = new RelayCommand(() => _ = LoadAsync(), () => !Busy);
        SpeedCommand = new RelayCommand(p =>
        {
            if (p is not DiskCard card) return;
            Main.DiskSpeed.Choose(card.Detail.Volumes.FirstOrDefault()?[..2]);
            Main.Navigate(Main.DiskSpeed);
        });
        RestartAdminCommand = new RelayCommand(() => Main.Overview.RestartElevatedCommand.Execute(null), () => !Services.Elevated);
    }

    public ObservableCollection<DiskCard> Disks { get; } = [];
    public RelayCommand RefreshCommand { get; }
    public RelayCommand RestartAdminCommand { get; }
    public RelayCommand SpeedCommand { get; }
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    public bool NotElevated => !Services.Elevated;

    public override void OnShown()
    {
        if (!_loaded && !Busy) _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        Busy = true;
        try
        {
            _disks = await Task.Run(DiskDetails.Read);
            Fill();
            _loaded = true;
        }
        catch (Exception ex)
        {
            Main.ShowBanner(Loc.F("disk.failed", ex.Message), error: true);
        }
        finally
        {
            Busy = false;
        }
    }

    private void Fill()
    {
        foreach (var c in Disks) c.StopPolling();
        Disks.Clear();
        foreach (var d in _disks) Disks.Add(new DiskCard(d, Services.Elevated));
        foreach (var c in Disks) _ = c.RefreshSelfTestAsync();
    }

    public override void OnLanguageChanged()
    {
        Fill();
        base.OnLanguageChanged();
    }
}
