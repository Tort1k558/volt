using System.Collections.ObjectModel;
using System.Diagnostics;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Drivers;

namespace Volt.Desktop.ViewModels;

public sealed class DriverOfferRow(DriverOffer offer, OfferVerdict? verdict = null) : ObservableObject
{
    public OfferVerdict Verdict { get; } = verdict ?? new("unknown", null);
    public string VerdictText => Loc.T("drvupd.is." + Verdict.Key);
    public string VerdictKind => Verdict.Kind;
    /// <summary>For which device, and what it has now: without that nobody can decide.</summary>
    public string Compared => Verdict.Now is not { } now ? Verdict.Key == "firmware" ? Loc.T("drvupd.firmware") : "" : now.Version.Length == 0 ? now.Device
        : Loc.F("drvupd.now", now.Device, now.Version, Volt.Core.Model.DriverDates.OfWindows(now.Date) ? Loc.T("drivers.date.windows") : now.Date);
    public bool HasCompared => Compared.Trim().Length > 0;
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
            // Without an answer about the present drivers the offers are shown all the same, only without a judgement.
            var mine = found.Count == 0 ? [] : await Task.Run(() => { try { return OfferJudge.ReadInstalled(); } catch (System.Management.ManagementException) { return []; } });
            foreach (var row in found.Select(o => new DriverOfferRow(o, OfferJudge.Of(o, mine))).OrderBy(r => r.Verdict.Place)) Offers.Add(row);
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
        if (!Confirm.Ask(QuestionFor(chosen))) return;
        if (!AskLift()) return;
        Busy = true;
        _cts = new CancellationTokenSource();
        try
        {
            // A restore point first: a driver can be rolled back in Device Manager, but the point covers everything.
            Status = Loc.T("opt.restorePoint.creating");
            string why = "";
            bool point = await Task.Run(() => Volt.Windows.Optimization.Maintenance.CreateRestorePoint(Loc.T("drvupd.restorePointName"), out why));
            // It was promised. Protection is switched off on many PCs, and nobody was told that there is no way back.
            if (!point && !Confirm.Ask(NoPoint(why), System.Windows.MessageBoxImage.Warning)) { Status = Loc.T("drvupd.notInstalled"); return; }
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

    internal static string NoPoint(string why) => Loc.F("drvupd.noPoint", Loc.T(why == "disabled" ? "drvupd.noPoint.off" : "drvupd.noPoint.failed"));

    internal static string QuestionFor(IReadOnlyList<DriverOfferRow> chosen)
    {
        string text = Loc.F("drvupd.installConfirm", string.Join("\n", chosen.Select(c => "• " + c.Title)));
        if (chosen.Any(c => c.Verdict.Key == "firmware")) text += "\n\n" + Loc.T("drvupd.warn.firmware");
        if (chosen.Any(c => c.Verdict.Key == "older")) text += "\n\n" + Loc.T("drvupd.warn.older");
        return text;
    }

    /// <summary>Offers of every kind, for design checks. Nothing is asked and nothing can be installed from them.</summary>
    public void ShowExample()
    {
        Offers.Clear();
        static DriverOfferRow Row(string title, string cls, string key, string device, string version, string date) =>
            new(new("", title, title.Split(" - ")[0], cls, new DateTime(2026, 5, 12), "", 24_000_000), new(key, device.Length == 0 ? null : new(device, [], version, date, 0)));
        Offers.Add(Row("Intel - net - 23.60.1.2", "Net", "missing", "Intel Corporation: Wi-Fi 6 AX201", "", ""));
        Offers.Add(Row("Realtek Semiconductor Corp. - MEDIA - 6.0.9662.1", "Media", "older", "Realtek High Definition Audio", "6.0.9788.1", "2026-10-02"));
        Offers.Add(Row("Lenovo Ltd. - Firmware - 1.0.0.52", "Firmware", "firmware", "", "", ""));
        Status = Loc.F("drvupd.found", Offers.Count);
        Raise(nameof(HasOffers));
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
