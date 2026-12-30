using System.ComponentModel;
using System.Windows.Data;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed class DriverRow(DriverEntry entry) : SpokenItem
{
    public DriverEntry Entry { get; } = entry;
    /// <summary>Windows knows some devices by their code only; the code stands in the hint and can be searched for.</summary>
    public string Device => Entry.Device.Contains('\\') ? Loc.T("drivers.unknown") : Entry.Device;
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

    public DriversViewModel(MainViewModel main) : base(main)
    {
        View = CollectionViewSource.GetDefaultView(_rows);
        RefreshCommand = new RelayCommand(() => _ = LoadAsync(), () => !Loading);
        Updates = new DriverUpdatesPanel(main);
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
        _rows.Count(r => r.Entry.HasProblem), _rows.Count(r => !r.Entry.Signed));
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
        View = CollectionViewSource.GetDefaultView(_rows);
        View.Filter = o => o is DriverRow r && (!OnlyAttention || r.Attention) &&
            (Search.Length == 0 || r.Device.Contains(Search, StringComparison.OrdinalIgnoreCase) || r.Entry.Device.Contains(Search, StringComparison.OrdinalIgnoreCase) ||
             r.Provider.Contains(Search, StringComparison.OrdinalIgnoreCase) || r.Class.Contains(Search, StringComparison.OrdinalIgnoreCase));
        Raise(nameof(View));
        Raise(nameof(Summary));
        Raise(nameof(AllGood));
    }
}
