using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Gpu;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed record SlotTile(string Name, string Value, bool Occupied);
public sealed record PropertyGroup(string Title, List<InfoRow> Rows);

public sealed partial class SystemViewModel
{
    private IReadOnlyList<InfoSection> _software = [];
    private bool _readingSoftware;
    public bool ReadingSoftware { get => _readingSoftware; private set => Set(ref _readingSoftware, value); }
    public sealed record ComponentCard(InfoRow Row, InfoSection Section);
    public IReadOnlyList<ComponentCard> Cards { get; private set; } = [];
    private int _sensorCount;
    private string? _sensorDevice;
    private RelayCommand? _openSensors;
    /// <summary>The full list lives on the Sensors tab; here is only the way to it.</summary>
    public bool HasMoreSensors => _sensorCount > Live.Count;
    public string MoreSensorsText => Loc.F("hw.allSensors", _sensorCount);
    public RelayCommand OpenSensorsCommand => _openSensors ??= new RelayCommand(() =>
    {
        Main.Sensors.FocusDevice(_sensorDevice);
        Main.Navigate(Main.Sensors);
    });
    private RelayCommand? _openComponent;
    public RelayCommand OpenComponentCommand => _openComponent ??= new RelayCommand(item =>
    {
        if (item is InfoSection section) Selected = section;
    });

    private async Task LoadSoftwareAsync()
    {
        if (ReadingSoftware) return;
        ReadingSoftware = true;
        try
        {
            var loc = Loc.Instance.Localizer;
            var rows = await Task.Run(() => SoftwareInventory.Read(loc));
            var sections = new List<InfoSection>();
            foreach (var (key, glyph) in new[] { ("programs", "\uE71D"), ("processes", "\uE9D9"),
                         ("serviceList", "\uE713"), ("tasks", "\uE823"), ("libraries", "\uE8B7") })
            {
                var section = new InfoSection(loc["hw." + key], glyph, key);
                foreach (var row in rows.Where(row => row.Section == key))
                    section.Add(row.Label, row.Value, "hw.localOnly");
                if (section.Rows.Count == 0) section.Add(loc["hw.systemStatus"], loc["hw.noAccess"], "hw.localOnly");
                sections.Add(section);
            }
            _software = sections;
            // The software list can be ready before the hardware: then it waits, so the page still opens on the summary.
            if (Sections.Count > 0) ApplySearch(Selected?.Key);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine(e.GetType().Name);
            Main.ShowBanner(Loc.T("hw.error"));
        }
        finally { ReadingSoftware = false; Raise(nameof(NoMatches)); }
    }

    private string _search = "";
    private InfoSection? _selected;
    private IReadOnlyList<InfoSection> _visibleSections = [];
    private IReadOnlyList<SensorRow> _live = [];
    private IReadOnlyList<PropertyGroup> _groups = [];
    private int _liveColumns = 3;
    public int LiveColumns { get => _liveColumns; set => Set(ref _liveColumns, value); }
    public RelayCommand ClearSearchCommand { get; }
    public RelayCommand CopyValueCommand { get; }
    public IReadOnlyList<InfoSection> VisibleSections => _visibleSections;
    public IReadOnlyList<SensorRow> Live => _live;
    public IReadOnlyList<PropertyGroup> Groups => _groups;
    public bool NoMatches => !Loading && !ReadingSoftware && _loaded && _visibleSections.Count == 0;
    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value)) ApplySearch(Selected?.Key); }
    }

    public InfoSection? Selected
    {
        get => _selected;
        set
        {
            if (value is null || !Set(ref _selected, value)) return;
            ShowSection();
        }
    }

    private bool Matches(string text) => text.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase);
    private IEnumerable<InfoRow> MatchingRows(InfoSection section) => Matches(section.Title)
        ? section.Rows : section.Rows.Where(r => Matches(r.Name) || Matches(r.Value));

    private void ApplySearch(string? keep)
    {
        IEnumerable<InfoSection> sections = Sections.Concat(_software);
        _visibleSections = sections.Where(s => MatchingRows(s).Any()).ToList();
        _selected = null;
        Raise(nameof(Selected));
        Raise(nameof(VisibleSections));
        _selected = _visibleSections.FirstOrDefault(s => s.Title.Equals(Search.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? _visibleSections.FirstOrDefault(s => s.Key == keep) ?? _visibleSections.FirstOrDefault();
        Raise(nameof(Selected));
        Raise(nameof(NoMatches));
        ShowSection();
    }

    private void ShowSection()
    {
        IEnumerable<InfoRow> rows = Selected == null ? [] : MatchingRows(Selected);
        Cards = Selected?.Key == "summary" && string.IsNullOrWhiteSpace(Search)
            ? rows.Join(Sections, r => r.Target, s => s.Key, (r, s) => new ComponentCard(r, s)).ToList()
            : [];
        Raise(nameof(Cards));
        if (Cards.Count > 0) rows = rows.Where(r => !Cards.Any(c => c.Row == r));
        _groups = rows.GroupBy(r => r.Group)
            .Select(g => new PropertyGroup(Loc.T(g.Key), g.ToList())).ToList();
        Raise(nameof(Groups));
        OnTick();
    }

    public override void OnTick()
    {
        string? key = Selected?.Key;
        if (!Main.SensorsReady || key is null || !string.IsNullOrWhiteSpace(Search))
        {
            SetReadings([], 0, null);
            return;
        }

        bool Include(SensorRow r) => key switch
        {
            "summary" => r.Metric.Role is MetricRole.CpuLoadTotal or MetricRole.GpuLoad or MetricRole.RamUsed,
            "cpu" => r.Kind == DeviceKind.Cpu,
            "gpu" => r.Kind == DeviceKind.Gpu,
            "ram" => r.Kind == DeviceKind.Memory && r.Metric.Role is MetricRole.RamUsed or MetricRole.RamAvailable or MetricRole.CommitPercent,
            "storage" => r.Kind == DeviceKind.Storage && r.Metric.Role != MetricRole.DiskHealth,
            "network" => r.Kind == DeviceKind.Network,
            "battery" => r.Kind == DeviceKind.Battery,
            "board" => r.Kind == DeviceKind.Motherboard,
            "cooling" => r.Metric.Kind is MetricKind.Temperature or MetricKind.FanSpeed,
            _ => false,
        };
        var sensors = Main.Sensors;
        if (sensors.AllRows.Any(Include)) sensors.OnTick();
        var rows = sensors.AllRows.Where(r => r.Ok && Include(r)).ToList();
        var primary = rows.OrderBy(r => r.Metric.Role switch
        {
            MetricRole.CpuLoadTotal or MetricRole.GpuLoad or MetricRole.RamUsed => 0,
            MetricRole.CpuTemperature or MetricRole.GpuTemperature or MetricRole.DiskTemperature => 1,
            MetricRole.CpuPower or MetricRole.GpuPower => 2,
            MetricRole.CpuLoadCore => 4,
            _ => 3,
        }).DistinctBy(r => r.Metric.Role == MetricRole.None ? r.Name : r.Metric.Role.ToString())
          .Take(3).ToList();
        var devices = rows.Select(r => r.Metric.DeviceKey).Distinct().Take(2).ToList();
        // The summary shows three values of the whole PC; its link leads to everything.
        SetReadings(primary, key == "summary" ? sensors.AllRows.Count(r => r.Ok) : rows.Count, key != "summary" && devices.Count == 1 ? devices[0] : null);
    }

    private void SetReadings(IReadOnlyList<SensorRow> primary, int count, string? device)
    {
        if (!_live.SequenceEqual(primary)) { _live = primary; Raise(nameof(Live)); }
        _sensorDevice = device;
        if (_sensorCount == count) return;
        _sensorCount = count;
        Raise(nameof(HasMoreSensors));
        Raise(nameof(MoreSensorsText));
    }

    private void AddHardware(List<InfoSection> list, ConfigSnapshot snap, List<DeviceRow> devices)
    {
        var loc = Loc.Instance.Localizer;
        var data = HardwareDetails.Read(loc);
        var map = list.ToDictionary(s => s.Key);
        void Create(string key, string title, string glyph)
        {
            if (map.ContainsKey(key)) return;
            var section = new InfoSection(loc[title], glyph, key);
            list.Add(section);
            map.Add(key, section);
        }

        Create("topology", "hw.cores", "\uE950");
        Create("display", "system.displays", "\uE7F4");
        Create("network", "hw.network", "\uE968");
        Create("audio", "hw.audio", "\uE767");
        Create("usb", "hw.usb", "\uE88E");
        Create("cooling", "hw.cooling", "\uE9CA");
        Create("windows", "hw.windows", "\uE770");
        foreach (var device in devices)
        {
            string? section = device.Category switch
            {
                "Audio" => "audio", "USB controller" => "usb", "Storage controller" => "storage", _ => null
            };
            if (section != null) map[section].Add(loc["hw.adapter"], $"{device.Name} {device.Detail}");
        }
        foreach (var f in data.Facts) map[f.Section].Add(f.Label, f.Value, "hw.detail");
        if (map["network"].Rows.Count == 0)
            foreach (var d in devices.Where(d => d.Category == "Network")) map["network"].Add(d.Name, d.Detail);

        var ram = map["ram"];
        foreach (var m in data.Slots)
            ram.Slots.Add(new(m.Name, ValueFormatter.Bytes(m.Bytes, loc.Culture) + (m.Speed > 0 ? $" · {m.Speed} MT/s" : ""), true));
        if (data.SlotCount <= 32)
            for (int i = data.Slots.Count; i < data.SlotCount; i++) ram.Slots.Add(new(loc["hw.slot"], loc["hw.free"], false));

        bool foundSpd = false;
        if (Main.SensorsReady)
        {
            var hub = Services.Hub;
            var values = hub.Live.Snapshot();
            for (int i = 0; i < Math.Min(values.Length, hub.Metrics.Count); i++)
            {
                var m = hub.Metrics[i];
                if (values[i].Status != SampleStatus.Ok) continue;
                string? device = hub.Devices.FirstOrDefault(d => d.Key == m.DeviceKey)?.Name;
                if (m.DeviceKey.StartsWith("memory/dimm/", StringComparison.Ordinal) && m.Unit == "ns")
                {
                    if (values[i].Value > 0)
                    {
                        ram.Add($"{device} · {m.Name}", $"{values[i].Value.ToString("0.###", loc.Culture)} ns", "hw.spdTitle");
                        foundSpd = true;
                    }
                    continue;
                }
                if (m.Kind is not (MetricKind.Temperature or MetricKind.FanSpeed)) continue;
                map["cooling"].Add($"{device} · {m.Name}", ValueFormatter.WithUnit(values[i].Value, m, loc.Culture));
            }
        }
        ram.Add("SPD", loc[foundSpd ? "hw.spdHint" : Services.KernelDriverAvailable ? "hw.spdNone" : "hw.spdOff"], "hw.spdTitle");
        if (map["cooling"].Rows.Count == 0) map["cooling"].Add(loc["hw.systemStatus"], loc["hw.noCooling"]);

        try
        {
            foreach (var display in GpuFeatures.DisplayModes())
                map["display"].Add(display.Name, $"{display.Bits} bpc \u00b7 {display.Color}", "hw.detail");
            var adapters = GpuDevice.Enumerate();
            foreach (var adapter in adapters)
            {
                var gpu = map["gpu"];
                gpu.Add(adapter.Name + " · DXGI", $"{loc["system.vram"]}: {ValueFormatter.Bytes(adapter.DedicatedBytes, loc.Culture)} · {loc["hw.shared"]}: {ValueFormatter.Bytes(adapter.SharedBytes, loc.Culture)}", "hw.detail");
                if (GpuFeatures.ResizableBar(adapter) is bool bar)
                    gpu.Add("Resizable BAR · D3D12", loc[bar ? "common.yes" : "common.no"], "hw.detail");
            }
            AddDriverValues(map["gpu"], adapters);
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
        AddReference(map, snap);
    }

}
