using System.Collections.ObjectModel;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

/// <param name="names">How people call it, separated by spaces; never shown.</param>
public sealed class SearchItem(string title, string subtitle, string glyph, string kind, Action run, string names = "")
{
    internal string[] TitleWords { get; } = [.. SearchMatch.Words(title)];
    internal string[] AboutWords { get; } = [.. SearchMatch.Words(subtitle + " " + kind)];
    internal string[] OtherNames { get; } = [.. SearchMatch.Words(names)];
    public string Title { get; } = title;
    public string Subtitle { get; } = subtitle;
    public string Glyph { get; } = glyph;
    public string Kind { get; } = kind;
    public Action Run { get; } = run;
}

/// <summary>Ctrl+K: one box to jump to any page, sensor, optimisation setting or action.</summary>
public sealed class SearchViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private List<SearchItem> _all = [];
    private string _query = "";
    private bool _open;
    private SearchItem? _selected;

    public SearchViewModel(MainViewModel main)
    {
        _main = main;
        OpenCommand = new RelayCommand(Open);
        CloseCommand = new RelayCommand(() => IsOpen = false);
        RunCommand = new RelayCommand(p => Execute(p as SearchItem ?? Selected));
    }

    public RelayCommand OpenCommand { get; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand RunCommand { get; }
    public ObservableCollection<SearchItem> Results { get; } = [];
    public bool IsOpen { get => _open; set => Set(ref _open, value); }
    public SearchItem? Selected { get => _selected; set => Set(ref _selected, value); }
    public string Query { get => _query; set { if (Set(ref _query, value ?? "")) Filter(); } }

    public void Open()
    {
        _all = Build();
        _query = "";
        Raise(nameof(Query));
        Filter();
        IsOpen = true;
    }

    public void Move(int delta)
    {
        if (Results.Count == 0) return;
        int i = Selected is null ? -1 : Results.IndexOf(Selected);
        Selected = Results[Math.Clamp(i + delta, 0, Results.Count - 1)];
    }

    private void Execute(SearchItem? item)
    {
        if (item is null) return;
        IsOpen = false;
        try { item.Run(); } catch (Exception ex) { _main.ShowBanner(ex.Message, error: true); }
    }

    /// <summary>Without words the pages and actions; see <see cref="SearchMatch"/> for the rest.</summary>
    public static IEnumerable<SearchItem> Match(IEnumerable<SearchItem> items, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return items.Where(i => i.Kind == Loc.T("search.kind.page") || i.Kind == Loc.T("search.kind.action"));
        return SearchMatch.Find(items, query);
    }

    private void Filter()
    {
        Results.Clear();
        foreach (var item in Match(_all, _query).Take(40)) Results.Add(item);
        if (Results.Count == 0) Results.Add(new(Loc.T("search.none"), "", "\uE80F", "", () => _main.Navigate(_main.Overview)));
        Selected = Results.FirstOrDefault();
    }

    private List<SearchItem> Build()
    {
        var list = new List<SearchItem>();
        // Pages are only known by their titles here.
        var names = SearchMatch.Known.DistinctBy(k => Loc.T(k)).ToDictionary(k => Loc.T(k), k => Loc.T("find." + k));
        string Names(string title) => names.GetValueOrDefault(title, "");
        string page = Loc.T("search.kind.page"), action = Loc.T("search.kind.action"), sensor = Loc.T("search.kind.sensor"), setting = Loc.T("search.kind.setting");
        foreach (var n in _main.NavItems)
        {
            if (n.Page is HubViewModel section)
                foreach (var s in section.Sections)
                    list.Add(new SearchItem(s.Title, n.Title, n.Glyph, page, () => _main.Navigate(s.Page), Names(s.Title)));
            else list.Add(new SearchItem(n.Title, n.GroupTitle, n.Glyph, page, () => _main.SelectedNav = n, Names(n.Title)));
        }
        foreach (var t in _main.Trouble.Choices)
            list.Add(new SearchItem(Loc.T("trouble." + t.Key), Loc.T("trouble.title"), t.Glyph, action, () => { _main.Navigate(_main.Overview); _main.Trouble.ChooseCommand.Execute(t); }, Names(Loc.T("trouble." + t.Key))));

        list.Add(new SearchItem(Loc.T("nav.cleaner"), Loc.T("nav.space"), "\uE74D", page, () => _main.Navigate(_main.Cleaner), Names(Loc.T("nav.cleaner"))));

        void Act(string key, string glyph, Action run) => list.Add(new SearchItem(Loc.T(key), "", glyph, action, run, Names(Loc.T(key))));
        Act(_main.IsRecording ? "record.stop" : "record.start", "\uE7C8", _main.ToggleRecording);
        if (_main.IsRecording) Act("record.marker", "\uE7C1", () => _main.AddMarker());
        Act("overlay.toggle", "\uE7F4", _main.ToggleOverlay);
        Act("panel.open", "\uE7F4", () => _main.OpenPanelCommand.Execute(null));
        if (_main.Background.Running)
        {
            list.Add(new SearchItem(Loc.T("background.save5"), "", "\uE74E", action, () => _ = _main.SaveLastAsync(5)));
            list.Add(new SearchItem(Loc.T("background.save30"), "", "\uE74E", action, () => _ = _main.SaveLastAsync(30)));
        }
        Act("bench.run", "\uEC4A", () => { _main.Navigate(_main.Benchmark); _main.Benchmark.RunCommand.Execute(null); });
        list.Add(new SearchItem(Loc.T("nav.diskspeed") + " (CrystalDiskMark)", Loc.T("nav.tools"), "\uE9D9", page, () => _main.Navigate(_main.DiskSpeed)));
        Act("latency.runAll", "\uE916", () => { _main.Navigate(_main.Latency); _main.Latency.RunAllCommand.Execute(null); });
        Act("health.recheck", "\uE9F5", () => { _main.Navigate(_main.Health); _main.Health.RefreshCommand.Execute(null); });
        Act("search.disk", "\uE9D9", () => { _main.Navigate(_main.Disks); _ = _main.Disks.FindBusyAsync(); });
        Act("search.mic", "\uE720", () => { _main.Navigate(_main.Overview); _ = _main.Trouble.MicrophoneAsync(); });
        Act("search.print", "\uE749", () => { _main.Navigate(_main.Health); _main.Health.Filter = 0; _main.Health.RefreshCommand.Execute(null); });
        Act("search.hold", "\uE72E", () => { _main.Navigate(_main.Space); _main.Space.Tab = 0; });
        Act("search.readonly", "\uE72E", () => { _main.Navigate(_main.Health); _main.Health.Filter = 0; _main.Health.RefreshCommand.Execute(null); });
        Act("search.usb", "\uE88E", () => { _main.Navigate(_main.Health); _main.Health.Filter = 0; _main.Health.RefreshCommand.Execute(null); });
        Act("search.sleep", "\uE708", () => { _main.Navigate(_main.Health); _main.Health.Filter = 0; _main.Health.RefreshCommand.Execute(null); });
        Act("clean.analyze", "\uE74D", () => { _main.Navigate(_main.Cleaner); _main.Cleaner.AnalyzeCommand.Execute(null); });
        Act("update.check", "\uE895", () => { _main.Navigate(_main.Settings); _main.Settings.CheckUpdateCommand.Execute(null); });
        Act("help.guide", "\uE897", _main.OpenGuide);
        Act("report.pc.button", "\uE9F9", () => _ = _main.SavePcReportAsync());
        Act("settings.demo", "\uE8F1", () => _ = _main.Settings.LoadDemoAsync());
        if (!_main.Services.Elevated) Act("overview.restartAdmin", "\uE7EF", () => _main.Overview.RestartElevatedCommand.Execute(null));

        foreach (var row in _main.Optimization.Rows)
            list.Add(new SearchItem(row.Title, Loc.T("nav.optimization") + " · " + row.CategoryTitle, "\uE9E9", setting, () => _main.Navigate(_main.Optimization)));

        var hub = _main.Services.Hub;
        if (hub.IsOpen)
        {
            foreach (var m in hub.Metrics)
            {
                var owner = hub.Devices.FirstOrDefault(d => d.Key == m.DeviceKey);
                string device = owner?.Name ?? m.DeviceKey;
                string name = SensorNames.Of(m, owner?.Kind ?? Volt.Core.Model.DeviceKind.Other);
                if (name != m.Name) device += " · " + m.Name;
                string kind = Loc.T("metric.kind." + m.Kind);
                list.Add(new SearchItem($"{name}{(m.Unit.Length > 0 ? $", {m.Unit}" : "")}", kind.Length > 0 ? $"{device} · {kind}" : device, "\uE9D9", sensor, () =>
                {
                    _main.Navigate(_main.Sensors);
                    _main.Sensors.FocusDevice(m.DeviceKey, name);
                }));
            }
        }
        return list;
    }
}
