using System.Collections.ObjectModel;
using System.Globalization;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed class HealthRow(HealthItem item) : SpokenItem
{
    public string? Destination => Item.Key switch
    {
        "disk.lowSpace" or "update.space" => "nav.space",
        "usb.size" => "nav.diskspeed",
        _ when Item.Key.StartsWith("print.", StringComparison.Ordinal) => null,
        _ when Item.Area == "devices" => "nav.drivers",
        _ when Item.Area == "crashes" => "nav.crashes",
        _ when Item.Area == "storage" => "nav.disks",
        _ when Item.Area == "temperature" => "nav.sensors",
        _ when Item.Key.StartsWith("ram.", StringComparison.Ordinal) => "nav.memory",
        _ when Item.Key.StartsWith("gpu.lost.", StringComparison.Ordinal) => "nav.overclock",
        _ when Item.Area is "memory" or "graphics" => "nav.system",
        _ => null,
    };
    public string ActionTitle => Destination is { } key && IsWarning ? Loc.T(key) : "";
    public HealthItem Item { get; } = item;
    public HealthLevel Level => Item.Level;
    public string Symbol => SymbolOf(Item.Level);
    internal static string SymbolOf(HealthLevel level) => level switch { HealthLevel.Ok => "✓", HealthLevel.Info => "ℹ", HealthLevel.Warning => "⚠", HealthLevel.Problem => "⛔", _ => "?" };
    public string LevelText => Loc.T("health.level." + Item.Level);
    public string Area => Loc.T("health.area." + Item.Area);
    /// <summary>A device Windows has no name for is known by its code only, for example PCI\\VEN_1022&amp;DEV_1639.</summary>
    private static bool IsCode(string name) => name.Contains('\\');
    private string[] Codes => Item.Key == "devices.problems" && Item.Args.Length > 1 ? $"{Item.Args[1]}".Split(", ").Where(IsCode).ToArray() : [];
    public string Title => Codes.Length == 0 ? Loc.F($"health.{Item.Key}.title", Item.Args)
        : Loc.F($"health.{Item.Key}.title", Item.Args[0], string.Join(", ", $"{Item.Args[1]}".Split(", ").Select(n => IsCode(n) ? Loc.T("health.devices.unknown") : n).Distinct()));
    public string Detail => Codes.Length > 0 ? Loc.F("health.devices.unknown.detail", string.Join(", ", Codes)) : Item.Reasons.Count > 0 ? string.Join("\n", Item.Reasons.Select(DiskCard.Explain)) : Text("detail");
    public string Advice => (Text("advice")) + (Item.Key is "ram.slow" or "ram.aboveCrashes" or "rebar.off" ? BiosNote.Text : "");
    public bool HasAdvice => Advice.Length > 0;
    public bool IsWarning => Item.Level is HealthLevel.Warning or HealthLevel.Problem;
    /// <summary>Pill colour: ok, info, warn, bad, none.</summary>
    public string Kind => Item.Level switch { HealthLevel.Ok => "ok", HealthLevel.Info => "info", HealthLevel.Warning => "warn", HealthLevel.Problem => "bad", _ => "none" };
    public bool HasDetails => Detail.Length > 0 || HasAdvice;
    /// <summary>Problems open by themselves; everything else shows only its one-line title.</summary>
    public bool StartExpanded => Item.Level is HealthLevel.Warning or HealthLevel.Problem;
    public string AreaGlyph => Item.Area switch
    {
        "memory" => "\uE964", "graphics" => "\uE7F4", "storage" => "\uEDA2", "power" => "\uE945", "devices" => "\uE772",
        "temperature" => "\uE9CA", "crashes" => "\uE783", _ => "\uE770",
    };

    private string Text(string part)
    {
        string key = $"health.{Item.Key}.{part}";
        return Loc.Instance.Localizer.Has(key) ? Loc.F(key, Item.Args) : "";
    }
}

/// <summary>"Is everything set up right?" — configuration checks without load.</summary>
public sealed class HealthViewModel : PageViewModel
{
    private bool _busy, _loaded;
    private string _summary = Loc.T("health.checking");
    private DateTime _checkedAt;
    private int _filter;
    public int Filter
    {
        get => _filter;
        set { if (value >= 0 && Set(ref _filter, value)) ApplyFilter(); }
    }
    public string CheckedText => _loaded ? Loc.F("health.checked", _items.Count - NotCheckedCount, _items.Count, _checkedAt) : "";
    public bool Empty => _loaded && !Busy && Rows.Count == 0;
    public int Total => _items.Count;
    private void ApplyFilter()
    {
        Rows.Clear();
        foreach (var item in _items)
        {
            bool include = Filter switch
            {
                1 => item.Level is HealthLevel.Warning or HealthLevel.Problem,
                2 => item.Level == HealthLevel.NotChecked,
                3 => item.Level == HealthLevel.Info,
                4 => item.Level == HealthLevel.Ok,
                _ => true,
            };
            if (include) Rows.Add(new(item));
        }
        Raise(nameof(Empty));
    }
    private List<HealthItem> _items = [];

    public HealthViewModel(MainViewModel main) : base(main)
    {
        OpenSectionCommand = new RelayCommand(p =>
        {
            if (p is string key && Main.FindPage(key) is { } page) Main.Navigate(page);
        });
        RefreshCommand = new RelayCommand(() => _ = RunAsync(), () => !Busy);
    }

    public ObservableCollection<HealthRow> Rows { get; } = [];
    public RelayCommand OpenSectionCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    public int ProblemCount { get; private set; }
    public int InfoCount { get; private set; }
    public int OkCount { get; private set; }
    public int NotCheckedCount { get; private set; }
    public override void OnShown()
    {
        if (!_loaded && !Busy) _ = RunAsync();
    }

    private async Task RunAsync()
    {
        Busy = true;
        Raise(nameof(Empty));
        Summary = Loc.T("health.checking");
        try
        {
            var hub = Services.Hub;
            double? limit = Main.SensorsReady ? (await Services.LimitsAsync()).Cpu : null;
            var live = hub.Live.Snapshot();
            var extra = new List<HealthItem>();
            for (int i = 0; i < hub.Metrics.Count && i < live.Length; i++)
            {
                var m = hub.Metrics[i];
                var v = live[i];
                string device = hub.Devices.FirstOrDefault(d => d.Key == m.DeviceKey)?.Name ?? m.DeviceKey;
                if (v.Status != SampleStatus.Ok) continue;
                string t = v.Value.ToString("0", CultureInfo.InvariantCulture);
                if (m.Role == MetricRole.CpuTemperature && HotNow(v.Value, limit) is { } hot) extra.Add(hot);
                if (m.Role == MetricRole.DiskTemperature)
                {
                    double own = double.NaN;
                    for (int k = 0; k < hub.Metrics.Count && k < live.Length; k++)
                        if (hub.Metrics[k].DeviceKey == m.DeviceKey && hub.Metrics[k].Name == Volt.Core.Diagnostics.DriveHeat.LimitSensor && live[k].Status == SampleStatus.Ok) own = Volt.Core.Diagnostics.DriveHeat.Limit(live[k].Value);
                    if (double.IsNaN(own)) { if (v.Value >= Volt.Core.Diagnostics.DriveHeat.Usual) extra.Add(new("temperature", "temp.diskHigh", HealthLevel.Warning, device, t)); }
                    else if (v.Value >= own - 5) extra.Add(new("temperature", "temp.diskLimit", HealthLevel.Warning, device, t, own.ToString("0", CultureInfo.InvariantCulture)));
                }
                if (m.Role == MetricRole.GpuHotspot && v.Value >= 100) extra.Add(new("temperature", "temp.gpuHigh", HealthLevel.Warning, device, t));
            }
            if (!Services.KernelDriverAvailable) extra.Add(new("temperature", Volt.Desktop.Services.AppServices.Arm ? "temp.arm" : "temp.unavailable", HealthLevel.NotChecked));

            var snapshot = await Task.Run(Services.SnapshotNow);
            _items = await Task.Run(() =>
            {
                List<DriverEntry>? drivers = null;
                try { drivers = DriverInventory.Read(); } catch (Exception) { }
                var list = HealthCheck.Run(snapshot, drivers);
                list.AddRange(extra);
                return list;
            });
            _checkedAt = DateTime.Now;
            if (!_loaded && _items.Any(i => i.Level is HealthLevel.Warning or HealthLevel.Problem)) _filter = 1;
            _loaded = true;
            Fill();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
            Summary = Loc.T("health.failed");
        }
        finally
        {
            Busy = false;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            Raise(nameof(Empty));
        }
    }

    /// <summary>85 °C are little for one processor and too much for another. Five degrees before its own limit it is worth a word.</summary>
    internal static HealthItem? HotNow(double celsius, double? limit)
    {
        string t = celsius.ToString("0", CultureInfo.InvariantCulture);
        if (limit is { } l) return celsius >= l - 5 ? new("temperature", "temp.cpuLimit", HealthLevel.Warning, t, l.ToString("0", CultureInfo.InvariantCulture)) : null;
        return celsius >= 85 ? new("temperature", "temp.cpuHigh", HealthLevel.Warning, t) : null;
    }

    private void Fill()
    {
        _items = _items.OrderByDescending(i => i.Level switch
        {
            HealthLevel.Problem => 4, HealthLevel.Warning => 3, HealthLevel.NotChecked => 2, HealthLevel.Info => 1, _ => 0
        }).ToList();
        if (_filter == 1 && !_items.Any(i => i.Level is HealthLevel.Warning or HealthLevel.Problem)) _filter = 0;
        ApplyFilter();
        int bad = _items.Count(i => i.Level is HealthLevel.Warning or HealthLevel.Problem);
        ProblemCount = bad;
        InfoCount = _items.Count(i => i.Level == HealthLevel.Info);
        OkCount = _items.Count(i => i.Level == HealthLevel.Ok);
        NotCheckedCount = _items.Count(i => i.Level == HealthLevel.NotChecked);
        int checkedCount = _items.Count - NotCheckedCount;
        foreach (string p in new[] { nameof(ProblemCount), nameof(InfoCount), nameof(OkCount), nameof(NotCheckedCount), nameof(Filter), nameof(Total), nameof(CheckedText) }) Raise(p);
        Summary = checkedCount == 0 ? Loc.T("health.noData") : bad == 0 ? Loc.F("health.summary.ok", _items.Count(i => i.Level == HealthLevel.Ok)) : Loc.F("health.summary.issues", bad, checkedCount);
        if (checkedCount > 0 && NotCheckedCount > 0) Summary += " " + Loc.F("health.summary.unchecked", NotCheckedCount);
    }

    public override void OnLanguageChanged()
    {
        if (_loaded) Fill();
        base.OnLanguageChanged();
    }
}
