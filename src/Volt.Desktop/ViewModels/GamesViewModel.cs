using System.Collections.ObjectModel;
using System.Globalization;
using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Storage;

namespace Volt.Desktop.ViewModels;

public sealed class GameRun
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public DateTime StartedUtc { get; init; }
    public FrameStatistics Stats { get; init; }
    public string Date => StartedUtc.ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture);
    public string Duration => Core.Localization.ValueFormatter.Duration((long)(Stats.DurationSeconds * 1000));
    public string Avg => Stats.AverageFps.ToString("0", Loc.Instance.Localizer.Culture);
    public string Low1 => Stats.Low1Fps.ToString("0", Loc.Instance.Localizer.Culture);
    public string Low01 => Stats.Low01Fps.ToString("0", Loc.Instance.Localizer.Culture);
    public string StuttersPerMinute => (Stats.Stutters / Math.Max(1e-9, Stats.DurationSeconds / 60)).ToString("0.0", Loc.Instance.Localizer.Culture);
}

public sealed class GameSummary
{
    public string Name { get; init; } = "";
    public List<GameRun> Runs { get; init; } = [];
    public string Subtitle => Loc.F("games.summary", Runs.Count, Runs.Max(r => r.StartedUtc).ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture));
    public string Avg => Runs[0].Stats.AverageFps.ToString("0", Loc.Instance.Localizer.Culture) + " FPS";
}

/// <summary>A lasting change of a game, with what was different on the PC and in the measurements.</summary>
public sealed class GameShiftCard(GameShift shift, List<ConfigChange> changes, Dictionary<MetricRole, double> before, Dictionary<MetricRole, double> after, bool knownPc) : SpokenItem
{
    private static CultureInfo C => Loc.Instance.Localizer.Culture;
    private const int MostChanges = 5;
    public GameShift Shift => shift;
    private string Measure => Loc.T(shift.Measure == "avg" ? "games.shift.avg" : "games.shift.low1");
    public string Percent => Math.Abs(shift.Change * 100).ToString("0", C);
    public string Badge => Loc.F(shift.Worse ? "games.shift.worse" : "games.shift.better", Percent);
    public string Kind => shift.Worse ? "warn" : "ok";
    public string Title => Loc.F("games.shift.title", shift.SinceUtc.ToLocalTime().ToString("d MMMM", C), Measure, shift.Before.ToString("0", C), shift.After.ToString("0", C));
    public string Basis => Loc.F("games.shift.basis", shift.RunsBefore.Count, shift.RunsAfter.Count);
    /// <summary>Only for a game that became slower: where the measurements point to.</summary>
    public string Points => shift.Worse ? Loc.T("games.shift.points." + GameShifts.Points(before, after)) : "";
    public bool HasPoints => Points.Length > 0;
    public string ChangesTitle => Loc.T(!knownPc ? "games.shift.changes.unknown" : changes.Count == 0 ? "games.shift.changes.none" : "games.shift.changes");
    public IReadOnlyList<string> Changes => [.. changes.Take(MostChanges).Select(Text), .. changes.Count > MostChanges ? new[] { Loc.F("games.shift.more", changes.Count - MostChanges) } : []];
    public IReadOnlyList<string> Differences => GameShifts.Differences(before, after).Select(d => Loc.F("games.shift.role." + d.Role, Show(d.Role, d.Before), Show(d.Role, d.After))).ToList();
    public bool HasDifferences => Differences.Count > 0;

    private static string Show(MetricRole role, double v) => role is MetricRole.GpuMemoryUsed or MetricRole.RamUsed ? (v / 1024).ToString("0.0", C) : v.ToString("0", C);
    private static string Text(ConfigChange c)
    {
        if (c.Category is "mains" or "battery") return Loc.T("games.shift." + c.Category);
        string what = c.Category is "display" or "power" ? Loc.T("games.shift." + c.Category) : Loc.T("history.cat." + c.Category) + (c.Category is "driver" or "gpu" or "disk" ? " " + c.Item : "");
        string before = Loc.Said(c.Before), after = Loc.Said(c.After);
        return what + ": " + (before.Length == 0 ? Loc.F("history.added", after) : after.Length == 0 ? Loc.F("history.removed", before) : $"{before} → {after}");
    }

    /// <summary>Reads what is needed about the runs; takes a moment.</summary>
    public static GameShiftCard Read(VoltDatabase db, GameShift shift)
    {
        var before = db.SnapshotOf(shift.RunsBefore[^1].Id);
        var after = db.SnapshotOf(shift.RunsAfter[0].Id);
        Dictionary<MetricRole, double> Typical(IReadOnlyList<GameRunPoint> runs) => GameShifts.Typical(runs.Select(r => db.RoleAverages(r.Id)).ToList());
        return new(shift, GameShifts.Changes(before, after), Typical(shift.RunsBefore), Typical(shift.RunsAfter), before is not null && after is not null);
    }
}

/// <summary>History per game: every recording with frame times, grouped by the presenting application.</summary>
public sealed class GamesViewModel : PageViewModel
{
    /// <summary>Nobody is told to turn on what is on already.</summary>
    public string EmptyText => Loc.T(Services.Settings.AutoRecordGames ? "sessions.empty.auto" : "games.empty.text");
    private string? _wanted;
    /// <summary>Selects a game now or as soon as the list has been read.</summary>
    public void Show(string app) { _wanted = app; if (Games.FirstOrDefault(g => g.Name.Equals(app, StringComparison.OrdinalIgnoreCase)) is { } g) Selected = g; }

    private GameSummary? _selected;
    private GameRun? _selectedRun;
    private bool _busy, _loaded;
    private double[]? _trendAvg, _trendLow;
    private string _trendText = "";

    public GamesViewModel(MainViewModel main) : base(main)
    {
        OpenCommand = new RelayCommand(() =>
        {
            if (SelectedRun is null) return;
            Main.Sessions.SelectSession(SelectedRun.Id);
            Main.Navigate(Main.Sessions);
        }, () => SelectedRun is not null);
        CompareCommand = new RelayCommand(CompareWithPrevious, () => SelectedRun is not null && Selected is { } g && g.Runs.IndexOf(SelectedRun) < g.Runs.Count - 1);
        RefreshCommand = new RelayCommand(() => _ = LoadAsync(), () => !Busy);
        Services.SessionsChanged += () => { if (_loaded) Ui(() => _ = LoadAsync()); };
    }

    public ObservableCollection<GameSummary> Games { get; } = [];
    public RelayCommand OpenCommand { get; }
    public RelayCommand CompareCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    public bool IsEmpty => _loaded && Games.Count == 0;
    public double[]? TrendAvg { get => _trendAvg; private set => Set(ref _trendAvg, value); }
    public double[]? TrendLow { get => _trendLow; private set => Set(ref _trendLow, value); }
    public string TrendText { get => _trendText; private set => Set(ref _trendText, value); }

    public GameSummary? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            foreach (string p in new[] { nameof(RecordChoice), nameof(OverlayChoice), nameof(ProfileNote), nameof(HasProfileKey) }) Raise(p);
            SelectedRun = value?.Runs.FirstOrDefault();
            // Oldest → newest for the trend chart.
            var ordered = value?.Runs.AsEnumerable().Reverse().ToList() ?? [];
            TrendAvg = ordered.Count > 0 ? ordered.Select(r => r.Stats.AverageFps).ToArray() : null;
            TrendLow = ordered.Count > 0 ? ordered.Select(r => r.Stats.Low1Fps).ToArray() : null;
            _ = FindShiftAsync(value);
        }
    }

    /// <summary>0 = like the global setting, 1 = yes, 2 = no.</summary>
    public List<string> ProfileChoices => [Loc.T("games.profile.default"), Loc.T("games.profile.yes"), Loc.T("games.profile.no")];
    private static int ToIndex(bool? v) => v switch { null => 0, true => 1, false => 2 };
    private static bool? FromIndex(int i) => i switch { 1 => true, 2 => false, _ => null };
    private string? ProfileKey => Selected?.Name is { } n && n != Loc.T("games.unknownApp") ? n : null;
    private Services.GameProfile? Profile => ProfileKey is { } k && Services.Settings.GameProfiles.TryGetValue(k, out var p) ? p : null;
    public bool HasProfileKey => ProfileKey is not null;

    public int RecordChoice
    {
        get => ToIndex(Profile?.Record);
        set { EditProfile(p => p.Record = FromIndex(value)); Raise(); }
    }

    public int OverlayChoice
    {
        get => ToIndex(Profile?.Overlay);
        set { EditProfile(p => p.Overlay = FromIndex(value)); Raise(); }
    }

    public string ProfileNote
    {
        get => Profile?.Note ?? "";
        set { EditProfile(p => p.Note = (value ?? "").Trim()); Raise(); }
    }

    private void EditProfile(Action<Services.GameProfile> change)
    {
        if (ProfileKey is not { } key) return;
        var map = Services.Settings.GameProfiles;
        if (!map.TryGetValue(key, out var p)) map[key] = p = new Services.GameProfile();
        change(p);
        if (p.Record is null && p.Overlay is null && p.Note.Length == 0) map.Remove(key);
        Services.Settings.Save();
        Main.ApplyGameWatcher();
    }

    // ---- a lasting change ----
    private GameShiftCard? _shift;
    private int _shiftNumber;
    public GameShiftCard? Shift { get => _shift; private set { if (Set(ref _shift, value)) Raise(nameof(HasShift)); } }
    public bool HasShift => Shift is not null;
    private RelayCommand? _compareShift;
    public RelayCommand CompareShiftCommand => _compareShift ??= new RelayCommand(() =>
    {
        if (Shift is not { Shift: var s }) return;
        Main.Compare.Select(s.RunsBefore[^1].Id, s.RunsAfter[^1].Id);
        Main.Navigate(Main.Compare);
    });

    internal static List<GameRunPoint> Points(IEnumerable<GameRun> runs) => runs.Select(r => new GameRunPoint(r.Id, r.StartedUtc, r.Stats.DurationSeconds, r.Stats.AverageFps, r.Stats.Low1Fps)).ToList();

    private async Task FindShiftAsync(GameSummary? game)
    {
        int number = ++_shiftNumber;
        Shift = null;
        if (game is null) { TrendText = ""; return; }
        var points = Points(game.Runs);
        int usable = GameShifts.Usable(points).Count, needed = GameShifts.FewestBefore + GameShifts.FewestAfter;
        var found = GameShifts.Find(points);
        TrendText = found is not null ? "" : usable < needed ? Loc.F("games.shift.few", usable, needed) : Loc.T("games.shift.none");
        if (found is null) return;
        try
        {
            var card = await Task.Run(() => GameShiftCard.Read(Services.Database, found));
            if (number == _shiftNumber) Shift = card;
        }
        catch (Exception) { /* the chart still shows it */ }
    }

    /// <summary>A made-up game that became slower, for design checks.</summary>
    internal void ShowExample()
    {
        double[] fps = [143, 149, 139, 146, 151, 144, 112, 117, 109];
        var runs = fps.Select((f, i) => new GameRun { Id = -1 - i, Name = "Night Racer", StartedUtc = DateTime.UtcNow.AddDays(i - 14), Stats = new((int)(f * 1200), 1200, f, f * 0.68, f * 0.5, 1000 / f, 1470 / f, 60, 12) }).Reverse().ToList();
        var game = new GameSummary { Name = "Night Racer", Runs = runs };
        Games.Insert(0, game);
        _loaded = true;
        Selected = game;
        _shiftNumber++;
        Dictionary<MetricRole, double> M(double load, double clock, double temp) => new() { [MetricRole.GpuLoad] = load, [MetricRole.GpuFrequency] = clock, [MetricRole.GpuTemperature] = temp, [MetricRole.CpuFrequency] = 4150, [MetricRole.CommitPercent] = 60 };
        Shift = new(GameShifts.Find(Points(runs))!, [new("gpudriver", "Card", "32.0.21013.9004 (2026-09-30)", "32.0.21045.29003 (2026-11-17)"), new("memory", "RAM A2", "16 GB 3200 MT/s", "16 GB 2133 MT/s")], M(97, 2480, 71), M(98, 1960, 84), true);
        Raise(nameof(IsEmpty));
    }

    public GameRun? SelectedRun { get => _selectedRun; set { if (Set(ref _selectedRun, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); } }

    public override void OnShown()
    {
        Raise(nameof(EmptyText));
        if (!_loaded && !Busy) _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        Busy = true;
        try
        {
            var db = Services.Database;
            var groups = await Task.Run(() =>
            {
                var runs = new List<(string App, GameRun Run)>();
                foreach (var s in db.ListFrameSessions())
                {
                    if (db.FrameStatsCached(s.Id) is not { HasData: true } stats) continue;
                    string app = s.App.Length > 0 ? s.App : Loc.T("games.unknownApp");
                    runs.Add((app, new GameRun { Id = s.Id, Name = s.Name, StartedUtc = s.StartedUtc, Stats = stats }));
                }
                return runs.GroupBy(r => r.App, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new GameSummary { Name = g.Key, Runs = g.Select(x => x.Run).OrderByDescending(r => r.StartedUtc).ToList() })
                    .OrderByDescending(g => g.Runs[0].StartedUtc).ToList();
            });
            string? keep = _wanted ?? Selected?.Name;
            _wanted = null;
            Games.Clear();
            foreach (var g in groups) Games.Add(g);
            _loaded = true;
            Selected = Games.FirstOrDefault(g => g.Name.Equals(keep, StringComparison.OrdinalIgnoreCase)) ?? Games.FirstOrDefault();
            Raise(nameof(IsEmpty));
        }
        finally
        {
            Busy = false;
        }
    }

    private void CompareWithPrevious()
    {
        if (Selected is null || SelectedRun is null) return;
        int i = Selected.Runs.IndexOf(SelectedRun);
        if (i < 0 || i + 1 >= Selected.Runs.Count) return;
        Main.Compare.Select(Selected.Runs[i + 1].Id, SelectedRun.Id);
        Main.Navigate(Main.Compare);
    }

    public override void OnLanguageChanged()
    {
        if (_loaded) _ = LoadAsync();
        base.OnLanguageChanged();
    }
}
