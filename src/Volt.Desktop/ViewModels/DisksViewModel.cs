using System.Collections.ObjectModel;
using System.Globalization;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed class DiskCard(DiskDetail d)
{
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
        RestartAdminCommand = new RelayCommand(() => Main.Overview.RestartElevatedCommand.Execute(null), () => !Services.Elevated);
    }

    public ObservableCollection<DiskCard> Disks { get; } = [];
    public RelayCommand RefreshCommand { get; }
    public RelayCommand RestartAdminCommand { get; }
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
        Disks.Clear();
        foreach (var d in _disks) Disks.Add(new DiskCard(d));
    }

    public override void OnLanguageChanged()
    {
        Fill();
        base.OnLanguageChanged();
    }
}
