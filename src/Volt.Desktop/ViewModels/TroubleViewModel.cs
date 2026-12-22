using Volt.Core.Model;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed record TroubleChoice(string Key, string Glyph)
{
    public string Title => Loc.T("trouble." + Key);
}

public sealed record TroubleAction(string Title, RelayCommand Run, bool Main);

/// <summary>
/// "What happened?" on the start page: the user names the problem in plain words and gets either the page that already
/// holds the answer or a short answer right here.
/// </summary>
public sealed class TroubleViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public TroubleViewModel(MainViewModel main)
    {
        _main = main;
        ChooseCommand = new RelayCommand(p => { if (p is TroubleChoice c) _ = ChooseAsync(c.Key); });
        CloseCommand = new RelayCommand(() => Show("", "", []));
    }

    public IReadOnlyList<TroubleChoice> Choices => [new("game", "\uE7FC"), new("crash", "\uE783"), new("heat", "\uE9CA"), new("space", "\uEDA2"), new("boot", "\uE7E8"), new("sound", "\uE767"), new("files", "\uE81C")];
    public RelayCommand ChooseCommand { get; }
    public RelayCommand CloseCommand { get; }
    public string Title { get; private set; } = "";
    public string Text { get; private set; } = "";
    public IReadOnlyList<TroubleAction> Actions { get; private set; } = [];
    public bool HasAnswer => Title.Length > 0;

    private void Show(string title, string text, IReadOnlyList<TroubleAction> actions)
    {
        (Title, Text, Actions) = (title, text, actions);
        foreach (string p in new[] { nameof(Title), nameof(Text), nameof(Actions), nameof(HasAnswer) }) Raise(p);
    }

    public void Refresh() { Show("", "", []); Raise(nameof(Choices)); }

    private TroubleAction Go(string key, PageViewModel page, bool main = false) => new(Loc.T(key), new(() => _main.Navigate(page)), main);

    private async Task ChooseAsync(string key)
    {
        switch (key)
        {
            case "crash": _main.Navigate(_main.Crashes); return;
            case "space": _main.Space.Tab = 0; _main.Navigate(_main.Space); return;
            case "boot": _main.Optimization.SelectedTab = OptimizationViewModel.StartupTab; _main.Navigate(_main.Optimization); return;
            case "sound": _main.Navigate(_main.DriverDelay); return;
            case "files": _main.Navigate(_main.Recovery); return;
            case "game": await GameAsync(); return;
            case "heat": Heat(); return;
        }
    }

    private async Task GameAsync()
    {
        var db = _main.Services.Database;
        var last = await Task.Run(() => db.ListFrameSessions().Select(s => (Session: s, Stats: db.FrameStatsCached(s.Id))).FirstOrDefault(x => x.Stats is { HasData: true }));
        if (last.Session is not { } s)
        {
            bool auto = _main.Services.Settings.AutoRecordGames;
            Show(Loc.T("trouble.game.none"), Loc.T(auto ? "trouble.game.none.auto" : "trouble.game.none.manual"),
                auto ? [] : [new(Loc.T("trouble.game.enable"), new(() => { _main.Settings.AutoRecordGames = true; _ = GameAsync(); }), true)]);
            return;
        }
        var stats = last.Stats!.Value;
        Show(Loc.F("trouble.game.found", s.App.Length > 0 ? s.App : s.Name), Loc.F("trouble.game.found.text", s.StartedUtc.ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture),
                stats.AverageFps.ToString("0", Loc.Instance.Localizer.Culture), stats.Stutters),
            [new(Loc.T("trouble.game.open"), new(() => { _main.Sessions.SelectSession(s.Id); _main.Navigate(_main.Sessions); }), true)]);
    }

    private void Heat()
    {
        var hub = _main.Services.Hub;
        var live = hub.Live.Snapshot();
        double Max(params MetricRole[] roles) => hub.Metrics.Select((m, i) => (m, i)).Where(x => x.i < live.Length && roles.Contains(x.m.Role) && live[x.i].Status == SampleStatus.Ok)
            .Select(x => live[x.i].Value).DefaultIfEmpty(double.NaN).Max();
        double cpu = Max(MetricRole.CpuTemperature), gpu = Max(MetricRole.GpuHotspot), load = Max(MetricRole.CpuLoadTotal, MetricRole.GpuLoad);
        if (double.IsNaN(gpu)) gpu = Max(MetricRole.GpuTemperature);
        string T(double v) => double.IsNaN(v) ? Loc.T("trouble.heat.unknown") : $"{v:0} °C";
        bool hot = cpu >= 90 || gpu >= 100;
        // An idle PC is always cool; that says nothing about a game.
        string verdict = hot ? "trouble.heat.hot" : double.IsNaN(cpu) && double.IsNaN(gpu) ? "trouble.heat.none" : load < 60 ? "trouble.heat.idle" : "trouble.heat.fine";
        var actions = new List<TroubleAction> { Go("tool.gpu", _main.Overclock, main: true) };
        Show(Loc.T(verdict), Loc.F("trouble.heat.text", T(cpu), T(gpu)) + " " + Loc.T(verdict + ".text"), actions);
    }
}
