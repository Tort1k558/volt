using System.ComponentModel;
using System.Windows.Data;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed class DriverRow(DriverEntry entry) : SpokenItem
{
    public DriverEntry Entry { get; } = entry;
    /// <summary>Windows knows some devices by their code only; the code stands in the hint and can be searched for.</summary>
    public string Device => DriverCard.DeviceTitle(Entry);
    public bool CanOpen => Entry.InstanceId.Length > 0;
    public string Class => Entry.Class;
    public string Provider => Entry.Provider;
    public string Version => Entry.Version;
    public string Date => Volt.Core.Model.DriverDates.OfWindows(Entry.Date) ? Loc.T("drivers.date.windows") : Entry.Date;
    public string Symbol => !Attention ? "✓" : Entry.Disabled ? "○" : "⚠";
    /// <summary>What is wrong, under the name of the device; empty when it works.</summary>
    public string Problem
    {
        get
        {
            if (HealthCheck.IsLeftover(Entry)) return Loc.T("drivers.leftover.short");
            var parts = new List<string>();
            if (Entry.ProblemCode != 0) parts.Add(Loc.Instance.Localizer.Has($"drivers.code.{Entry.ProblemCode}") ? Loc.T($"drivers.code.{Entry.ProblemCode}") : Loc.F("drivers.code", Entry.ProblemCode));
            if (!Entry.Signed) parts.Add(Loc.T("drivers.unsigned"));
            return string.Join(" · ", parts);
        }
    }
    public bool HasNote => Problem.Length > 0;
    public string State => HasNote ? Problem : Loc.T("drivers.ok");
    public bool Attention => Entry.NeedsAttention;
}

/// <summary>
/// Installed drivers and devices with problems as Windows reports them. No "outdated" verdicts:
/// there is no reliable open database of current driver versions.
/// </summary>
public sealed class DriversViewModel : PageViewModel
{
    private List<DriverRow> _rows = [];
    private string _search = "";
    private bool _onlyAttention;
    private bool _loading;
    private bool _loaded;

    public DriverUpdatesPanel Updates { get; }

    // ---- devices that do not work ----
    private PcMaker? _pc;
    public IReadOnlyList<DriverCard> Cards { get; private set; } = [];
    /// <summary>Above the list stands more than a window may hold: then the page scrolls.</summary>
    public bool Tall => Cards.Count > 0 || Updates.HasOffers;
    public string Leftovers { get; private set; } = "";
    public RelayCommand OpenDeviceCommand { get; }
    public RelayCommand OpenPageCommand { get; }
    public RelayCommand CopyCodeCommand { get; }

    /// <summary>The window of the device in the Device Manager, where "Driver" has "Roll Back Driver". It changes nothing by itself.</summary>
    internal static string PropertiesArguments(string instanceId) => $"devmgr.dll,DeviceProperties_RunDLL /DeviceID \"{instanceId}\"";

    private void Open(string file, string arguments = "")
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, arguments) { UseShellExecute = true }); }
        catch (Exception ex) { Main.ShowPageBanner(ex.Message); }
    }

    /// <summary>A laptop with three devices that do not work, for design checks.</summary>
    public void ShowExample()
    {
        var names = DeviceNames.Default.Value;
        static DriverEntry E(DeviceNames names, string name, int code, params string[] ids) => new(name, "", "", "", "", true, code) { Ids = ids, Identity = names.Of(ids) };
        _pc = new("Lenovo", "ThinkPad E14", "https://pcsupport.lenovo.com");
        _loaded = true;
        Rebuild([E(names, @"PCI\VEN_8086&DEV_A0F0", 28, @"PCI\VEN_8086&DEV_A0F0&SUBSYS_00748086&REV_20", @"PCI\VEN_8086&DEV_A0F0&CC_0280"), E(names, @"ACPI\INT3400", 28, @"ACPI\INT3400"),
            E(names, "USB Camera", 43, @"USB\VID_046D&PID_0825", @"USB\Class_0E&SubClass_01"), E(names, @"ROOT\SQEXTFRAMEBUFFERUMODE", 28, @"ROOT\SQExtFramebufferUmode"), .. _rows.Select(r => r.Entry).Where(e => !e.HasProblem)]);
        Updates.ShowExample();
    }

    public DriversViewModel(MainViewModel main) : base(main)
    {
        View = CollectionViewSource.GetDefaultView(_rows);
        RefreshCommand = new RelayCommand(() => _ = LoadAsync(), () => !Loading);
        Updates = new DriverUpdatesPanel(main);
        Updates.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DriverUpdatesPanel.HasOffers)) Raise(nameof(Tall)); };
        OpenDeviceCommand = new RelayCommand(id => { if (id is string { Length: > 0 } device) Open("rundll32.exe", PropertiesArguments(device)); });
        OpenPageCommand = new RelayCommand(page => { if (page is string { Length: > 0 } address) Open(address); });
        CopyCodeCommand = new RelayCommand(code =>
        {
            try { System.Windows.Clipboard.SetText((string)code!); Main.ShowBanner(Loc.T("system.copied")); }
            catch (System.Runtime.InteropServices.ExternalException) { Main.ShowBanner(Loc.T("hw.ioError")); }
        });
    }

    public ICollectionView View { get; private set; }
    public RelayCommand RefreshCommand { get; }
    public bool Loading { get => _loading; private set => Set(ref _loading, value); }

    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value)) View.Refresh(); }
    }

    public bool OnlyAttention
    {
        get => _onlyAttention;
        set { if (Set(ref _onlyAttention, value)) View.Refresh(); }
    }

    public string Summary => _rows.Count == 0 ? "" : Loc.F("drivers.summary", _rows.Count,
        Cards.Count, _rows.Count(r => !r.Entry.Signed));
    public bool AllGood => _rows.Count > 0 && !_rows.Any(r => r.Attention);

    public override void OnShown()
    {
        if (!_loaded) _ = LoadAsync();
    }

    public override void OnLanguageChanged()
    {
        if (_loaded) Rebuild(_rows.Select(r => r.Entry).ToList());
        base.OnLanguageChanged();
    }

    private async Task LoadAsync()
    {
        if (Loading) return;
        Loading = true;
        try
        {
            var entries = await Task.Run(DriverInventory.Read);
            if (entries.Any(e => e.HasProblem)) _pc ??= await Task.Run(PcMaker.Read);
            Rebuild(entries);
            _loaded = true;
        }
        catch (Exception ex)
        {
            Main.ShowPageBanner(Loc.F("drivers.failed", ErrorText.Of(ex)));
        }
        finally
        {
            Loading = false;
        }
    }

    private void Rebuild(List<DriverEntry> entries)
    {
        _rows = entries.Select(e => new DriverRow(e)).ToList();
        Cards = entries.Where(e => e.HasProblem && !HealthCheck.IsLeftover(e)).Select(e => new DriverCard(e, _pc)).ToList();
        var left = entries.Where(HealthCheck.IsLeftover).Select(e => e.Device.StartsWith(@"VMBUS\", StringComparison.OrdinalIgnoreCase) ? "Hyper-V" : e.Device.Split('\\')[^1]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Leftovers = left.Count == 0 ? "" : Loc.F("drivers.leftover", string.Join(", ", left));
        View = CollectionViewSource.GetDefaultView(_rows);
        View.Filter = o => o is DriverRow r && (!OnlyAttention || r.Attention) &&
            (Search.Length == 0 || r.Device.Contains(Search, StringComparison.OrdinalIgnoreCase) || r.Entry.Device.Contains(Search, StringComparison.OrdinalIgnoreCase) ||
             r.Provider.Contains(Search, StringComparison.OrdinalIgnoreCase) || r.Class.Contains(Search, StringComparison.OrdinalIgnoreCase));
        Raise(nameof(View));
        Raise(nameof(Summary));
        Raise(nameof(AllGood));
        foreach (string p in new[] { nameof(Cards), nameof(Tall), nameof(Leftovers) }) Raise(p);
    }
}
