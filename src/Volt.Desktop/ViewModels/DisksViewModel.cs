using System.Collections.ObjectModel;
using System.Globalization;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed class DiskCard(DiskDetail d, bool elevated) : ObservableObject
{
    private string _selfTest = "";
    private double _selfTestProgress = double.NaN;
    private bool _testRunning, _noTest;
    private System.Windows.Threading.DispatcherTimer? _poll;

    public bool CanSelfTest => elevated && !_noTest && d.DiskNumber >= 0 && d.Interface is "SATA" or "NVMe" or "ATA";
    public string SelfTestText { get => _selfTest; private set => Set(ref _selfTest, value); }
    public double SelfTestProgress { get => _selfTestProgress; private set => Set(ref _selfTestProgress, value); }
    public bool TestRunning { get => _testRunning; private set { if (Set(ref _testRunning, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); } }
    public RelayCommand ShortTestCommand => _short ??= new RelayCommand(() => _ = StartAsync(SelfTestKind.Short), () => CanSelfTest && !TestRunning);
    public RelayCommand ExtendedTestCommand => _extended ??= new RelayCommand(() => _ = StartAsync(SelfTestKind.Extended), () => CanSelfTest && !TestRunning);
    private RelayCommand? _short, _extended;

    public async Task RefreshSelfTestAsync()
    {
        if (!CanSelfTest) return;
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
        catch (NotSupportedException)
        {
            // Without its log nobody would learn how a test has ended.
            _noTest = true;
            SelfTestText = Loc.T("selftest.unsupported");
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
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
    /// <summary>Volt's own judgement in words. Windows alone calls a drive healthy that has already lost data.</summary>
    public string Health => Verdict.Settled ? Loc.T("disk.health.settled") : Loc.T(OnlyWindows ? "disk.health.windows" : "disk.health." + Verdict.Level switch { HealthLevel.Problem => "critical", HealthLevel.Warning => "warning", HealthLevel.Ok => "healthy", _ => Verdict.Unsure ? "unsure" : "unknown" });
    /// <summary>Whether to act, in one sentence. Everything else on the page is only the reason for it.</summary>
    public string Act => OnlyWindows || Verdict.Act.Length == 0 ? "" : Loc.F("disk.act." + Verdict.Act, d.Trend?.SinceUtc.ToLocalTime().ToString("d", C) ?? "");
    public bool HasAct => Act.Length > 0;
    /// <summary>Nothing speaks against the drive, but its own counters were not read: no reason for a green tick.</summary>
    private bool OnlyWindows => Verdict.Level == HealthLevel.Ok && (!d.CountersRead || d.ToldAt is not null);
    public string HealthSymbol => OnlyWindows ? "?" : Verdict.Settled ? "✓" : Verdict.Level switch { HealthLevel.Problem => "⛔", HealthLevel.Warning => "⚠", HealthLevel.Ok => "✓", _ => "?" };
    public List<InfoRow> Rows
    {
        get
        {
            var rows = new List<InfoRow>();
            void Add(string key, string? value) { if (!string.IsNullOrEmpty(value)) rows.Add(new InfoRow(Loc.T(key), value)); }
            Add("disk.temperature", d.Temperature is { } t && d.TemperatureMax is { } m ? $"{t} °C ({Loc.F("disk.limit", m)})" : null); // without a limit it stands above already
            Add("disk.wear", d.WearPercent is { } w ? Loc.F("disk.wearValue", w, Math.Max(0, 100 - w)) : d.MediaType == "SSD" && d.CountersRead ? Loc.T("disk.wearUnknown") : null);
            if (d.Link is { } link) Add("disk.link", link.State == LinkState.Full ? link.Now : Loc.F("disk.linkValue", link.Now, link.Can));
            if (d.Nvme is { } n)
            {
                Add("disk.read", Loc.Said($"{n.DataReadTB.ToString("0.00", C)} TB"));
                Add("disk.spare", $"{n.AvailableSpare} % ({Loc.F("disk.limit", n.SpareThreshold + " %")})");
                Add("disk.mediaErrors", n.MediaErrors.ToString("N0", C));
                Add("disk.powerCycles", n.PowerCycles.ToString("N0", C));
                if (n.WarningTempMinutes + n.CriticalTempMinutes > 0) Add("disk.hotMinutes", Loc.F("disk.hotValue", n.WarningTempMinutes, n.CriticalTempMinutes));
            }
            if (d.Nvme is not null) Add("disk.readErrors", d.ReadErrorsUncorrected?.ToString("N0", C)); // otherwise among the large numbers
            Add("disk.writeErrors", d.WriteErrorsUncorrected?.ToString("N0", C));
            return rows;
        }
    }
    public sealed record Stat(string Label, string Value, string? Hint = null) : SpokenRecord;
    /// <summary>Remaining life in percent when the drive reports wear; otherwise the ring is full and only its colour speaks.</summary>
    public double LifeLeft => d.WearPercent is { } w ? Math.Max(0, 100 - w) : OnlyWindows || Verdict.Level is HealthLevel.NotChecked ? 0 : 100;
    public string LifeText => d.WearPercent is { } w ? $"{Math.Max(0, 100 - w)}%" : HealthSymbol;
    public string LifeCaption => d.WearPercent is not null ? Loc.T("disk.lifeLeft") : Verdict.Settled ? Loc.T("disk.settledShort") : Loc.T(OnlyWindows ? "disk.notRead" : "disk.health." + Verdict.Level switch { HealthLevel.Problem => "critical", HealthLevel.Warning => "warningShort", HealthLevel.Ok => "healthy", _ => Verdict.Unsure ? "unsure" : "unknown" });
    public string HealthKind => OnlyWindows ? "none" : Verdict.Settled ? "info" : Verdict.Level switch { HealthLevel.Problem => "bad", HealthLevel.Warning => "warn", HealthLevel.Ok => "ok", _ => "none" };
    /// <summary>"0.0 years" says nothing about a new drive.</summary>
    internal static string UsedFor(double hours, CultureInfo culture) => hours >= 365 * 24 ? Loc.F("disk.yearsShort", (hours / 24 / 365).ToString("0.0", culture))
        : hours >= 48 ? Loc.F("disk.daysShort", (hours / 24).ToString("0", culture)) : Loc.F("disk.hoursOnly", hours.ToString("0", culture));

    /// <summary>The four numbers people look for first.</summary>
    public List<Stat> Stats
    {
        get
        {
            var list = new List<Stat>();
            if (d.Temperature is { } t) list.Add(new(Loc.T("disk.temperature"), $"{t} °C"));
            if (d.PowerOnHours is { } h) list.Add(new(Loc.T("disk.hoursShort"), UsedFor(h, C), Loc.F("disk.hoursValue", h.ToString("N0", C), (h / 24.0 / 365).ToString("0.0", C))));
            if (d.Nvme is { } n) list.Add(new(Loc.T("disk.written"), Loc.Said($"{n.DataWrittenTB.ToString("0.0", C)} TB")));
            if (d.Nvme is { } n2) list.Add(new(Loc.T("disk.unsafe"), n2.UnsafeShutdowns.ToString("N0", C), Loc.T("disk.unsafe.hint")));
            else if (d.ReadErrorsUncorrected is { } re) list.Add(new(Loc.T("disk.readErrors"), re.ToString("N0", C)));
            return list;
        }
    }
    /// <summary>Several numbers mean the same thing; one text serves them all.</summary>
    private static readonly Dictionary<string, int> SmartIds = Enumerable.Range(1, 255).GroupBy(DiskDetails.AttributeName).ToDictionary(g => g.Key, g => g.First());
    internal static string SmartTitle(string name) => SmartIds.TryGetValue(name, out int id) ? Loc.T("smart." + id) : name;
    public List<SmartAttribute> Smart => d.Smart.Select(a => a with { Name = SmartTitle(a.Name) }).ToList();
    public bool HasSmart => d.Smart.Count > 0;
    private DiskVerdict Verdict => DiskVerdict.Of(d);
    public static string Explain(DiskReason r) => Loc.F("disk.problem." + r.Key, r.Args.Select(a => a is string s ? s.StartsWith("disk.", StringComparison.Ordinal) ? Loc.T(s) : SmartTitle(ArgText.Show(s, C)) : a is DateTime t ? t.ToLocalTime().ToString("d", C) : a).ToArray());
    public List<string> Problems
    {
        get
        {
            return Verdict.Reasons.Where(r => r.Key != "unreadable").Select(Explain).ToList();
        }
    }
    /// <summary>What could not be read. It speaks against nothing, so it stands there without the sign of a warning.</summary>
    public List<string> Unread => Verdict.Reasons.Where(r => r.Key == "unreadable").Select(Explain).ToList();
    public bool HasUnread => Unread.Count > 0;
    public bool HasProblems => Problems.Count > 0;
    public string NoDetails => d.ToldAt is { } told ? Loc.F("disk.old", told.ToLocalTime().ToString("g", C)) : d.CountersRead || !elevated ? "" : Loc.T("disk.noDetails");
}

/// <summary>What keeps one drive busy, in words.</summary>
public sealed class DiskBusyCard(DiskLoad load, DiskDetail? disk, string? foreignDriver = null) : SpokenItem
{
    private static CultureInfo C => Loc.Instance.Localizer.Culture;
    public sealed record User(string Name, string Share, string Folder) : SpokenRecord;
    public string Title => Loc.F("dbusy.drive", disk is null ? $"#{load.Disk}" : disk.Volumes.Count > 0 ? string.Join(" ", disk.Volumes) : disk.Model, (load.Busy * 100).ToString("0", C), ValueFormatter.Bytes((long)load.BytesPerSecond, C));
    public List<User> Users => load.Users.Where(u => u.Share >= 0.05).Take(4).Select(u =>
        new User(FreezeReport.Friendly(u.Name.Length == 0 || u.Name is "System" ? u.Name : u.Name + ".exe") + (u.Processes > 1 ? $" × {u.Processes}" : ""), $"{(u.Share * 100).ToString("0", C)} %", u.Folder)).ToList();
    /// <summary>Only for an SSD inside the PC: sticks and hard disks may be this slow.</summary>
    internal static bool Slow(DiskLoad load, DiskDetail? disk) => disk is { MediaType: "SSD" } && disk.Interface != "USB" && load.AnswersSlowly;
    public string Advice => Slow(load, disk) ? Loc.F("dbusy.slow", load.EachMs.ToString("0.0", C)) + (foreignDriver is null ? "" : " " + Loc.F("dbusy.driver", foreignDriver)) : load.Paging ? Loc.T("dbusy.paging") : disk?.MediaType == "HDD" && load.Scattered ? Loc.T("dbusy.hdd") : Loc.T("dbusy.other");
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
        BusyCommand = new RelayCommand(() => _ = FindBusyAsync(), () => !Measuring);
        RestartAdminCommand = new RelayCommand(() => Main.Overview.RestartElevatedCommand.Execute(null), () => !Services.Elevated);
    }

    public ObservableCollection<DiskCard> Disks { get; } = [];

    // ---- what keeps a drive busy ----
    public RelayCommand BusyCommand { get; }
    public ObservableCollection<DiskBusyCard> BusyDrives { get; } = [];
    private bool _measuring;
    private double _busyProgress;
    private string _busyText = "";
    public bool Measuring { get => _measuring; private set { if (Set(ref _measuring, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); } }
    public double BusyProgress { get => _busyProgress; private set => Set(ref _busyProgress, value); }
    public string BusyText { get => _busyText; private set => Set(ref _busyText, value); }

    public async Task FindBusyAsync()
    {
        if (Measuring) return;
        if (!Services.Elevated) { BusyDrives.Clear(); BusyText = Loc.T("dbusy.needsAdmin"); return; }
        Measuring = true;
        BusyDrives.Clear();
        BusyProgress = 0;
        BusyText = Loc.T("dbusy.measuring");
        try
        {
            var progress = new Progress<double>(p => BusyProgress = p * 100);
            var loads = await Task.Run(() => Volt.Windows.Latency.DiskTracer.Measure(TimeSpan.FromSeconds(12), System.IO.Path.GetTempPath(), progress, default));
            if (_disks.Count == 0) _disks = await Task.Run(DiskDetails.Read);
            foreach (var l in loads.Where(l => l.IsBusy).OrderByDescending(l => l.Busy))
            {
                var disk = _disks.FirstOrDefault(d => d.DiskNumber == l.Disk);
                BusyDrives.Add(new(l, disk, DiskBusyCard.Slow(l, disk) ? await Task.Run(() => Volt.Windows.Inventory.ControllerDriver.Foreign(l.Disk)) : null));
            }
            BusyText = BusyDrives.Count > 0 ? "" : Loc.F("dbusy.idle", ((loads.Count == 0 ? 0 : loads.Max(l => l.Busy)) * 100).ToString("0", Loc.Instance.Localizer.Culture));
        }
        catch (Exception ex) { BusyText = Loc.F("disk.failed", ex.Message); }
        finally { Measuring = false; }
    }

    /// <summary>Two made-up drives in trouble for design checks.</summary>
    /// <param name="only">Number of the one to be shown; all when null.</param>
    public void ShowExample(string? only = null)
    {
        Disks.Clear();
        Disks.Add(new DiskCard(new DiskDetail { Model = "Example HDD 2TB", Interface = "SATA", MediaType = "HDD", SizeBytes = 2000398934016, Health = "healthy", Temperature = 38, PowerOnHours = 31000, PredictFailure = true, ReadErrorsUncorrected = 14, ReliabilityAvailable = true }, elevated: true));
        DiskDetail Old(string model, long bad, DriveTrend trend) => new() { Model = model, Interface = "SATA", MediaType = "HDD", SizeBytes = 2000398934016, Health = "healthy", Temperature = 34, PowerOnHours = 26000, PredictFailure = false, ReliabilityAvailable = true, Trend = trend,
            Smart = [new(1, "Raw Read Error Rate", 117, 99, 6, 146503128), new(5, "Reallocated Sectors Count", 100, 100, 10, bad), new(197, "Current Pending Sectors", 100, 100, 0, 0), new(199, "UDMA CRC Error Count", 200, 200, 0, 3)] };
        Disks.Add(new DiskCard(Old("Example HDD, getting worse", 24, new([new("Reallocated Sectors Count", 8, 24, DateTime.UtcNow.AddDays(-12))], false, DateTime.UtcNow.AddDays(-1))), elevated: true));
        Disks.Add(new DiskCard(Old("Example HDD, old scars", 8, new([], true, DateTime.UtcNow.AddDays(-97))), elevated: true));
        Disks.Add(new DiskCard(new DiskDetail { Model = "Example SSD 1TB", Interface = "NVMe", MediaType = "SSD", SizeBytes = 1000204886016, Health = "healthy", Temperature = 47, WearPercent = 93, PowerOnHours = 21000, ReliabilityAvailable = true }, elevated: true));
        // Two sound drives that were called failing and damaged: 100 is both what is left and the limit, and two numbers stand in one counter.
        Disks.Add(new DiskCard(new DiskDetail { Model = "Example NVMe, new", Interface = "NVMe", MediaType = "SSD", SizeBytes = 240057409536, Health = "healthy", Temperature = 36, WearPercent = 1, PowerOnHours = 900, ReliabilityAvailable = true, Nvme = new(0, 36, 100, 100, 1, 2.1, 3.4, 310, 900, 12, 0, 0, 0, 0) }, elevated: true));
        Disks.Add(new DiskCard(new DiskDetail { Model = "Example HDD, packed numbers", Interface = "SATA", MediaType = "HDD", SizeBytes = 100030242816, Health = "healthy", Temperature = 34, PowerOnHours = 11733, PredictFailure = false, ReliabilityAvailable = true,
            Smart = [new(5, DiskDetails.AttributeName(5), 100, 100, 24, 0x7D000000000), new(196, DiskDetails.AttributeName(196), 100, 100, 0, 0x1A2A0000), new(197, DiskDetails.AttributeName(197), 100, 100, 0, 0)] }, elevated: true));
        Disks.Add(new DiskCard(new DiskDetail { Model = "Example HDD, odd counter", Interface = "SATA", MediaType = "HDD", SizeBytes = 250059350016, Health = "healthy", Temperature = 35, PowerOnHours = 31200, PredictFailure = false, ReliabilityAvailable = true,
            Smart = [new(5, DiskDetails.AttributeName(5), 100, 100, 36, 0), new(197, DiskDetails.AttributeName(197), 1, 1, 0, uint.MaxValue), new(198, DiskDetails.AttributeName(198), 1, 1, 0, uint.MaxValue)] }, elevated: true));
        if (int.TryParse(only, out int number)) foreach (var other in Disks.Where((_, i) => i != number).ToList()) Disks.Remove(other);
    }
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
            Main.ShowPageBanner(Loc.F("disk.failed", ErrorText.Of(ex)));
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
