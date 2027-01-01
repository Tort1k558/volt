using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Controls;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed class OverviewRow : ObservableObject
{
    private string _value = ValueFormatter.Missing;
    private bool _visible = true;
    /// <param name="hintKey">Text that explains the row when the mouse rests on it.</param>
    public OverviewRow(string labelKey, MetricRole role, string? deviceKey = null, string? labelText = null, string? hintKey = null)
    {
        HintKey = hintKey;
        LabelKey = labelKey;
        Role = role;
        DeviceKey = deviceKey;
        LabelText = labelText;
    }

    public string LabelKey { get; }
    public string? LabelText { get; }
    public MetricRole Role { get; }
    public string? DeviceKey { get; }
    private string? HintKey { get; }
    public string Label => LabelText ?? Loc.T(LabelKey);
    public string Hint => HintKey is null ? Label : Loc.T(HintKey);
    public bool Visible { get => _visible; set => Set(ref _visible, value); }
    public string Value { get => _value; set => Set(ref _value, value); }
    public void Refresh() => Raise(nameof(Label));
}

public sealed class OverviewCard : ObservableObject
{
    private double _bar = double.NaN;
    private string _headline = ValueFormatter.Missing;

    public string TitleKey { get; init; } = "";
    public string Name { get; init; } = "";
    public string Glyph { get; init; } = "";
    public string? DeviceKey { get; init; }
    public MetricRole HeadlineRole { get; init; }
    public ObservableCollection<OverviewRow> Rows { get; } = [];

    public bool IsStorage { get; init; }
    public string Title => Loc.T(TitleKey);
    /// <summary>Drives that Windows can write to, for the rows about free space.</summary>
    public Dictionary<string, OverviewRow> Volumes { get; } = [];
    public string Headline { get => _headline; set { if (Set(ref _headline, value)) Raise(nameof(Spoken)); } }
    /// <summary>For screen readers: the tile is one button, and its name alone would hide the reading.</summary>
    public string Spoken => string.Join(", ", new[] { Title, Name, Headline }.Where(t => t.Length > 0));
    /// <summary>0..100 for the load bar; NaN hides it.</summary>
    public double Bar { get => _bar; set { if (Set(ref _bar, value)) Raise(nameof(HasBar)); } }
    public bool HasBar => !double.IsNaN(_bar);
    /// <summary>0 blue (CPU), 1 coral (GPU), 2 green (memory), 3 violet (storage): icon badge and sparkline colour.</summary>
    public int ColorIndex { get; init; }
    private ChartSeries? _spark;
    public ChartSeries? Spark { get => _spark; set => Set(ref _spark, value); }
    public void Refresh() { Raise(nameof(Title)); Raise(nameof(Spoken)); foreach (var r in Rows) r.Refresh(); }
}

public sealed class SourceLine(string text, bool limited)
{
    public string Text { get; } = text;
    public bool Limited { get; } = limited;
    public string Symbol => Limited ? "⚠" : "✓";
}

public sealed class OverviewViewModel : PageViewModel
{
    private ChartSeries? _cpuChart, _gpuChart, _thirdChart;
    private int _cardColumns = 4, _chartColumns = 3;
    private double _chartFrom, _chartTo = 1, _cursor = double.NaN;

    public OverviewViewModel(MainViewModel main) : base(main)
    {
        RestartElevatedCommand = new RelayCommand(() => RestartElevated(), () => !Services.Elevated);
        Services.Findings.Changed += () => { if (_checked == true) Show(Services.Findings.Last!); }; // "Check again" in the list
        AdminCommand = new RelayCommand(p =>
        {
            if (p as string != "yes") Main.Settings.AlwaysAdmin = false;
            // Said "no" to Windows after all: the question stays.
            else RestartElevated(always: true);
        });
    }

    private RelayCommand? _openDevice;
    public RelayCommand OpenDeviceCommand => _openDevice ??= new RelayCommand(card =>
    {
        if (card is not OverviewCard device) return;
        if (device.IsStorage) Main.Navigate(Main.Disks);
        else
        {
            Main.Sensors.FocusDevice(device.DeviceKey);
            Main.Navigate(Main.Sensors);
        }
    });
    /// <summary>Null until the background check has ended; false when it failed. "No problems" needs a finished check.</summary>
    private bool? _checked;
    /// <summary>"Fine" is said only when everything was looked at. Missing sensors are no fault of the PC, and "needs attention" frightened for nothing.</summary>
    private string StatusKind => HasAttention ? "attention" : _checked switch { true => Unchecked.Length > 0 || AccessLimited ? "partly" : "fine", null => "checking", false => "unknown" };
    private string[] _rights = [], _left = [];
    /// <summary>What the check could not look at for other reasons than missing rights; "" when nothing is missing.</summary>
    public string Unchecked => _left.Length > 0 ? Loc.F("home.notChecked", HealthRow.Words(_left)) : "";
    /// <summary>What missing rights or the missing driver leave out, on the button that changes it. Said twice, once here and once below, it looked like two troubles.</summary>
    public string AccessText => _rights.Length > 0 ? Loc.F("home.unread", HealthRow.Words(_rights)) : Loc.T("overview.access.title");
    public string AccessStepText => _rights.Length > 0 && Step == "driver" ? Loc.T("home.unread.how") : AccessAction;
    /// <param name="limited">The button about rights and driver is there.</param>
    internal static (string[] Rights, string[] Others) Split(IEnumerable<Volt.Windows.Inventory.HealthItem> items, bool limited)
    {
        var all = items.ToLookup(i => limited && i.Key is ("access.admin" or "temp.unavailable"));
        string[] Of(bool rights) => [.. all[rights].SelectMany(Volt.Windows.Inventory.HealthOrder.UncheckedOf).Distinct()];
        return (Of(true), Of(false));
    }
    public string StatusTitle => Loc.T(StatusKind == "attention" ? "overview.attention.title" : "home." + StatusKind);
    public string StatusGlyph => StatusKind switch { "fine" or "partly" => "\uE73E", "attention" => "\uE7BA", "checking" => "\uE895", _ => "\uE9CE" };
    public string StatusBrush => StatusKind switch { "fine" or "partly" => "OkBrush", "attention" => "WarningBrush", _ => "MutedTextBrush" };
    public string StatusBack => StatusKind switch { "fine" or "partly" => "OkBgBrush", "attention" => "WarnBgBrush", _ => "NeutralBgBrush" };
    private void RaiseStatus() { foreach (string p in new[] { nameof(HasAttention), nameof(Unchecked), nameof(AccessText), nameof(AccessStepText), nameof(AllChecksText), nameof(StatusTitle), nameof(StatusGlyph), nameof(StatusBrush), nameof(StatusBack) }) Raise(p); }
    private RelayCommand? _openHealth;
    public RelayCommand OpenHealthCommand => _openHealth ??= new RelayCommand(() => Main.Navigate(Main.Health));

    public sealed record AttentionItem(string Symbol, string Text, PageViewModel Target, RelayCommand Open) : SpokenRecord;

    public ObservableCollection<AttentionItem> Attention { get; } = [];
    public bool HasAttention => Attention.Count > 0;
    /// <summary>More than these nobody reads, and the worst stand first.</summary>
    internal const int MostShown = 5;
    private int _more;
    public string AllChecksText => _more > 0 ? Loc.F("home.more", _more) : Loc.T("home.allChecks");
    private List<(string App, Volt.Core.Analysis.GameShift Shift)> _slower = [];

    /// <summary>
    /// All checks a few seconds after the start, and again when somebody looks at Home and the result is hours old: Volt runs in the
    /// tray for days. Only what needs attention is shown; everything is explained on the linked page.
    /// </summary>
    public async Task CheckAttentionAsync()
    {
        if (Services.Example) { _checked = true; RaiseStatus(); return; }
        try
        {
            var found = await Services.Findings.AskAsync(Main.SensorsReady);
            // The list of checks was opened while the sensors were starting, and its run did without them.
            if (!found.Sensors && Main.SensorsReady) found = await Services.Findings.AskAsync(true);
            _slower = await Task.Run(() =>
            {
                var slower = new List<(string App, Volt.Core.Analysis.GameShift Shift)>();
                try
                {
                    var db = Services.Database;
                    foreach (var game in db.ListFrameSessions().Where(s => s.App.Length > 0).GroupBy(s => s.App, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() >= Volt.Core.Analysis.GameShifts.FewestBefore + Volt.Core.Analysis.GameShifts.FewestAfter))
                    {
                        var runs = game.Take(40).Select(s => (Session: s, Stats: db.FrameStatsCached(s.Id))).Where(x => x.Stats is { HasData: true })
                            .Select(x => new Volt.Core.Analysis.GameRunPoint(x.Session.Id, x.Session.StartedUtc, x.Stats!.Value.DurationSeconds, x.Stats.Value.AverageFps, x.Stats.Value.Low1Fps));
                        // Something from long ago is no news any more.
                        if (Volt.Core.Analysis.GameShifts.Find(runs) is { Worse: true } shift && shift.SinceUtc > DateTime.UtcNow.AddDays(-30)) slower.Add((game.Key, shift));
                    }
                }
                catch (Exception) { }
                return slower;
            });
            Show(found);
        }
        catch (Exception)
        {
            _checked = false;
            RaiseStatus();
            // The overview must never fail because of a background check.
        }
    }

    internal void Show(Volt.Desktop.Services.HealthFindings.Result result)
    {
        Attention.Clear();
        foreach (var i in result.Items.Where(i => i.Level is Volt.Windows.Inventory.HealthLevel.Warning or Volt.Windows.Inventory.HealthLevel.Problem))
        {
            var row = new HealthRow(i);
            string target = HealthAction.HomeTarget(i);
            Attention.Add(new AttentionItem(row.Symbol, row.Title, Main.FindPage(target)!, new(() => { if (target == "nav.health") Main.Health.ShowAttention(); Main.Follow(target); })));
        }
        foreach (var (app, shift) in _slower)
            Attention.Add(new AttentionItem("⚠", Loc.F("overview.attention.slower", app, Math.Abs(shift.Change * 100).ToString("0", Loc.Instance.Localizer.Culture)), Main.Games, new(() => { Main.Games.Show(app); Main.Navigate(Main.Games); })));
        _more = Math.Max(0, Attention.Count - MostShown);
        while (Attention.Count > MostShown) Attention.RemoveAt(MostShown);
        (_rights, _left) = Split(result.Items, AccessLimited);
        _checked = true;
        RaiseStatus();
    }

    private static readonly TimeSpan Old = TimeSpan.FromHours(3);
    private void LookAgain() { if (Main.SensorsReady && !Services.Example && Services.Findings.OlderThan(Old)) _ = CheckAttentionAsync(); }
    public override void OnShown() => LookAgain();

    public ObservableCollection<OverviewCard> Cards { get; } = [];
    public ObservableCollection<SourceLine> Sources { get; } = [];
    public RelayCommand RestartElevatedCommand { get; }

    public bool Ready => Main.SensorsReady;
    /// <summary>Only while the sensors start; how often they are read afterwards stands in Settings.</summary>
    public string CollectionState => Main.SensorsReady ? "" : Loc.T("overview.starting");
    /// <summary>
    /// The next step towards all sensors. A restart as administrator alone does not help without the driver, and then the
    /// button must not offer the same once more. "again": the driver has been installed since Volt started.
    /// </summary>
    internal static string AccessStep(bool elevated, bool driverInstalled) => !elevated ? "admin" : driverInstalled ? "again" : "driver";
    private string Step => AccessStep(Services.Elevated, Volt.Windows.Sources.LhmSource.IsDriverInstalled());
    public string AccessAction => Loc.T(Step switch { "admin" => "overview.restartAdmin", "again" => "overview.access.again", _ => "overview.access.how" });
    private RelayCommand? _access;
    public RelayCommand AccessCommand => _access ??= new RelayCommand(() =>
    {
        if (Step != "driver") { RestartElevated(); return; }
        if (!Confirm.Ask(Loc.T("overview.access.driver"), MessageBoxImage.Information)) return;
        try { Process.Start(new ProcessStartInfo("https://pawnio.eu") { UseShellExecute = true }); } catch (Exception) { /* no browser */ }
        Raise(nameof(AccessAction));
    });
    public bool AccessLimited => Main.SensorsReady && !Services.KernelDriverAvailable && !Volt.Desktop.Services.AppServices.Arm;
    public string AccessHint => Loc.T(Volt.Desktop.Services.AppServices.AccessKey(Services.Elevated ? "overview.access.nodriver" : "overview.access.notelevated", Volt.Desktop.Services.AppServices.Arm));

    public ChartSeries? CpuChart { get => _cpuChart; set => Set(ref _cpuChart, value); }
    public ChartSeries? GpuChart { get => _gpuChart; set => Set(ref _gpuChart, value); }
    public ChartSeries? ThirdChart { get => _thirdChart; set => Set(ref _thirdChart, value); }
    public int CardColumns { get => _cardColumns; private set => Set(ref _cardColumns, value); }
    public int ChartColumns { get => _chartColumns; private set => Set(ref _chartColumns, value); }
    public string SourcesHeader => Loc.F("overview.sourcesCount", Sources.Count, Sources.Count(s => s.Limited));

    /// <summary>Picks the number of card and chart columns for the available width.</summary>
    public void UpdateLayout(double width)
    {
        if (width <= 0) return;
        // Keep the four primary devices balanced instead of leaving one on a third-width row.
        CardColumns = width >= 980 ? 4 : width >= 492 ? 2 : 1;
        ChartColumns = Math.Clamp((int)(width / 380), 1, 3);
    }
    public double ChartFrom { get => _chartFrom; set => Set(ref _chartFrom, value); }
    public double ChartTo { get => _chartTo; set => Set(ref _chartTo, value); }
    public double Cursor { get => _cursor; set => Set(ref _cursor, value); }

    public void OnSensorsReady()
    {
        _ = Task.Delay(4000).ContinueWith(_ => Ui(() => _ = CheckAttentionAsync()));
        BuildCards();
        BuildSources();
        Raise(nameof(Ready));
        Raise(nameof(CollectionState));
        Raise(nameof(AccessLimited)); Raise(nameof(AccessAction)); RaiseStatus();
        OnTick();
    }

    private void BuildCards()
    {
        Cards.Clear();
        var hub = Services.Hub;
        var snapshot = Services.Snapshot();

        var cpu = hub.Devices.FirstOrDefault(d => d.Kind == DeviceKind.Cpu);
        if (cpu is not null)
        {
            var card = new OverviewCard { ColorIndex = 0, TitleKey = "overview.cpu", Name = cpu.Name, Glyph = "\uE950", DeviceKey = cpu.Key, HeadlineRole = MetricRole.CpuLoadTotal };
            card.Rows.Add(new OverviewRow("overview.frequency", MetricRole.CpuFrequency, cpu.Key));
            card.Rows.Add(new OverviewRow("overview.temperature", MetricRole.CpuTemperature, cpu.Key));
            card.Rows.Add(new OverviewRow("overview.power", MetricRole.CpuPower, cpu.Key));
            card.Rows.Add(new OverviewRow("overview.limit", MetricRole.CpuPerformanceLimit, cpu.Key, hintKey: "overview.limit.hint") { Visible = false });
            Cards.Add(card);
        }

        foreach (var gpu in hub.Devices.Where(d => d.Kind == DeviceKind.Gpu))
        {
            var card = new OverviewCard { ColorIndex = 1, TitleKey = "overview.gpu", Name = gpu.Name, Glyph = "\uE7F4", DeviceKey = gpu.Key, HeadlineRole = MetricRole.GpuLoad };
            card.Rows.Add(new OverviewRow("overview.temperature", MetricRole.GpuTemperature, gpu.Key));
            card.Rows.Add(new OverviewRow("overview.hotspot", MetricRole.GpuHotspot, gpu.Key));
            card.Rows.Add(new OverviewRow("overview.power", MetricRole.GpuPower, gpu.Key));
            card.Rows.Add(new OverviewRow("overview.vram", MetricRole.GpuMemoryUsed, gpu.Key));
            card.Rows.Add(new OverviewRow("overview.frequency", MetricRole.GpuFrequency, gpu.Key));
            Cards.Add(card);
        }
        // Adapters without sensors (for example an integrated GPU) still appear, from the inventory.
        foreach (var g in snapshot.Gpus.Where(g => !hub.Devices.Any(d => d.Kind == DeviceKind.Gpu && d.Name == g.Name)))
            Cards.Add(new OverviewCard { ColorIndex = 1, TitleKey = "overview.gpu", Name = g.Name, Glyph = "\uE7F4", Headline = Loc.T("overview.nosensors") });

        var ram = new OverviewCard
        {
            ColorIndex = 2,
            TitleKey = "overview.ram",
            Name = ValueFormatter.Bytes(snapshot.RamTotalBytes, Loc.Instance.Localizer.Culture) +
                   (snapshot.RamModules.FirstOrDefault()?.ConfiguredSpeed is > 0 and var speed ? $", {speed} MT/s" : ""),
            Glyph = "\uE964", DeviceKey = "memory", HeadlineRole = MetricRole.RamUsed,
        };
        ram.Rows.Add(new OverviewRow("overview.ram.available", MetricRole.RamAvailable, "memory"));
        ram.Rows.Add(new OverviewRow("overview.commit", MetricRole.CommitUsed, "memory", hintKey: "overview.commit.hint"));
        Cards.Add(ram);

        // The size of the drives never changes; what runs out is the room on them.
        string system = Path.GetPathRoot(Environment.SystemDirectory)!;
        var disks = new OverviewCard { IsStorage = true, ColorIndex = 3, TitleKey = "overview.storage", Glyph = "\uEDA2", Name = Loc.F("overview.free.on", system.TrimEnd('\\')) };
        foreach (string root in Volumes().Select(v => v.Root).Where(v => v != system))
        {
            var row = new OverviewRow("", MetricRole.None, null, Loc.F("overview.free.on", root.TrimEnd('\\')));
            disks.Volumes[root] = row;
            disks.Rows.Add(row);
        }
        foreach (var (key, label) in DriveLabels(hub.Devices.Where(d => d.Kind == DeviceKind.Storage)))
            disks.Rows.Add(new OverviewRow("", MetricRole.DiskHealth, key, label));
        Cards.Add(disks);
        _ = ReadRoomAsync();
    }

    /// <summary>Every drive once; equal ones are numbered, because each can fail on its own.</summary>
    internal static List<(string Key, string Label)> DriveLabels(IEnumerable<DeviceInfo> drives) => drives.DistinctBy(d => d.Key).GroupBy(d => d.Name)
        .SelectMany(g => g.Select((d, i) => (d.Key, g.Count() > 1 ? $"{d.Name} ({i + 1})" : d.Name))).ToList();

    /// <summary>Built-in and removable drives with a file system. Asks Windows, not the drive, and leaves network drives alone.</summary>
    private static List<(string Root, long Free, long Total)> Volumes()
    {
        var list = new List<(string, long, long)>();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable))
            try { if (d.IsReady && d.TotalSize > 0) list.Add((d.Name, d.AvailableFreeSpace, d.TotalSize)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return list;
    }

    private int _roomTicks;
    private async Task ReadRoomAsync()
    {
        var volumes = await Task.Run(Volumes);
        if (Cards.FirstOrDefault(c => c.IsStorage) is { } card) ShowRoom(card, volumes, Path.GetPathRoot(Environment.SystemDirectory)!, Loc.Instance.Localizer.Culture);
    }

    /// <summary>Free space of the drives that are there now: a stick that was pulled out disappears, a new one gets its line.</summary>
    internal static void ShowRoom(OverviewCard card, IReadOnlyList<(string Root, long Free, long Total)> volumes, string system, System.Globalization.CultureInfo culture)
    {
        bool System(string root) => root.Equals(system, StringComparison.OrdinalIgnoreCase);
        foreach (var (root, row) in card.Volumes) row.Visible = volumes.Any(v => v.Root == root);
        foreach (var (root, free, total) in volumes)
        {
            if (System(root)) { card.Headline = ValueFormatter.Bytes(free, culture); card.Bar = 100d * (total - free) / total; continue; }
            if (!card.Volumes.TryGetValue(root, out var row))
            {
                row = new OverviewRow("", MetricRole.None, null, Loc.F("overview.free.on", root.TrimEnd('\\')));
                card.Rows.Insert(card.Volumes.Count, row); // behind the others about free space, in front of the temperatures
                card.Volumes[root] = row;
            }
            row.Value = ValueFormatter.Bytes(free, culture);
        }
    }

    /// <summary>One line for a drive: what is wrong with it, otherwise its temperature.</summary>
    internal static string DriveText(bool healthy, string health, string? temperature) => healthy && temperature is not null ? temperature : health;

    private void BuildSources()
    {
        Sources.Clear();
        foreach (var s in Services.Hub.SourceStatuses)
        {
            string detail = s.DetailKey is null ? "" : Loc.Instance.Localizer.Format(s.DetailKey, s.Detail);
            Sources.Add(new SourceLine($"{s.Name}: {detail}", s.Health != SourceHealth.Ok));
        }
        Raise(nameof(SourcesHeader));
    }

    public override void OnTick()
    {
        if (!Main.SensorsReady) return;
        if (++_roomTicks % 30 == 0) { _ = ReadRoomAsync(); LookAgain(); if (AccessLimited) { Raise(nameof(AccessAction)); Raise(nameof(AccessStepText)); } }
        Services.Findings.LookAtHeat();
        var hub = Services.Hub;
        var metrics = hub.Metrics;
        var live = hub.Live.Snapshot();
        var culture = Loc.Instance.Localizer.Culture;

        int Find(MetricRole role, string? device) =>
            Enumerable.Range(0, metrics.Count).FirstOrDefault(i => metrics[i].Role == role && (device is null || metrics[i].DeviceKey == device), -1);

        string Format(int i)
        {
            if (i < 0 || i >= live.Length) return Loc.T("status.NotSupported");
            var v = live[i];
            if (!v.HasEverReported) return Loc.T("status.Waiting");
            if (v.Status != SampleStatus.Ok) return EventText.StatusName(v.Status, Loc.Instance.Localizer);
            var m = metrics[i];
            if (m.Role == MetricRole.DiskHealth) return Loc.T(v.Value switch { 0 => "diskhealth.healthy", 1 => "diskhealth.warning", _ => "diskhealth.critical" });
            return m.Unit == Units.Megabyte ? ValueFormatter.Megabytes(v.Value, culture) : ValueFormatter.WithUnit(v.Value, m, culture);
        }

        foreach (var card in Cards)
        {
            if (card.HeadlineRole != MetricRole.None)
            {
                int h = Find(card.HeadlineRole, card.DeviceKey);
                if (card.HeadlineRole == MetricRole.RamUsed)
                {
                    int total = Find(MetricRole.RamTotal, "memory");
                    bool ok = h >= 0 && total >= 0 && live[h].Status == SampleStatus.Ok && live[total].Status == SampleStatus.Ok;
                    card.Headline = ok ? $"{ValueFormatter.Megabytes(live[h].Value, culture)} / {ValueFormatter.Megabytes(live[total].Value, culture)}" : Format(h);
                    card.Bar = ok ? live[h].Value / live[total].Value * 100 : double.NaN;
                }
                else
                {
                    card.Headline = Format(h);
                    card.Bar = h >= 0 && live[h].Status == SampleStatus.Ok ? live[h].Value : double.NaN;
                }
            }
            foreach (var row in card.Rows)
            {
                int i = Find(row.Role, row.DeviceKey);
                if (row.Role == MetricRole.None) continue; // free space, see above
                if (row.Role is MetricRole.GpuMemoryUsed or MetricRole.CommitUsed && i >= 0)
                {
                    int total = Find(row.Role == MetricRole.CommitUsed ? MetricRole.CommitLimit : MetricRole.GpuMemoryTotal, row.DeviceKey);
                    row.Value = total >= 0 && live[i].Status == SampleStatus.Ok && live[total].Status == SampleStatus.Ok
                        ? $"{ValueFormatter.Megabytes(live[i].Value, culture)} / {ValueFormatter.Megabytes(live[total].Value, culture)}"
                        : Format(i);
                }
                else if (row.Role == MetricRole.CpuPerformanceLimit)
                {
                    // Worth a line only while Windows really holds the processor back.
                    row.Visible = i >= 0 && i < live.Length && live[i].Status == SampleStatus.Ok && live[i].Value < 99.5;
                    if (row.Visible) row.Value = Format(i);
                }
                else if (row.Role == MetricRole.DiskHealth)
                {
                    int heat = Find(MetricRole.DiskTemperature, row.DeviceKey);
                    row.Value = DriveText(i >= 0 && live[i].Status == SampleStatus.Ok && live[i].Value == 0, Format(i), heat >= 0 && live[heat].Status == SampleStatus.Ok ? Format(heat) : null);
                }
                else row.Value = Format(i);
            }
        }

        // Five-minute live charts of total CPU and first GPU load.
        long now = hub.Live.LastOffsetMs;
        ChartFrom = Math.Max(0, now - Volt.Core.Sampling.LiveStore.WindowMs);
        ChartTo = Math.Max(ChartFrom + 1000, now);
        CpuChart = Live(Find(MetricRole.CpuLoadTotal, null), Loc.T("overview.chart.cpu"));
        GpuChart = Live(Find(MetricRole.GpuLoad, null), Loc.T("overview.chart.gpu"));
        // Sparklines in the tiles show the same quantity as the large number above them.
        foreach (var c in Cards)
            c.Spark = c.HeadlineRole switch
            {
                MetricRole.CpuLoadTotal => CpuChart,
                MetricRole.GpuLoad => c.DeviceKey is { } dk ? Live(Find(MetricRole.GpuLoad, dk), c.Name) : GpuChart,
                MetricRole.RamUsed => RamShare(Find(MetricRole.RamUsed, "memory"), Find(MetricRole.RamTotal, "memory"), c.Name),
                _ => null,
            };
        int temp = Find(MetricRole.CpuTemperature, null);
        ThirdChart = temp >= 0 && live[temp].OkCount > 0
            ? Live(temp, Loc.T("overview.chart.cputemp"))
            : Live(Find(MetricRole.CommitPercent, null), Loc.T("overview.chart.commit"));
        Raise(nameof(CollectionState));
    }

    private ChartSeries? RamShare(int used, int total, string title)
    {
        if (used < 0 || total < 0) return null;
        var (t, v) = Services.Hub.Live.GetWindow(used);
        double all = Services.Hub.Live.Snapshot()[total].Value;
        if (!(all > 0)) return null;
        return ChartSeries.FromRaw(title, Units.Percent, MetricKind.Load, t, v.Select(x => x / all * 100).ToArray(), (long)ChartFrom, (long)ChartTo, 3L * Services.Hub.PeriodMs, 300);
    }

    private ChartSeries? Live(int index, string title)
    {
        if (index < 0) return null;
        var (t, v) = Services.Hub.Live.GetWindow(index);
        var m = Services.Hub.Metrics[index];
        return ChartSeries.FromRaw(title, m.Unit, m.Kind, t, v, (long)ChartFrom, (long)ChartTo, 3L * Services.Hub.PeriodMs, 300);
    }

    public override void OnLanguageChanged()
    {
        if (Main.SensorsReady)
        {
            BuildCards();
            BuildSources();
            OnTick();
        }
        if (_checked == true && Services.Findings.Last is { } last) Show(last);
        base.OnLanguageChanged();
    }

    // ---- the first start ----
    /// <summary>Asked once, here, where it can be explained; not by Windows before there is a window.</summary>
    public bool AskAdmin => Services.Settings.AskAdmin && !Services.Elevated;
    public RelayCommand AdminCommand { get; }
    internal void AdminAnswered()
    {
        Raise(nameof(AskAdmin));
        Main.Update.RaiseAsk();
    }

    /// <param name="always">Volt gets the rights at every start from now on; the new copy sets that up.</param>
    private void RestartElevated(bool always = false)
    {
        if (Main.IsRecording)
        {
            MessageBox.Show(Loc.T("overview.restart.recording"), "Volt", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException();
            Process.Start(new ProcessStartInfo(exe, $"{Volt.Desktop.Services.ElevatedLauncher.AfterArgument}{Environment.ProcessId}" + (always ? " " + Volt.Desktop.Services.ElevatedLauncher.CreateArgument : "")) { UseShellExecute = true, Verb = "runas" });
            if (always) Main.Settings.AlwaysAdmin = true;
            Application.Current.Shutdown();
        }
        catch (Exception)
        {
            // The user declined the UAC prompt: keep running without elevation.
        }
    }
}
