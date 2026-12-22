using System.Collections.ObjectModel;
using System.Globalization;
using Volt.Core.Analysis;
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

/// <summary>History per game: every recording with frame times, grouped by the presenting application.</summary>
public sealed class GamesViewModel : PageViewModel
{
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
            TrendText = ordered.Count >= 2
                ? Loc.F("games.trend", ChangeText(ordered[^2].Stats.AverageFps, ordered[^1].Stats.AverageFps), ChangeText(ordered[^2].Stats.Low1Fps, ordered[^1].Stats.Low1Fps))
                : Loc.T("games.trendSingle");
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

    public GameRun? SelectedRun { get => _selectedRun; set { if (Set(ref _selectedRun, value)) System.Windows.Input.CommandManager.InvalidateRequerySuggested(); } }

    private static string ChangeText(double before, double after)
    {
        double change = before > 0 ? (after - before) / before * 100 : 0;
        return change.ToString("+0.0;−0.0;0", CultureInfo.CurrentCulture) + " %";
    }

    public override void OnShown()
    {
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
