using System.Collections.ObjectModel;
using System.Globalization;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed class HealthRow(HealthItem item)
{
    public HealthItem Item { get; } = item;
    public HealthLevel Level => Item.Level;
    public string Symbol => Item.Level switch { HealthLevel.Ok => "✓", HealthLevel.Info => "ℹ", HealthLevel.Warning => "⚠", HealthLevel.Problem => "⛔", _ => "?" };
    public string LevelText => Loc.T("health.level." + Item.Level);
    public string Area => Loc.T("health.area." + Item.Area);
    public string Title => Loc.F($"health.{Item.Key}.title", Item.Args);
    public string Detail => Text("detail");
    public string Advice => Text("advice");
    public bool HasAdvice => Advice.Length > 0;
    public bool IsWarning => Item.Level is HealthLevel.Warning or HealthLevel.Problem;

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
    private string _summary = "";
    private List<HealthItem> _items = [];

    public HealthViewModel(MainViewModel main) : base(main)
    {
        RefreshCommand = new RelayCommand(() => _ = RunAsync(), () => !Busy);
    }

    public ObservableCollection<HealthRow> Rows { get; } = [];
    public RelayCommand RefreshCommand { get; }
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    public override void OnShown()
    {
        if (!_loaded && !Busy) _ = RunAsync();
    }

    private async Task RunAsync()
    {
        Busy = true;
        try
        {
            var hub = Services.Hub;
            var live = hub.Live.Snapshot();
            var diskHealth = new List<(string, int)>();
            var extra = new List<HealthItem>();
            for (int i = 0; i < hub.Metrics.Count && i < live.Length; i++)
            {
                var m = hub.Metrics[i];
                var v = live[i];
                string device = hub.Devices.FirstOrDefault(d => d.Key == m.DeviceKey)?.Name ?? m.DeviceKey;
                if (m.Role == MetricRole.DiskHealth && v.Status == SampleStatus.Ok) diskHealth.Add((device, (int)v.Value));
                if (v.Status != SampleStatus.Ok) continue;
                string t = v.Value.ToString("0", CultureInfo.InvariantCulture);
                if (m.Role == MetricRole.CpuTemperature && v.Value >= 85) extra.Add(new("temperature", "temp.cpuHigh", HealthLevel.Warning, t));
                if (m.Role == MetricRole.DiskTemperature && v.Value >= 60) extra.Add(new("temperature", "temp.diskHigh", HealthLevel.Warning, device, t));
                if (m.Role == MetricRole.GpuHotspot && v.Value >= 100) extra.Add(new("temperature", "temp.gpuHigh", HealthLevel.Warning, device, t));
            }
            if (!Services.KernelDriverAvailable) extra.Add(new("temperature", "temp.unavailable", HealthLevel.NotChecked));

            var snapshot = Services.Snapshot();
            _items = await Task.Run(() =>
            {
                List<DriverEntry>? drivers = null;
                try { drivers = DriverInventory.Read(); } catch (Exception) { }
                var list = HealthCheck.Run(snapshot, drivers, diskHealth);
                list.AddRange(extra);
                return list;
            });
            _loaded = true;
            Fill();
        }
        finally
        {
            Busy = false;
        }
    }

    private void Fill()
    {
        Rows.Clear();
        foreach (var item in _items.OrderByDescending(i => i.Level switch { HealthLevel.Problem => 4, HealthLevel.Warning => 3, HealthLevel.Info => 2, HealthLevel.NotChecked => 1, _ => 0 }))
            Rows.Add(new HealthRow(item));
        int bad = _items.Count(i => i.Level is HealthLevel.Warning or HealthLevel.Problem);
        Summary = bad == 0 ? Loc.F("health.summary.ok", _items.Count(i => i.Level == HealthLevel.Ok)) : Loc.F("health.summary.issues", bad, _items.Count);
    }

    public override void OnLanguageChanged()
    {
        if (_loaded) Fill();
        base.OnLanguageChanged();
    }
}
