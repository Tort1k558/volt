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
        Device = device;
        Kind = kind;
    }

    public int Index { get; }
    public MetricInfo Metric { get; }
    public string Device { get; }
    public DeviceKind Kind { get; }
    public string Group => $"{Loc.T("device.kind." + Kind)} — {Device}";
    public string Name => Metric.Name;
    public string Unit => Metric.Unit;
    public string Source => Metric.Source;

    public string Value { get => _value; set => Set(ref _value, value); }
    public string Min { get => _min; set => Set(ref _min, value); }
    public string Avg { get => _avg; set => Set(ref _avg, value); }
    public string Max { get => _max; set => Set(ref _max, value); }
    public string Status { get => _status; set { if (Set(ref _status, value)) Raise(nameof(Details)); } }
    public string Last { get => _last; set => Set(ref _last, value); }
    public bool Ok { get => _ok; set { if (Set(ref _ok, value)) Raise(nameof(Details)); } }
    /// <summary>The source cannot deliver this metric here (no access or not supported); hidden by "Only with data".</summary>
    public bool Unavailable { get; set; }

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
            _owner.OnChartedChanged();
        }
    }

    internal void SetChartedSilently(bool value) { _charted = value; Raise(nameof(IsCharted)); }
    /// <summary>Source, state and time of the last value, shown as a tooltip instead of three more columns.</summary>
    public string Details => $"{Device}\n{Loc.T("sensors.col.source")}: {Source}\n{Loc.T("sensors.col.status")}: {Status}\n{Loc.T("sensors.col.last")}: {Last}";
    public void RefreshGroup() => Raise(nameof(Group));
}

/// <summary>An entry of the device list on the left (null key = all sensors).</summary>
public sealed class SensorDevice(string? key, string name, DeviceKind kind, int count) : ObservableObject
{
    public string? Key { get; } = key;
    public string Name { get; } = name;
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
        set { if (Set(ref _selectedDevice, value)) View.Refresh(); }
    }
    public const int MaxCharts = 4;
    private readonly List<SensorRow> _rows = [];
    private string _search = "";
    private bool _onlyFavorites;
    private bool _onlyWithData = true;
    private int _unavailable = -1;
    private double _from, _to = 1, _cursor = double.NaN;

    public SensorsViewModel(MainViewModel main) : base(main)
    {
        View = CollectionViewSource.GetDefaultView(_rows);
        ResetStatsCommand = new RelayCommand(() => { Services.Hub.Live.ResetStatistics(); OnTick(); });
        ClearChartsCommand = new RelayCommand(() => { foreach (var r in _rows) r.SetChartedSilently(false); OnChartedChanged(); });
    }

    public ICollectionView View { get; private set; }
    public ObservableCollection<ChartSlot> Charts { get; } = [];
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
        set { if (Set(ref _search, value)) View.Refresh(); }
    }

    public bool OnlyWithData
    {
        get => _onlyWithData;
        set { if (Set(ref _onlyWithData, value)) View.Refresh(); }
    }

    public bool OnlyFavorites
    {
        get => _onlyFavorites;
        set { if (Set(ref _onlyFavorites, value)) View.Refresh(); }
    }

    public string Counts => Loc.F("sensors.counts", _rows.Count, _rows.Count(r => r.Ok), Services.Hub.Devices.Count);

    public void OnSensorsReady()
    {
        var hub = Services.Hub;
        var favorites = Services.Settings.Favorites.ToHashSet();
        var charted = Services.Settings.ChartedMetrics.ToHashSet();
        if (charted.Count == 0)
        {
            foreach (var role in new[] { MetricRole.CpuLoadTotal, MetricRole.CpuTemperature, MetricRole.GpuLoad, MetricRole.CommitPercent })
            {
                var m = hub.Metrics.FirstOrDefault(x => x.Role == role);
                if (m is not null) charted.Add(m.Key);
            }
        }

        _rows.Clear();
        for (int i = 0; i < hub.Metrics.Count; i++)
        {
            var m = hub.Metrics[i];
            var device = hub.Devices.FirstOrDefault(d => d.Key == m.DeviceKey);
            var row = new SensorRow(this, i, m, device?.Name ?? m.DeviceKey, device?.Kind ?? DeviceKind.Other);
            row.SetChartedSilently(charted.Contains(m.Key) && _rows.Count(r => r.IsCharted) < MaxCharts);
            _rows.Add(row);
            if (favorites.Contains(m.Key)) row.IsFavorite = true;
        }

        // No grouping: grouped containers switch off row virtualisation and made the page slow.
        View = CollectionViewSource.GetDefaultView(_rows);
        View.GroupDescriptions.Clear();
        View.Filter = o => o is SensorRow r && (!OnlyFavorites || r.IsFavorite) && (!OnlyWithData || !r.Unavailable || r.IsFavorite || r.IsCharted) &&
            // Search looks through every device; otherwise the device chosen on the left.
            (Search.Length > 0 || SelectedDevice?.Key is null || r.Metric.DeviceKey == SelectedDevice.Key) &&
            (Search.Length == 0 || r.Name.Contains(Search, StringComparison.OrdinalIgnoreCase) || r.Device.Contains(Search, StringComparison.OrdinalIgnoreCase) || r.Source.Contains(Search, StringComparison.OrdinalIgnoreCase));
        Devices.Clear();
        Devices.Add(new SensorDevice(null, Loc.T("sensors.allDevices"), DeviceKind.Other, _rows.Count));
        int Order(DeviceKind k) => k switch { DeviceKind.Cpu => 0, DeviceKind.Gpu => 1, DeviceKind.Memory => 2, DeviceKind.Storage => 4, DeviceKind.Network => 6, _ => 5 };
        foreach (var d in hub.Devices.OrderBy(d => Order(d.Kind)).ThenBy(d => d.Name))
        {
            int count = _rows.Count(r => r.Metric.DeviceKey == d.Key);
            if (count > 0) Devices.Add(new SensorDevice(d.Key, d.Name, d.Kind, count));
        }
        _selectedDevice = Devices[0];
        Raise(nameof(SelectedDevice));
        Raise(nameof(View));
        Raise(nameof(Ready));
        OnChartedChanged();
        OnTick();
    }

    internal void OnFavoriteChanged(SensorRow row)
    {
        var list = Services.Settings.Favorites;
        list.Remove(row.Metric.Key);
        if (row.IsFavorite) list.Add(row.Metric.Key);
        Services.Settings.Save();
        if (OnlyFavorites) View.Refresh();
    }

    internal void OnChartedChanged()
    {
        Services.Settings.ChartedMetrics = _rows.Where(r => r.IsCharted).Select(r => r.Metric.Key).ToList();
        Services.Settings.Save();
        Charts.Clear();
        int n = 0;
        foreach (var r in _rows.Where(r => r.IsCharted)) Charts.Add(new ChartSlot(r.Index, n++));
        Raise(nameof(CanChartMore));
        if (Ready) UpdateCharts();
    }

    public override void OnShown() => OnTick();

    public override void OnTick()
    {
        if (!Main.SensorsReady) return;
        var live = Services.Hub.Live.Snapshot();
        var culture = Loc.Instance.Localizer.Culture;
        var loc = Loc.Instance.Localizer;
        foreach (var row in _rows)
        {
            if (row.Index >= live.Length) continue;
            var v = live[row.Index];
            var m = row.Metric;
            row.Ok = v.Status == SampleStatus.Ok;
            row.Unavailable = v.Status is SampleStatus.AccessDenied or SampleStatus.NotSupported;
            row.Value = !v.HasEverReported ? "" : row.Ok ? ValueFormatter.Number(v.Value, m.Kind, culture) : ValueFormatter.Missing;
            row.Status = !v.HasEverReported ? loc["status.Waiting"] : (row.Ok ? "✓ " : "⚠ ") + EventText.StatusName(v.Status, loc);
            row.Min = ValueFormatter.Number(v.Min, m.Kind, culture);
            row.Avg = ValueFormatter.Number(v.Avg, m.Kind, culture);
            row.Max = ValueFormatter.Number(v.Max, m.Kind, culture);
            row.Last = v.OkCount > 0 ? v.LastOkUtc.ToLocalTime().ToString("T", culture) : ValueFormatter.Missing;
        }
        int unavailable = _rows.Count(r => r.Unavailable);
        if (unavailable != _unavailable)
        {
            _unavailable = unavailable;
            if (OnlyWithData) View.Refresh();
            Raise(nameof(Counts));
        }
        UpdateCharts();
        Raise(nameof(Counts));
    }

    private void UpdateCharts()
    {
        var hub = Services.Hub;
        long now = hub.Live.LastOffsetMs;
        From = Math.Max(0, now - LiveStore.WindowMs);
        To = Math.Max(From + 1000, now);
        foreach (var slot in Charts)
        {
            var m = hub.Metrics[slot.MetricIndex];
            var (t, v) = hub.Live.GetWindow(slot.MetricIndex);
            string device = hub.Devices.FirstOrDefault(d => d.Key == m.DeviceKey)?.Name ?? "";
            slot.Series = ChartSeries.FromRaw($"{device} — {m.Name}", m.Unit, m.Kind, t, v, (long)From, (long)To,
                3L * Math.Max(hub.PeriodMs, m.IntervalSeconds * 1000), 400);
        }
    }

    public override void OnLanguageChanged()
    {
        foreach (var r in _rows) r.RefreshGroup();
        if (Ready)
        {
            View.GroupDescriptions.Clear();
            View.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SensorRow.Group)));
        }
        base.OnLanguageChanged();
    }
}

public sealed class ChartSlot(int metricIndex, int line) : ObservableObject
{
    private ChartSeries? _series;
    public int MetricIndex { get; } = metricIndex;
    public int Line { get; } = line;
    public ChartSeries? Series { get => _series; set => Set(ref _series, value); }
}
