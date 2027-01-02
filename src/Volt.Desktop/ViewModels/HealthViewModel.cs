using System.Collections.ObjectModel;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed class HealthRow(HealthItem item) : SpokenItem
{
    private readonly HealthAction? _action = HealthAction.Of(item);
    public string? Destination => _action?.Target;
    public string ActionTitle => _action is { } a ? Loc.T(a.TitleKey) : "";
    public HealthItem Item { get; } = item;
    public HealthLevel Level => Item.Level;
    public string Symbol => SymbolOf(Item.Level);
    internal static string SymbolOf(HealthLevel level) => level switch { HealthLevel.Ok => "✓", HealthLevel.Info => "ℹ", HealthLevel.Warning => "⚠", HealthLevel.Problem => "⛔", _ => "?" };
    public string LevelText => Loc.T("health.level." + Item.Level);
    public string Area => Loc.T("health.area." + Item.Area);
    /// <summary>A device Windows has no name for is known by its code only, for example PCI\\VEN_1022&amp;DEV_1639.</summary>
    private static bool IsCode(string name) => name.Contains('\\');
    private string[] Codes => Item.Key == "devices.problems" && Item.Args.Length > 1 ? $"{Item.Args[1]}".Split(", ").Where(IsCode).ToArray() : [];
    public string Title => Codes.Length == 0 ? Say(Item, $"health.{Item.Key}.title")
        : Loc.F($"health.{Item.Key}.title", Item.Args[0], string.Join(", ", $"{Item.Args[1]}".Split(", ").Select(n => IsCode(n) ? Loc.T("health.devices.unknown") : n).Distinct()));
    public string Detail => Codes.Length > 0 ? Loc.F("health.devices.unknown.detail", string.Join(", ", Codes)) : Item.Reasons.Count > 0 ? string.Join("\n", Item.Reasons.Select(DiskCard.Explain)) : Text("detail");
    public string Advice => (Text("advice")) + (Item.Key is "ram.slow" or "ram.limited" or "ram.aboveCrashes" or "rebar.off" ? BiosNote.Text : "");
    public bool HasAdvice => Advice.Length > 0;
    public bool IsWarning => Item.Level is HealthLevel.Warning or HealthLevel.Problem;
    /// <summary>Pill colour: ok, info, warn, bad, none.</summary>
    public string Kind => Item.Level switch { HealthLevel.Ok => "ok", HealthLevel.Info => "info", HealthLevel.Warning => "warn", HealthLevel.Problem => "bad", _ => "none" };
    /// <summary>"check:boot,awake" in words.</summary>
    private static string[] ArgsOf(HealthItem i) => ArgText.Show(i.Args.Length == 0 || HealthCheck.NamesIn(i.Args[0]).Length == 0 ? i.Args : [Words(HealthCheck.NamesIn(i.Args[0])), .. i.Args[1..]], Loc.Instance.Localizer.Culture);

    /// <summary>What the first argument of a finding names, as in "noname.&lt;kind&gt;"; null when it is no name.</summary>
    internal static string? NamelessOf(string key) => key switch
    {
        "disk.lowSpace" or "disk.space" or "disk.healthy" or "disk.none" or "disk.logged.unknown" or "print.disabled" or "print.stopped" => null,
        "usb.slow" or "usb.size" => "drive", "crash.program" => "program", "ram.above" or "ram.aboveCrashes" => "module", "temp.gpuHigh" => "card", "temp.diskHigh" or "temp.diskLimit" => "drive",
        _ => key.Split('.')[0] switch { "disk" or "link" or "readonly" => "drive", "usb" => "device", "print" => "printer", "display" => "monitor", "pcie" or "gpudriver" or "rebar" => "card", "update" => "update", _ => null },
    };

    /// <summary>A text about a finding. A part Windows has no name for is called "a drive without a name", unless the text has a sentence for that.</summary>
    internal static string Say(HealthItem i, string key)
    {
        string[] args = ArgsOf(i);
        var l = Loc.Instance.Localizer;
        if (args.Length > 0 && string.IsNullOrWhiteSpace(args[0]) && NamelessOf(i.Key) is { } kind && !l.Has(key + ".noname")) args = [Loc.T("noname." + kind), .. args[1..]];
        // These words are written for the middle of a sentence.
        if (args.Length > 0 && l.Get(key).StartsWith("{0}", StringComparison.Ordinal) && NamelessOf(i.Key) is { } word && args[0].StartsWith(Loc.T("noname." + word), StringComparison.Ordinal)) args = [char.ToUpper(args[0][0], l.Culture) + args[0][1..], .. args[1..]];
        return Loc.F(key, args);
    }
    internal static string Words(IEnumerable<string> checks) => string.Join(", ", checks.Distinct().Select(c => Loc.T("health.check." + c)));
    /// <summary>Findings that may have the same cause: whoever sees a slow processor should know of the heat next to it.</summary>
    public string Related => Item.Related.Count == 0 ? "" : Loc.F("health.related", string.Join("; ", Item.Related.Select(r => new HealthRow(r).Title)));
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
        return Loc.Instance.Localizer.Has(key) ? Say(Item, key) : "";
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
            if (p is string target) Main.Follow(target);
        });
        RefreshCommand = new RelayCommand(() => _ = RunAsync(again: true), () => !Busy);
        Services.Findings.Changed += () => { if (_loaded && !Busy) Take(Services.Findings.Last!); };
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
    public override void OnTick() { if (Main.SensorsReady) Services.Findings.LookAtHeat(); }

    public override void OnShown()
    {
        if (!Busy && (!_loaded || Services.Findings.OlderThan(Volt.Desktop.Services.HealthFindings.Fresh))) _ = RunAsync();
    }

    private void Take(Volt.Desktop.Services.HealthFindings.Result result)
    {
        _items = [.. result.Items];
        _checkedAt = result.AtUtc.ToLocalTime();
        if (!_loaded && _items.Any(i => i.Level is HealthLevel.Warning or HealthLevel.Problem)) _filter = 1;
        _loaded = true;
        Fill();
    }

    /// <summary>Opened from a finding on Home: that one is among those that need attention, and they stand there unfolded.</summary>
    public void ShowAttention() => Filter = 1;

    /// <summary>A made-up PC with ten findings at once, for design checks.</summary>
    internal static IReadOnlyList<HealthItem> Example(bool elevated) => HealthOrder.Finish(
    [
        new("memory", "ram.slow", HealthLevel.Warning, "2133", "3600"), new("memory", "ram.dual", HealthLevel.Ok, "2"), new("graphics", "pcie.ok", HealthLevel.Ok, "Example RTX", "PCIe 4.0 x16"),
        new("graphics", "display.lowRefresh", HealthLevel.Warning, "Example 27Q", "60", "165"), new("storage", "disk.space", HealthLevel.Ok, "C:", ArgText.Size(212L << 30)),
        new("storage", "disk.grown", HealthLevel.Warning, "Example HDD 2TB") { Reasons = [new("grown", "Reallocated Sectors Count", 8L, 24L, DateTime.UtcNow.AddDays(-12))] },
        new("storage", "disk.logged", HealthLevel.Warning, "Example HDD 2TB", "3", ArgText.Day(DateTime.UtcNow.AddDays(-4))), new("storage", "usb.slow", HealthLevel.Warning, "Example Portable SSD"),
        new("devices", "print.address", HealthLevel.Warning, "Office", "2", ArgText.Moment(DateTime.UtcNow.AddHours(-20)), "192.168.1.20"), new("crashes", "crash.blue", HealthLevel.Problem, "3"),
        new("power", "cpu.slow", HealthLevel.Problem, ArgText.Number(1.2), ArgText.Number(3.8)), new("temperature", "temp.cpuLimit", HealthLevel.Warning, "95"), new("system", "reboot.pending", HealthLevel.Info, "update"),
        new("system", "boot.slow", HealthLevel.Warning, "48", "95", ""), new("system", "update.store", HealthLevel.Warning, "2026-12 Cumulative Update (KB5072002)", "4", "0x80073712", ArgText.Day(DateTime.UtcNow.AddDays(-2))),
        new("storage", "disk.noCounters", HealthLevel.NotChecked, "Example SSD"), new("power", "awake.needsAdmin", HealthLevel.NotChecked),
    ], elevated);

    private async Task RunAsync(bool again = false)
    {
        Busy = true;
        Raise(nameof(Empty));
        Summary = Loc.T("health.checking");
        try
        {
            Take(await Services.Findings.AskAsync(Main.SensorsReady, again));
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

    private void Fill()
    {
        if (_filter == 1 && !_items.Any(i => i.Level is HealthLevel.Warning or HealthLevel.Problem)) _filter = 0;
        ApplyFilter();
        int bad = _items.Count(i => i.Level is HealthLevel.Warning or HealthLevel.Problem);
        ProblemCount = bad;
        InfoCount = _items.Count(i => i.Level == HealthLevel.Info);
        OkCount = _items.Count(i => i.Level == HealthLevel.Ok);
        NotCheckedCount = _items.Count(i => i.Level == HealthLevel.NotChecked);
        int checkedCount = _items.Count - NotCheckedCount;
        foreach (string p in new[] { nameof(ProblemCount), nameof(InfoCount), nameof(OkCount), nameof(NotCheckedCount), nameof(Filter), nameof(Total), nameof(CheckedText) }) Raise(p);
        Summary = SummaryOf(OkCount, bad, checkedCount, NotCheckedCount);
    }

    /// <summary>"No problems found" only when everything was looked at; otherwise the words of Home, which had others for the same PC.</summary>
    internal static string SummaryOf(int fine, int bad, int looked, int open) => looked == 0 ? Loc.T("health.noData")
        : (bad > 0 ? Loc.F("health.summary.issues", bad, looked) : Loc.F(open > 0 ? "health.summary.partly" : "health.summary.ok", fine)) + (open > 0 ? " " + Loc.F("health.summary.unchecked", open) : "");

    public override void OnLanguageChanged()
    {
        if (_loaded) Fill();
        base.OnLanguageChanged();
    }
}
