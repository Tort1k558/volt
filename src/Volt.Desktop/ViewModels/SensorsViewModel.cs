using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Controls;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed class SensorRow : ObservableObject
{
    private readonly SensorsViewModel _owner;
    private string _value = "", _min = "", _avg = "", _max = "", _status = "", _last = "";
    private bool _favorite, _charted, _ok;

    public SensorRow(SensorsViewModel owner, int index, MetricInfo metric, string device, DeviceKind kind)
    {
        _owner = owner;
        Index = index;
        Metric = metric;
        _device = device;
        Kind = kind;
    }

    public int Index { get; }
    public MetricInfo Metric { get; }
    private readonly string _device;
    public string Device => Metric.DeviceKey == "memory" ? Loc.T("device.kind.Memory") : _device;
    public DeviceKind Kind { get; }
    public string Name => SensorNames.Of(Metric, Kind);
    private string _note = "";
    private bool _nearLimit;
    /// <summary>What is worth knowing about the value, for example how far it is from its limit, and the device it belongs to.</summary>
    public string About => _note.Length > 0 ? $"{_note} · {Device}" : Device;
    public bool NearLimit { get => _nearLimit; private set => Set(ref _nearLimit, value); }
    public SensorDoubt Doubt { get; private set; }

    /// <returns>True when it has become another reason to show or to hide the row.</returns>
    internal bool Judge(LiveValue v, double? limit)
    {
        var doubt = SensorNames.Doubt(Metric, Kind, v);
        double left = v.Status == SampleStatus.Ok && limit is { } l ? Math.Round(l) - Math.Round(v.Value) : double.NaN;
        string note = doubt != SensorDoubt.None ? Loc.T("sensors.why." + doubt)
            : left > 0 ? Loc.F("sensors.toLimit", $"{left:0}", $"{limit:0}") : left <= 0 ? Loc.F("sensors.atLimit", $"{limit:0}") : "";
        NearLimit = left <= 5;
        if (note != _note) { _note = note; Raise(nameof(About)); }
        if (doubt == Doubt) return false;
        Doubt = doubt;
        return true;
    }

    // Only realised rows request this binding. Never copy windows for the entire sensor catalogue.
    public ChartSeries? Trend => Ok ? _owner.GetTrend(this) : null;
    public void RefreshTrend() => Raise(nameof(Trend));
    public int Priority => Metric.Role switch
    {
        MetricRole.CpuLoadTotal => 0, MetricRole.GpuLoad => 1,
        MetricRole.RamUsed => 2, MetricRole.CpuTemperature => 3,
        MetricRole.GpuTemperature => 4, MetricRole.GpuMemoryUsed => 5,
        MetricRole.CpuLoadCore => 7, _ => 6,
    };
    private double _divisor = 1;
    private string? _unit;
    /// <summary>Unit in which the row is shown; the one that is measured and recorded stays <see cref="MetricInfo.Unit"/>.</summary>
    public string Unit => Loc.Unit(Scaled);
    /// <summary>The same before it is put into words; charts and comparisons go by this one.</summary>
    internal string Scaled => _unit ?? Metric.Unit;
    internal double Divisor => _divisor;

    /// <summary>Thousands of MB are read more easily as GB, and nobody reads a drive's speed in bytes. The largest value decides, so that all columns of a row agree.</summary>
    internal static (double Divisor, string Unit) Scale(string unit, double largest) => unit switch
    {
        Units.Megabyte when largest >= 1024 => (1024, Units.Gigabyte),
        "B/s" => (1e6, "MB/s"),
        _ => (1, unit),
    };

    internal void Show(double value, double min, double avg, double max, bool reported, System.Globalization.CultureInfo culture)
    {
        var (divisor, unit) = Scale(Metric.Unit, double.IsFinite(max) ? max : 0);
        if (unit != Scaled) { (_divisor, _unit) = (divisor, unit); Raise(nameof(Unit)); Raise(nameof(Reading)); }
        string N(double v) => divisor == 1 || !double.IsFinite(v) ? ValueFormatter.Number(v, Metric.Kind, culture) : (v / divisor).ToString("N1", culture);
        Value = !reported ? "" : Ok ? N(value) : ValueFormatter.Missing;
        Min = N(min); Avg = N(avg); Max = N(max);
    }
    public string Source => Metric.Source;

    public string Value { get => _value; set { if (Set(ref _value, value)) Raise(nameof(Reading)); } }
    /// <summary>Value with unit for the large tiles.</summary>
    public string Reading => $"{Value} {Unit}";
    public string DeviceTitle => Metric.DeviceKey == "memory" ? "" : Device;
    public string Min { get => _min; set => Set(ref _min, value); }
    public string Avg { get => _avg; set => Set(ref _avg, value); }
    public string Max { get => _max; set => Set(ref _max, value); }
    public string Status { get => _status; set { if (Set(ref _status, value)) Raise(nameof(Details)); } }
    public string Last { get => _last; set { if (Set(ref _last, value)) Raise(nameof(Details)); } }
    public bool Ok { get => _ok; set { if (Set(ref _ok, value)) Raise(nameof(Details)); } }
    /// <summary>There is nothing to see here; hidden by "Only with data".</summary>
    public bool Unavailable => Doubt != SensorDoubt.None;

    public bool IsFavorite
    {
        get => _favorite;
        set { if (Set(ref _favorite, value)) _owner.OnFavoriteChanged(this); }
    }

    public bool IsCharted
    {
        get => _charted;
        set
        {
            if (value == _charted) return;
            if (value && !_owner.CanChartMore) { Raise(); return; }
            _charted = value;
            Raise();
            _owner.OnChartedChanged(Unavailable);
            if (value) _owner.ShowCharts = true;
        }
    }

    public bool CanToggleChart => IsCharted || _owner.CanChartMore;
    internal void RefreshChartLimit() => Raise(nameof(CanToggleChart));
    internal void LoadFavorite(bool favorite) => _favorite = favorite;
    internal void SetChartedSilently(bool value) { _charted = value; Raise(nameof(IsCharted)); }
    /// <summary>Source, state and time of the last value, shown as a tooltip instead of three more columns.</summary>
    public string Details => $"{Device} · {Metric.Name}\n{(SensorNames.Hint(Metric, Kind) is { Length: > 0 } hint ? hint + "\n" : "")}{Loc.T("sensors.col.source")}: {Source}\n{Loc.T("sensors.col.status")}: {Status}\n{Loc.T("sensors.col.last")}: {Last}";
    public void RefreshLabels() { Raise(nameof(Name)); Raise(nameof(Device)); Raise(nameof(About)); Raise(nameof(Details)); }
}

/// <summary>An entry of the device picker (null key = all sensors).</summary>
public sealed class SensorDevice(string? key, string name, DeviceKind kind, int count) : ObservableObject
{
    public string? Key { get; } = key;
    public string Name => Key is null ? Loc.T("sensors.allDevices") : Key == "memory" ? Loc.T("device.kind.Memory") : name;
    internal void RefreshLabels() { Raise(nameof(Name)); Raise(nameof(KindText)); }
    public DeviceKind Kind { get; } = kind;
    public int Count { get; } = count;
    public string KindText => Key is null ? "" : Loc.T("device.kind." + Kind);
    public bool HasKind => Key is not null;
    public string Glyph => Key is null ? "\uE9D9" : Kind switch
    {
        DeviceKind.Cpu => "\uE950", DeviceKind.Gpu => "\uE7F4", DeviceKind.Memory => "\uE964", DeviceKind.Storage => "\uEDA2",
        DeviceKind.Network => "\uE968", DeviceKind.Battery => "\uE83F", _ => "\uE772",
    };
}

public sealed class SensorsViewModel : PageViewModel
{
    private SensorDevice? _selectedDevice;
    public ObservableCollection<SensorDevice> Devices { get; } = [];
    public SensorDevice? SelectedDevice
    {
        get => _selectedDevice;
        set { if (Set(ref _selectedDevice, value)) Refilter(); }
    }
    public const int MaxCharts = 4;
    private readonly List<SensorRow> _rows = [];
    internal IReadOnlyList<SensorRow> AllRows => _rows;
    private string _search = "";
    private bool _onlyFavorites, _showCharts, _showStats;
    public bool ShowCharts
    {
        get => _showCharts;
        set { if (Set(ref _showCharts, value) && value && Ready) UpdateCharts(); }
    }
    public bool ShowStats { get => _showStats; set => Set(ref _showStats, value); }
    private bool _onlyWithData = true;
    private int _kind;
    /// <summary>In the order of the choices above the list; the first one is "all".</summary>
    private static readonly MetricKind[] KindChoices = [MetricKind.Temperature, MetricKind.FanSpeed, MetricKind.Power, MetricKind.Frequency, MetricKind.Voltage, MetricKind.Load];
    public List<string> Kinds => [Loc.T("sensors.kind.all"), .. KindChoices.Select(k => Loc.T("sensors.kind." + k))];
    public int KindIndex { get => _kind; set { if (value >= 0 && Set(ref _kind, value)) Refilter(); } }

    // ---- what is left out, and why ----
    private string _hiddenText = "";
    /// <summary>A sensor somebody looks for and does not find is worth a word: what is hidden among those asked for.</summary>
    public string HiddenText { get => _hiddenText; private set => Set(ref _hiddenText, value); }
    private bool _hiddenAccess;
    public bool HiddenNeedsAccess { get => _hiddenAccess; private set => Set(ref _hiddenAccess, value); }
    public RelayCommand ShowHiddenCommand { get; }
    private bool Hidden(SensorRow r) => OnlyWithData && r.Unavailable && !r.IsFavorite && !r.IsCharted;
    private bool Wanted(SensorRow r) => (!OnlyFavorites || r.IsFavorite) && (KindIndex == 0 || r.Metric.Kind == KindChoices[KindIndex - 1]) &&
        (SelectedDevice?.Key is null || r.Metric.DeviceKey == SelectedDevice.Key) &&
        SensorNames.Matches(Search, r.Name, r.Metric.Name, r.Device, r.Source, Loc.T("metric.kind." + r.Metric.Kind));

    private void Refilter()
    {
        View.Refresh();
        UpdateHidden();
    }

    private void UpdateHidden()
    {
        var hidden = _rows.Where(r => Hidden(r) && Wanted(r)).GroupBy(r => r.Doubt).OrderBy(g => g.Key).ToList();
        HiddenText = hidden.Count == 0 ? "" : Loc.F("sensors.hidden", string.Join(", ", hidden.Select(g => Loc.F("sensors.hidden." + g.Key, g.Count()))));
        HiddenNeedsAccess = !Volt.Desktop.Services.AppServices.Arm && hidden.Any(g => g.Key == SensorDoubt.Access);
    }

    /// <summary>A made-up PC for design checks and tests; null = this one.</summary>
    private LiveValue[]? _example;
    private double _from, _to = 1, _cursor = double.NaN;

    public SensorsViewModel(MainViewModel main) : base(main)
    {
        View = CollectionViewSource.GetDefaultView(_rows);
        ResetFiltersCommand = new RelayCommand(() => FocusDevice(null));
        ShowHiddenCommand = new RelayCommand(() => OnlyWithData = false);
        ResetStatsCommand = new RelayCommand(() => { Services.Hub.Live.ResetStatistics(); OnTick(); });
        ClearChartsCommand = new RelayCommand(() => { foreach (var r in _rows) r.SetChartedSilently(false); OnChartedChanged(); });
    }

    public ICollectionView View { get; private set; }
    public ObservableCollection<ChartSlot> Charts { get; } = [];
    public RelayCommand ResetFiltersCommand { get; }
    public void FocusDevice(string? key, string search = "")
    {
        SelectedDevice = Devices.FirstOrDefault(d => d.Key == key) ?? Devices.FirstOrDefault();
        OnlyFavorites = false;
        KindIndex = 0;
        OnlyWithData = search.Length == 0;
        Search = search;
    }

    public RelayCommand ResetStatsCommand { get; }
    public RelayCommand ClearChartsCommand { get; }
    public bool Ready => Main.SensorsReady;
    public bool CanChartMore => _rows.Count(r => r.IsCharted) < MaxCharts;
    public string ChartHint => Loc.F("sensors.chartHint", MaxCharts);

    public double From { get => _from; set => Set(ref _from, value); }
    public double To { get => _to; set => Set(ref _to, value); }
    public double Cursor { get => _cursor; set => Set(ref _cursor, value); }

    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value)) Refilter(); }
    }

    public bool OnlyWithData
    {
        get => _onlyWithData;
        set { if (Set(ref _onlyWithData, value)) Refilter(); }
    }

    public bool OnlyFavorites
    {
        get => _onlyFavorites;
        set { if (Set(ref _onlyFavorites, value)) Refilter(); }
    }

    public string Counts => Loc.F("sensors.counts", _rows.Count, _rows.Count(r => r.Ok), Math.Max(0, Devices.Count - 1));

    public void OnSensorsReady()
    {
        Fill(Services.Hub.Metrics, Services.Hub.Devices, Services.Settings.Favorites.ToHashSet(), Services.Settings.ChartedMetrics.ToHashSet());
        _ = Services.LimitsAsync();
        RebuildCharts();
        ShowCharts = Charts.Count > 0;
        OnTick();
    }

    private void Fill(IReadOnlyList<MetricInfo> metrics, IReadOnlyList<DeviceInfo> devices, HashSet<string> favorites, HashSet<string> charted)
    {
        _rows.Clear();
        for (int i = 0; i < metrics.Count; i++)
        {
            var m = metrics[i];
            var device = devices.FirstOrDefault(d => d.Key == m.DeviceKey);
            var row = new SensorRow(this, i, m, device?.Name ?? m.DeviceKey, device?.Kind ?? DeviceKind.Other);
            row.SetChartedSilently(charted.Contains(m.Key) && _rows.Count(r => r.IsCharted) < MaxCharts);
            _rows.Add(row);
            row.LoadFavorite(favorites.Contains(m.Key));
        }

        _rows.Sort((a, b) => a.Priority == b.Priority ? a.Index.CompareTo(b.Index) : a.Priority.CompareTo(b.Priority));
        // No grouping: grouped containers switch off row virtualisation and made the page slow.
        View = CollectionViewSource.GetDefaultView(_rows);
        View.GroupDescriptions.Clear();
        View.Filter = o => o is SensorRow r && !Hidden(r) && Wanted(r);
        Devices.Clear();
        Devices.Add(new SensorDevice(null, "", DeviceKind.Other, _rows.Count));
        int Order(DeviceKind k) => k switch { DeviceKind.Cpu => 0, DeviceKind.Gpu => 1, DeviceKind.Memory => 2, DeviceKind.Storage => 4, DeviceKind.Network => 6, _ => 5 };
        foreach (var d in devices.OrderBy(d => Order(d.Kind)).ThenBy(d => d.Name))
        {
            int count = _rows.Count(r => r.Metric.DeviceKey == d.Key);
            if (count > 0) Devices.Add(new SensorDevice(d.Key, d.Name, d.Kind, count));
        }
        _selectedDevice = Devices[0];
        Raise(nameof(SelectedDevice));
        Raise(nameof(View));
        Raise(nameof(Ready));
    }

    /// <summary>
    /// A PC with a Ryzen 7 5800X, a GeForce and a board whose connectors are half empty, with the names and the kind of values that
    /// LibreHardwareMonitor 0.9.6 delivers for them.
    /// </summary>
    public void ShowExample(bool access = true)
    {
        var devices = new List<DeviceInfo> { new("cpu", DeviceKind.Cpu, "AMD Ryzen 7 5800X"), new("gpu", DeviceKind.Gpu, "NVIDIA GeForce RTX 3070"), new("board", DeviceKind.Motherboard, "ASUS TUF B550") };
        var metrics = new List<MetricInfo>();
        var live = new List<LiveValue>();
        void Add(string device, string name, MetricKind kind, string unit, double value, MetricRole role = MetricRole.None, bool driver = true, bool ever = true)
        {
            metrics.Add(new($"{device}/{kind}/{name}", device, name, kind, unit, "LibreHardwareMonitor", role));
            live.Add(driver && !access ? new(double.NaN, SampleStatus.AccessDenied, true, double.NaN, double.NaN, double.NaN, 0, default)
                : ever ? new(value, SampleStatus.Ok, true, value, value, value, 60, DateTime.UtcNow) : new(double.NaN, SampleStatus.ReadError, true, double.NaN, double.NaN, double.NaN, 0, default));
        }
        Add("cpu", "Core (Tctl/Tdie)", MetricKind.Temperature, Units.Celsius, 87, MetricRole.CpuTemperature);
        Add("cpu", "CCD1 (Tdie)", MetricKind.Temperature, Units.Celsius, 84.5);
        Add("cpu", "Package", MetricKind.Power, Units.Watt, 118, MetricRole.CpuPower);
        Add("cpu", "Core #1 (SMU)", MetricKind.Power, Units.Watt, 11.2);
        Add("cpu", "Core #1", MetricKind.Frequency, Units.Megahertz, 4650);
        Add("cpu", "Core (SVI2 TFN)", MetricKind.Voltage, Units.Volt, 1.29);
        Add("gpu", "GPU Core", MetricKind.Temperature, Units.Celsius, 66, MetricRole.GpuTemperature, driver: false);
        Add("gpu", "GPU Hot Spot", MetricKind.Temperature, Units.Celsius, 78, MetricRole.GpuHotspot, driver: false);
        Add("gpu", "GPU Memory Junction", MetricKind.Temperature, Units.Celsius, 82, driver: false);
        Add("gpu", "GPU Fan 1", MetricKind.FanSpeed, Units.Rpm, 0, MetricRole.FanSpeed, driver: false);
        foreach (var (n, t) in new[] { (1, 38.0), (2, 41), (3, 127), (4, 82) }) Add("board", $"Temperature #{n}", MetricKind.Temperature, Units.Celsius, t);
        Add("board", "Temperature #5", MetricKind.Temperature, Units.Celsius, 0, ever: false);
        foreach (var (n, rpm) in new[] { (1, 0.0), (2, 1180), (3, 0), (4, 0) }) Add("board", $"Fan #{n}", MetricKind.FanSpeed, Units.Rpm, rpm, MetricRole.FanSpeed);
        Add("board", "CPU Fan", MetricKind.FanSpeed, Units.Rpm, 0, MetricRole.FanSpeed);
        _example = [.. live];
        Fill(metrics, devices, [], []);
        Show(_example, new(90, new Dictionary<string, double> { ["gpu"] = 93 }));
    }

    internal void OnFavoriteChanged(SensorRow row)
    {
        var list = Services.Settings.Favorites;
        list.Remove(row.Metric.Key);
        if (row.IsFavorite) list.Add(row.Metric.Key);
        Services.Settings.Save();
        if (OnlyFavorites || (OnlyWithData && row.Unavailable)) Refilter();
    }

    internal void OnChartedChanged(bool refreshFilter = true)
    {
        Services.Settings.ChartedMetrics = _rows.Where(r => r.IsCharted).Select(r => r.Metric.Key).ToList();
        Services.Settings.Save();
        RebuildCharts();
        if (refreshFilter && OnlyWithData) Refilter();
        if (Charts.Count == 0) ShowCharts = false;
    }

    private void RebuildCharts()
    {
        Charts.Clear();
        int n = 0;
        foreach (var r in _rows.Where(r => r.IsCharted)) Charts.Add(new ChartSlot(r, n++));
        Raise(nameof(CanChartMore));
        foreach (var row in _rows) row.RefreshChartLimit();
        if (Ready) UpdateCharts();
    }

    public override void OnShown() => OnTick();

    public override void OnTick()
    {
        if (_example is not null || !Main.SensorsReady) return;
        Show(Services.Hub.Live.Snapshot(), Services.Limits);
        UpdateCharts();
        foreach (var row in _rows) row.RefreshTrend();
    }

    private void Show(LiveValue[] live, Volt.Desktop.Services.TemperatureLimits limits)
    {
        bool changed = false;
        var culture = Loc.Instance.Localizer.Culture;
        var loc = Loc.Instance.Localizer;
        foreach (var row in _rows)
        {
            if (row.Index >= live.Length) continue;
            var v = live[row.Index];
            row.Ok = v.Status == SampleStatus.Ok;
            changed |= row.Judge(v, limits.Of(row.Metric));
            row.Show(v.Value, v.Min, v.Avg, v.Max, v.HasEverReported, culture);
            row.Status = !v.HasEverReported ? loc["status.Waiting"] : (row.Ok ? "✓ " : "⚠ ") + EventText.StatusName(v.Status, loc);
            row.Last = v.OkCount > 0 ? v.LastOkUtc.ToLocalTime().ToString("T", culture) : ValueFormatter.Missing;
        }
        if (changed) { if (OnlyWithData) View.Refresh(); UpdateHidden(); }
        Raise(nameof(Counts));
    }

    internal ChartSeries? GetTrend(SensorRow row)
    {
        if (_example is not null) return null;
        var hub = Services.Hub;
        var m = row.Metric;
        var (t, v) = hub.Live.GetWindow(row.Index);
        return ChartSeries.FromRaw(row.Name, m.Unit, m.Kind, t, v, (long)From, (long)To,
            3L * Math.Max(hub.PeriodMs, m.IntervalSeconds * 1000), 72);
    }

    private void UpdateCharts()
    {
        var hub = Services.Hub;
        long now = hub.Live.LastOffsetMs;
        From = Math.Max(0, now - LiveStore.WindowMs);
        To = Math.Max(From + 1000, now);
        if (!ShowCharts) return;
        foreach (var slot in Charts)
        {
            var m = hub.Metrics[slot.Row.Index];
            var (t, v) = hub.Live.GetWindow(slot.Row.Index);
            slot.Series = ChartSeries.FromRaw($"{slot.Row.Device} — {slot.Row.Name}", slot.Row.Scaled, slot.Row.Divisor == 1 ? m.Kind : MetricKind.Other, t, slot.Row.Divisor == 1 ? v : v.Select(x => x / slot.Row.Divisor).ToArray(), (long)From, (long)To,
                3L * Math.Max(hub.PeriodMs, m.IntervalSeconds * 1000), 400);
        }
    }

    public override void OnLanguageChanged()
    {
        foreach (var r in _rows) r.RefreshLabels();
        foreach (var device in Devices) device.RefreshLabels();
        // A list without its selection for a moment must not lose the choice.
        int kind = _kind;
        Raise(nameof(Kinds));
        _kind = kind;
        Raise(nameof(KindIndex));
        Refilter();
        Raise(nameof(ChartHint));
        OnTick();
        base.OnLanguageChanged();
    }
}

public sealed class ChartSlot(SensorRow row, int line) : ObservableObject
{
    private ChartSeries? _series;
    public SensorRow Row { get; } = row;
    public int Line { get; } = line;
    public ChartSeries? Series { get => _series; set => Set(ref _series, value); }
}
