using System.Collections.ObjectModel;
using System.Diagnostics;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Drivers;

namespace Volt.Desktop.ViewModels;

public sealed class DriverOfferRow(DriverOffer offer) : ObservableObject
{
    // Nothing is preselected: Windows sometimes offers drivers older than the installed ones.
    private bool _selected;
    public DriverOffer Offer { get; } = offer;
    public bool Selected { get => _selected; set => Set(ref _selected, value); }
    public string Title => Offer.Title;
    public string Detail => string.Join(" · ", new[]
    {
        Offer.Manufacturer, Offer.DriverClass,
        Offer.Date is { } d ? d.ToString("d", Loc.Instance.Localizer.Culture) : "",
        Offer.SizeBytes > 0 ? ValueFormatter.Bytes(Offer.SizeBytes, Loc.Instance.Localizer.Culture) : "",
    }.Where(s => s.Length > 0));
}

/// <summary>Drivers → "Driver updates": search the Microsoft driver catalog and install the selected ones.</summary>
public sealed class DriverUpdatesPanel : ObservableObject
{
    private readonly MainViewModel _main;
    private bool _busy, _searched;
    private string _status = "";
    private CancellationTokenSource? _cts;

    public DriverUpdatesPanel(MainViewModel main)
    {
        _main = main;
        SearchCommand = new RelayCommand(() => _ = SearchAsync(), () => !Busy && main.Services.Elevated);
        InstallCommand = new RelayCommand(() => _ = InstallAsync(), () => !Busy && Offers.Any(o => o.Selected));
        GpuPageCommand = new RelayCommand(OpenGpuPage);
    }

    public ObservableCollection<DriverOfferRow> Offers { get; } = [];
    public RelayCommand SearchCommand { get; }
    public RelayCommand InstallCommand { get; }
    public RelayCommand GpuPageCommand { get; }
    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); } }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public bool HasOffers => Offers.Count > 0;
    public bool NeedsAdmin => !_main.Services.Elevated;
    public RelayCommand RestartAdminCommand => _main.Overview.RestartElevatedCommand;
    public bool Blocked => DriverUpdater.BlockedByPolicy();
    public string GpuName => _main.Services.Snapshot().LargestGpu()?.Name ?? "";
    public string GpuText => _main.Services.Snapshot().LargestGpu() is { } g ? Loc.F("drvupd.gpu", g.Name, g.DriverVersion, Volt.Core.Model.DriverDates.OfWindows(g.DriverDate) ? Loc.T("drivers.date.windows") : g.DriverDate) : "";

    /// <summary>When Windows Update is blocked by policy the user agrees to lift it for this operation only.</summary>
    private bool AskLift() => !Blocked || Confirm.Ask(Loc.T("drvupd.liftConfirm"));

    private async Task SearchAsync()
    {
        if (!AskLift()) return;
        Busy = true;
        Status = Loc.T("drvupd.searching");
        Offers.Clear();
        try
        {
            var found = await Task.Run(() => DriverUpdater.Search(liftBlock: true));
            foreach (var o in found) Offers.Add(new DriverOfferRow(o));
            _searched = true;
            Status = found.Count == 0 ? Loc.T("drvupd.none") : Loc.F("drvupd.found", found.Count);
        }
        catch (Exception ex)
        {
            Status = Loc.F("drvupd.failed", ErrorText.Of(ex));
        }
        finally
        {
            Busy = false;
            Raise(nameof(HasOffers));
        }
    }

    private async Task InstallAsync()
    {
        var chosen = Offers.Where(o => o.Selected).ToList();
        if (chosen.Count == 0) return;
        if (!Confirm.Ask(Loc.F("drvupd.installConfirm", string.Join("\n", chosen.Select(c => "• " + c.Title))))) return;
        if (!AskLift()) return;
        Busy = true;
        _cts = new CancellationTokenSource();
        try
        {
            // A restore point first: a driver can be rolled back in Device Manager, but the point covers everything.
            Status = Loc.T("opt.restorePoint.creating");
            await Task.Run(() => Volt.Windows.Optimization.Maintenance.CreateRestorePoint(Loc.T("drvupd.restorePointName"), out _));
            var progress = new Progress<string>(stage => Status = Loc.T("drvupd.stage." + stage));
            var (results, reboot) = await Task.Run(() => DriverUpdater.Install(chosen.Select(c => c.Offer.UpdateId).ToList(), liftBlock: true, progress, _cts.Token));
            int ok = results.Count(r => r.Succeeded);
            string failed = string.Join("; ", results.Where(r => !r.Succeeded).Select(r => $"{r.Title} (0x{r.Code})"));
            Status = Loc.F("drvupd.done", ok, results.Count) + (failed.Length > 0 ? " " + Loc.F("drvupd.someFailed", failed) : "") + (reboot ? " " + Loc.T("opt.needRestart") : "");
            foreach (var r in results.Where(r => r.Succeeded))
                if (Offers.FirstOrDefault(o => o.Offer.UpdateId == r.UpdateId) is { } row) Offers.Remove(row);
            _main.Drivers.RefreshCommand.Execute(null);
        }
        catch (Exception ex)
        {
            Status = Loc.F("drvupd.failed", ErrorText.Of(ex));
        }
        finally
        {
            Busy = false;
            Raise(nameof(HasOffers));
        }
    }

    /// <summary>Null for a card of nobody known, for example in a virtual machine: then there is no page to offer.</summary>
    internal static string? MakerPage(string card) => OverclockViewModel.AdviceKey(card)[(OverclockViewModel.AdviceKey(card).LastIndexOf('.') + 1)..] switch
    {
        "nvidia" => "https://www.nvidia.com/Download/index.aspx",
        "intel" => "https://www.intel.com/content/www/us/en/download-center/home.html",
        "amd" => "https://www.amd.com/en/support/download/drivers.html",
        _ => null,
    };
    public bool HasMakerPage => MakerPage(GpuName) is not null;

    /// <summary>The latest graphics drivers come from the vendor; this opens the vendor's official download page.</summary>
    private void OpenGpuPage()
    {
        if (MakerPage(GpuName) is not { } url) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { _main.ShowBanner(ex.Message, error: true); }
    }

    public void Refresh()
    {
        foreach (string p in new[] { nameof(NeedsAdmin), nameof(Blocked), nameof(GpuText), nameof(HasMakerPage) }) Raise(p);
        if (_searched) Raise(nameof(HasOffers));
    }
}
