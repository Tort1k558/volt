using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using Volt.Core.Analysis;
using Volt.Core.Diagnostics;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Core.Testing;
using Volt.Desktop.Controls;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Views;
using Volt.Storage;
using Volt.Storage.Export;

namespace Volt.Desktop.ViewModels;

public sealed class SessionItem : ObservableObject
{
    private readonly SessionsViewModel _owner;
    private bool _selectedForCompare;
    private FrameStatistics? _stats;

    /// <param name="app">The game; empty when the recording has no frames.</param>
    public SessionItem(SessionsViewModel owner, SessionInfo info, string app = "")
    {
        _owner = owner;
        Info = info;
        App = app;
    }

    public SessionInfo Info { get; }
    public string App { get; }
    public long Id => Info.Id;
    public string Name => Info.Name;
    /// <summary>A recording Volt has named itself is called "game, date", and the date stands below anyway.</summary>
    public string Title => App.Length > 0 && Name.StartsWith(App + ", ", StringComparison.OrdinalIgnoreCase) ? App : Name;
    /// <summary>Known a moment after the list: whoever looks for the bad evening among fifty finds it by this.</summary>
    public FrameStatistics? Stats { get => _stats; set { if (Set(ref _stats, value)) Raise(nameof(FpsText)); } }
    public string FpsText => Stats is { HasData: true } s ? Loc.F("sessions.fps", s.AverageFps.ToString("0", Loc.Instance.Localizer.Culture), s.Low1Fps.ToString("0", Loc.Instance.Localizer.Culture)) : "";
    public string Subtitle
    {
        get
        {
            var culture = Loc.Instance.Localizer.Culture;
            string text = $"{Info.StartedUtc.ToLocalTime().ToString("g", culture)} · {ValueFormatter.Duration(Info.DurationMs)}";
            if (Info.Status != SessionStatus.Completed) text += " · " + Loc.T("session.status." + Info.Status);
            return text;
        }
    }
    public string EventsText => Info.EventCount == 0 ? "" : Loc.F("sessions.eventsShort", Info.EventCount);

    public bool SelectedForCompare
    {
        get => _selectedForCompare;
        set
        {
            if (value && !_owner.CanSelectMoreForCompare) { Raise(); return; }
            if (Set(ref _selectedForCompare, value)) _owner.OnCompareSelectionChanged();
        }
    }
}

/// <param name="App">Null = everything, "" = recordings without a game.</param>
public sealed record GameFilter(string? App, string Title)
{
    public override string ToString() => Title;
}

public sealed class EventItem(SessionEvent ev, string title, string time, string severity, string message, string next, string limits) : SpokenItem
{
    public SessionEvent Event { get; } = ev;
    public string Title { get; } = title;
    public string Time { get; } = time;
    public string Severity { get; } = severity;
    public string Message { get; } = message;
    public string Next { get; } = next;
    public string Limits { get; } = limits;
    public bool HasNext => Next.Length > 0;
    public bool HasLimits => Limits.Length > 0;
    public string Symbol => Event.Kind == EventKind.Marker ? "▼" : Event.Severity switch { Core.Model.Severity.Critical => "⛔", Core.Model.Severity.Warning => "⚠", _ => "ℹ" };
    public bool IsCritical => Event.Severity == Core.Model.Severity.Critical;
    public string Kind => Event.Kind == EventKind.Marker ? "info" : Event.Severity switch { Core.Model.Severity.Critical => "bad", Core.Model.Severity.Warning => "warn", _ => "info" };
    public string Glyph => Event.Kind == EventKind.Marker ? "\uE7C1" : Event.Severity switch { Core.Model.Severity.Critical => "\uE783", Core.Model.Severity.Warning => "\uE7BA", _ => "\uE946" };
}

public sealed class CheckItem(string name, string state, string symbol) : SpokenItem
{
    public string Kind => Symbol switch { "✓" => "ok", "⚠" => "warn", _ => "none" };
    public string Name { get; } = name;
    public string State { get; } = state;
    public string Symbol { get; } = symbol;
}

/// <summary>A run measured with the key while playing.</summary>
public sealed class RunItem(MeasuredRun run, FrameStatistics stats) : SpokenItem
{
    public string Name => Loc.F("testrun.name", run.Number);
    public string Time => $"{ValueFormatter.Duration(run.FromMs)} – {ValueFormatter.Duration(run.ToMs)}";
    public string Result
    {
        get
        {
            var c = Loc.Instance.Localizer.Culture;
            return stats.HasData ? Loc.F("testrun.row", stats.AverageFps.ToString("0", c), stats.Low1Fps.ToString("0", c), stats.Stutters) : "—";
        }
    }
}

public sealed class MetricChoice(int index, string title)
{
    public int Index { get; } = index;
    public string Title { get; } = title;
    public override string ToString() => Title;
}

public sealed class SessionChart : ObservableObject
{
    private readonly SessionsViewModel _owner;
    private MetricChoice? _choice;
    private ChartSeries? _series;

    public SessionChart(SessionsViewModel owner, int line, MetricChoice? choice)
    {
        _owner = owner;
        Line = line;
        _choice = choice;
    }

    public int Line { get; }
    public MetricChoice? Choice
    {
        get => _choice;
        set { if (Set(ref _choice, value)) _owner.RenderChart(this); }
    }
    public ChartSeries? Series { get => _series; set => Set(ref _series, value); }
}

public sealed class SessionsViewModel : PageViewModel
{
    private SessionItem? _selected;
    private SessionData? _data;
    private string _name = "", _note = "";
    private double _from, _to = 1, _cursor = double.NaN;
    private IReadOnlyList<ChartBand> _bands = [];
    private long? _pendingSelect;
    private bool _loading;
    private int _detailTab;
    private int _chartColumns = 2;
    /// <summary>Beginning (ms) and duration of every frame, ready for the chart. Millions of them after a long game.</summary>
    private long[] _frameAt = [];
    private double[] _frameMs = [];
    private FrameStatistics _frameStats;
    private ChartSeries? _frameChart;
    private string _framesApp = "";
    /// <summary>Tabs of a recording: the answer first, then what proves it, then events and charts.</summary>
    public const int SummaryTab = 0, DetailsTab = 1, EventsTab = 2, ChartsTab = 3;

    /// <summary>A recording with everything that has to be calculated from its frames.</summary>
    internal sealed record Opened(SessionData? Data, string App, long[] FrameAt, double[] FrameMs, FrameStatistics Stats, (double CapFrameX, double Afterburner) Lows, int Bunch,
        StutterReport Stutters, BottleneckResult? Limits, UpgradeResult? Upgrade, List<VoltDatabase.FreezeRow> Freezes, IReadOnlyList<GpuUser> GpuUsers)
    {
        public WrongCard? WrongCard { get; init; }
        public IReadOnlyList<RunItem> Runs { get; init; } = [];
    }

    /// <summary>
    /// Reads and calculates; belongs on a worker thread, because after hours of playing it takes seconds. Computed on opening
    /// and not stored: better rules also explain older recordings.
    /// </summary>
    internal static Opened Open(VoltDatabase db, long id)
    {
        var session = db.LoadSession(id);
        var frames = db.LoadFrameTimings(id);
        var freezes = db.ListFreezes(id);
        var users = db.LoadGpuUsers(id);
        if (session is null || frames.Count == 0) return new(session, db.FramesApp(id), [], [], default, (double.NaN, double.NaN), 0, StutterReport.Empty, null, null, freezes, users);
        var active = db.LoadActivity(id);
        var at = new long[frames.Count];
        var ms = new double[frames.Count];
        for (int i = 0; i < at.Length; i++) (at[i], ms[i]) = ((long)frames[i].OffsetMs, frames[i].FrameMs);
        return new(session, db.FramesApp(id), at, ms, FrameStats.Compute(ms), FrameStats.OtherLows(ms, 1), FrameStats.Bunch(ms),
            StutterAnalyzer.Analyze(frames, active, session), BottleneckAnalyzer.Analyze(session, frames, active), UpgradeEstimator.Estimate(frames, active), freezes, users) { WrongCard = db.LoadWrongCard(id), Runs = [.. MeasuredRuns.Of(session).Select(r => new RunItem(r, FrameStats.Compute(Between(at, ms, r.FromMs, r.ToMs))))] };
    }

    private static List<double> Between(long[] at, double[] ms, long from, long to)
    {
        var part = new List<double>();
        for (int i = 0; i < at.Length; i++) if (at[i] >= from && at[i] <= to) part.Add(ms[i]);
        return part;
    }

    /// <summary>The runs measured with the key while playing.</summary>
    public IReadOnlyList<RunItem> Runs { get; private set; } = [];
    public bool HasRuns => Runs.Count > 0;
    public bool SeveralRuns => Runs.Count > 1;
    private RelayCommand? _compareRuns, _copyPicture;
    public RelayCommand CompareRunsCommand => _compareRuns ??= new RelayCommand(() =>
    {
        if (_data is null) return;
        Main.Compare.Select(_data.Info.Id, _data.Info.Id);
        Main.Navigate(Main.Compare);
    });

    // ---- a picture to share ----
    public RelayCommand CopyPictureCommand => _copyPicture ??= new RelayCommand(() =>
    {
        if (Picture() is not { } picture) return;
        bool copied = ResultPicture.Copy(picture);
        Main.ShowBanner(Loc.T(copied ? "picture.copied" : "picture.failed"), error: !copied);
    });

    internal PictureContent? Picture() => _data is null || !HasFrames ? null : new(
        _framesApp.Length > 0 ? _framesApp : Loc.T("games.unknownApp"),
        _data.Info.StartedUtc.ToLocalTime().ToString("D", Loc.Instance.Localizer.Culture) + "  ·  " + Loc.F("picture.measured", ValueFormatter.Duration((long)(_frameStats.DurationSeconds * 1000))), "",
        [Loc.T("frames.avg"), Loc.T("frames.low1"), Loc.T("frames.low01"), Loc.T("games.col.stutters")],
        [new("", [FpsAverage, FpsLow1, FpsLow01, Num(_frameStats.Stutters / Math.Max(1e-9, _frameStats.DurationSeconds / 60), "0.0")], _frameMs)],
        [ResultPicture.PcLine(_data.Info.Snapshot)]);

    private RelayCommand? _comparePrevious, _gameHistory;
    private long? PreviousRun => Services.Database.ListFrameSessions().Where(s => _framesApp.Length > 0 && s.App.Equals(_framesApp, StringComparison.OrdinalIgnoreCase)
        && s.StartedUtc < _data?.Info.StartedUtc).Select(s => (long?)s.Id).FirstOrDefault();
    /// <summary>The same game before this recording: did a change help?</summary>
    public RelayCommand ComparePreviousCommand => _comparePrevious ??= new RelayCommand(() =>
    {
        if (_data is null) return;
        if (PreviousRun is not { } before) { Main.ShowBanner(Loc.T("games.noPrevious")); return; }
        Main.Compare.Select(before, _data.Info.Id);
        Main.Navigate(Main.Compare);
    });
    public RelayCommand GameHistoryCommand => _gameHistory ??= new RelayCommand(() => { Main.Games.Show(_framesApp); Main.Navigate(Main.Games); });
    private RelayCommand? _showStutter;
    public StutterPanel? Why { get; private set; }
    /// <summary>Was it smooth, if not why, and what to do.</summary>
    public PlayResult? Play { get; private set; }

    /// <summary>What the buttons of the answer lead to.</summary>
    private void Go(string target)
    {
        switch (target)
        {
            case "details": DetailTab = DetailsTab; return;
            case "events": DetailTab = EventsTab; return;
            case "charts": DetailTab = ChartsTab; return;
            case "drivers": Main.Navigate(Main.DriverDelay); return;
            case "admin": RestartAdminCommand.Execute(null); return;
        }
        string? page = target switch { "programs" => "taskmgr.exe", "graphics" => "ms-settings:display-advancedgraphics", "defender" => "windowsdefender://threatsettings", "update" => "ms-settings:windowsupdate", _ => null };
        if (page is null) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page) { UseShellExecute = true }); } catch (Exception) { /* the page is missing in this Windows */ }
    }

    /// <summary>A moment was asked for that is seen on the chart below the answer.</summary>
    internal Action? ChartWanted { get; set; }
    /// <summary>A recording was opened from another page.</summary>
    internal Action? AnswerWanted { get; set; }
    private bool _fromOutside;
    public UpgradePanel? Upgrade { get; private set; }
    public RelayCommand ShowStutterCommand => _showStutter ??= new RelayCommand(p => { if (p is StutterRow { Event: { } ev }) ShowEvent(ev); });

    public SessionsViewModel(MainViewModel main) : base(main)
    {
        SaveMetaCommand = new RelayCommand(SaveMeta, () => _data is not null && (Name != _data.Info.Name || Note != _data.Info.Note));
        DeleteCommand = new RelayCommand(() => _ = DeleteSelectedAsync(), () => _selected is not null && !IsCurrentRecording(_selected.Id));
        ExportHtmlCommand = new RelayCommand(() => Export(html: true), () => _data is not null);
        ExportJsonCommand = new RelayCommand(() => Export(html: false), () => _data is not null);
        ExportCsvCommand = new RelayCommand(ExportCsv, () => _data is not null);
        ImportCommand = new RelayCommand(Import);
        CompareCommand = new RelayCommand(CompareSelected, () => Sessions.Count(s => s.SelectedForCompare) == 2);
        ResetZoomCommand = new RelayCommand(ResetZoom, () => _data is not null);
        ZoomCommand = new RelayCommand(p => { if (p is ValueTuple<double, double> r) SetRange(r.Item1, r.Item2); });
        ShowEventCommand = new RelayCommand(p => { if (p is EventItem e) ShowEvent(e.Event); });
        LoadDemoCommand = new RelayCommand(() => _ = Main.Settings.LoadDemoAsync());
        StartRecordingCommand = new RelayCommand(() => { Main.Navigate(Main.Overview); _ = Main.StartRecordingAsync(); }, () => Main.SensorsReady && !Main.IsRecording);
        Services.SessionsChanged += () => Ui(Reload);
    }

    /// <summary>Loads the list once every page exists (the compare page listens to it).</summary>
    public void Initialize() => Reload();

    public ObservableCollection<SessionItem> Sessions { get; } = [];

    private string _filter = "";
    private bool _onlyWithEvents;
    private System.ComponentModel.ICollectionView? _sessionsView;

    /// <summary>Filtered view of the list: words must all appear in the name, note, date or status.</summary>
    public System.ComponentModel.ICollectionView SessionsView
    {
        get
        {
            if (_sessionsView is null)
            {
                _sessionsView = System.Windows.Data.CollectionViewSource.GetDefaultView(Sessions);
                _sessionsView.Filter = o => o is SessionItem s && Shown(s);
            }
            return _sessionsView;
        }
    }

    public string Filter { get => _filter; set { if (Set(ref _filter, value ?? "")) ApplyFilter(); } }
    public bool OnlyWithEvents { get => _onlyWithEvents; set { if (Set(ref _onlyWithEvents, value)) ApplyFilter(); } }
    public string FilterCount => !Filtered ? "" : Loc.F("sessions.filterCount", Sessions.Count(Shown), Sessions.Count);

    private bool Filtered => _filter.Length > 0 || _onlyWithEvents || _game?.App is not null;
    private bool Shown(SessionItem s) => Matches(s, _filter, _onlyWithEvents) && (_game?.App is not { } app || s.App.Equals(app, StringComparison.OrdinalIgnoreCase));
    private void ApplyFilter()
    {
        SessionsView.Refresh();
        Raise(nameof(FilterCount));
        Raise(nameof(DeleteShownText));
    }

    // ---- one game of many ----
    private GameFilter? _game;
    public List<GameFilter> GameFilters { get; private set; } = [];
    public bool HasGameFilters => GameFilters.Count > 2;
    public GameFilter? Game { get => _game; set { if (value is not null && Set(ref _game, value)) ApplyFilter(); } }

    /// <summary>Everything, then the games with the latest one first, then what has no game.</summary>
    internal static List<GameFilter> FiltersOf(IReadOnlyList<SessionItem> newestFirst)
    {
        var list = new List<GameFilter> { new(null, Loc.F("sessions.allGames", newestFirst.Count)) };
        list.AddRange(newestFirst.Where(s => s.App.Length > 0).GroupBy(s => s.App, StringComparer.OrdinalIgnoreCase).Select(g => new GameFilter(g.Key, $"{g.Key} ({g.Count()})")));
        int others = newestFirst.Count(s => s.App.Length == 0);
        if (others > 0 && others < newestFirst.Count) list.Add(new("", Loc.F("sessions.noGame", others)));
        return list;
    }

    // ---- many at once ----
    private RelayCommand? _deleteShown, _neverRecord;
    private List<SessionItem> Deletable => Sessions.Where(s => Shown(s) && s.Info.Status != SessionStatus.Recording && !IsCurrentRecording(s.Id)).ToList();
    public string DeleteShownText => Loc.F("sessions.deleteShown", Filtered ? Deletable.Count : 0);
    /// <summary>Only what a filter has picked: without one it would be everything.</summary>
    public RelayCommand DeleteShownCommand => _deleteShown ??= new RelayCommand(() => _ = DeleteShownAsync(), () => Filtered && Deletable.Count > 0);

    /// <summary>The question before anything is deleted; replaceable for tests.</summary>
    internal Func<string, bool> Ask { get; set; } = text => Confirm.Ask(text, MessageBoxImage.Warning);
    private bool _deleting;

    internal async Task DeleteShownAsync()
    {
        if (_deleting || !Filtered) return;
        // What was shown when the question was asked, whatever happens to the list and the filters while it is open.
        var items = Deletable;
        if (items.Count == 0) return;
        int noted = items.Count(s => s.Info.Note.Length > 0);
        string Day(DateTime utc) => utc.ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture);
        string text = Loc.F("sessions.deleteShownConfirm", items.Count, Day(items.Min(s => s.Info.StartedUtc)), Day(items.Max(s => s.Info.StartedUtc)));
        if (noted > 0) text += "\n" + Loc.F("sessions.deleteShownNoted", noted);
        int deleted = await DeleteAsync(items, text);
        // The file keeps its size: Windows gets the room back only when it is rebuilt.
        if (deleted == items.Count) Main.ShowBanner(Loc.F("sessions.deletedShown", deleted), error: false, Loc.T("compact.button"), () => Main.Settings.CompactCommand.Execute(null));
    }

    /// <summary>The selected recording, by the menu or the Del key.</summary>
    internal async Task DeleteSelectedAsync()
    {
        // The selection may change while the question is open, for example when a game ends and its recording is opened.
        if (_deleting || _selected is not { } item || IsCurrentRecording(item.Id)) return;
        await DeleteAsync([item], Loc.F("sessions.deleteConfirm", item.Name));
    }

    /// <summary>Asks and deletes; tells by itself when something could not be deleted. Returns how many are gone.</summary>
    private async Task<int> DeleteAsync(IReadOnlyList<SessionItem> items, string question)
    {
        _deleting = true;
        try
        {
            if (!Ask(question)) return 0;
            _reading++; // nobody counts the frames of what is about to go
            var (gone, problem) = await Task.Run(() => Erase(items));
            foreach (long id in gone) _knownStats.Remove(id);
            var left = Sessions.Where(s => Shown(s) && !gone.Contains(s.Id)).ToList();
            // The next one of those that are seen; a filter that shows nothing any more has done its work.
            if (_selected is { } selected && gone.Contains(selected.Id))
            {
                int at = Sessions.IndexOf(selected);
                _pendingSelect = (left.FirstOrDefault(s => Sessions.IndexOf(s) > at) ?? left.LastOrDefault())?.Id;
            }
            if (left.Count == 0 && gone.Count > 0 && Filtered)
            {
                Game = GameFilters.FirstOrDefault();
                (Filter, OnlyWithEvents) = ("", false);
            }
            Services.NotifySessionsChanged();
            if (problem is not null) Main.ShowBanner(Loc.F("sessions.deletePartly", gone.Count, items.Count, problem), error: true);
            else if (gone.Count < items.Count) Main.ShowBanner(Loc.F("sessions.deleteSome", gone.Count, items.Count));
            return gone.Count;
        }
        finally { _deleting = false; }
    }

    private (HashSet<long> Gone, string? Problem) Erase(IReadOnlyList<SessionItem> items)
    {
        var gone = new HashSet<long>();
        try
        {
            var now = Services.Database.ListSessions().ToDictionary(s => s.Id);
            foreach (var s in items)
            {
                // Numbers of deleted recordings are given out again: the same number may meanwhile be another recording, even the one that runs.
                if (!now.TryGetValue(s.Id, out var info) || info.StartedUtc != s.Info.StartedUtc || info.Status == SessionStatus.Recording || IsCurrentRecording(s.Id)) continue;
                Services.Database.DeleteSession(s.Id);
                gone.Add(s.Id);
            }
            return (gone, null);
        }
        catch (Exception ex)
        {
            return (gone, ex is Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 5 or 6 } ? Loc.T("sessions.deleteBusy")
                : ex is Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 13 } ? Loc.T("sessions.deleteFull") : ex.Message);
        }
    }

    /// <summary>Something that is no game was recorded.</summary>
    public bool HasApp => _data is not null && _framesApp.Length > 0;
    public string NeverRecordText => Loc.F("sessions.neverRecord", _framesApp);
    public RelayCommand NeverRecordCommand => _neverRecord ??= new RelayCommand(() =>
    {
        Services.Settings.CallNoGame(_framesApp);
        Services.Settings.Save();
        Main.OnGamesNamed();
        Main.ShowBanner(Loc.F("picker.refused", _framesApp));
    }, () => HasApp);

    private GamePickerViewModel? _picker;
    public GamePickerViewModel Picker => _picker ??= new GamePickerViewModel(Main);

    public static bool Matches(SessionItem s, string filter, bool onlyWithEvents)
    {
        if (onlyWithEvents && s.Info.EventCount == 0) return false;
        string text = $"{s.Name} {s.App} {s.Info.Note} {s.Subtitle}";
        return filter.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase));
    }
    public ObservableCollection<EventItem> Events { get; } = [];
    public ObservableCollection<CheckItem> Checks { get; } = [];
    public ObservableCollection<SessionChart> Charts { get; } = [];
    public List<MetricChoice> MetricChoices { get; private set; } = [];

    public RelayCommand SaveMetaCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand ExportHtmlCommand { get; }
    public RelayCommand ExportJsonCommand { get; }
    public RelayCommand ExportCsvCommand { get; }
    public int DetailTab { get => _detailTab; set => Set(ref _detailTab, value); }
    public int ChartColumns { get => _chartColumns; private set => Set(ref _chartColumns, value); }
    public bool HasNote => _data is not null && _data.Info.Note.Length > 0;
    public string EventsTabHeader => _data is null ? Loc.T("report.events")
        : Loc.F("sessions.eventsTab", _data.Events.Count(e => e.Kind != EventKind.Marker), _data.Checks.Count(c => c.State == CheckState.NotChecked));

    public void UpdateLayout(double width) => ChartColumns = width > 1100 ? 2 : 1;

    public bool HasFrames => _frameStats.HasData;
    public ChartSeries? FrameChart { get => _frameChart; private set => Set(ref _frameChart, value); }
    public string FramesApp => _framesApp.Length > 0 ? _framesApp : "—";
    public string FpsAverage => Num(_frameStats.AverageFps, "0");
    public string FpsLow1 => Num(_frameStats.Low1Fps, "0");
    public string FpsLow01 => Num(_frameStats.Low01Fps, "0");
    /// <summary>What other programs call "1 % low" for the same frames.</summary>
    public string OtherLows { get; private set; } = "";
    public string FrameMedian => Num(_frameStats.MedianMs, "0.0") + Loc.Unit(" ms");
    public string FrameP99 => Num(_frameStats.P99Ms, "0.0") + Loc.Unit(" ms");
    public string FrameMax => Num(_frameStats.MaxMs, "0") + Loc.Unit(" ms");
    public string FramesCount => _frameStats.HasData ? Loc.F("frames.count", _frameStats.Frames.ToString("N0", Loc.Instance.Localizer.Culture), ValueFormatter.Duration((long)(_frameStats.DurationSeconds * 1000))) : "";
    private string Num(double v, string format) => _frameStats.HasData && double.IsFinite(v) ? v.ToString(format, Loc.Instance.Localizer.Culture) : "—";

    private void BuildFrames(Opened opened)
    {
        _frameStats = opened.Stats;
        var other = opened.Lows;
        OtherLows = _frameStats.HasData ? Loc.F("frames.others", Num(other.CapFrameX, "0"), Num(other.Afterburner, other.Afterburner < 10 ? "0.0" : "0")) : "";
        Raise(nameof(OtherLows));
        RenderFrameChart();
        foreach (string p in new[] { nameof(HasFrames), nameof(FramesApp), nameof(FpsAverage), nameof(FpsLow1), nameof(FpsLow01), nameof(FrameMedian), nameof(FrameP99), nameof(FrameMax), nameof(FramesCount) })
            Raise(p);
    }

    private void RenderFrameChart()
    {
        if (_frameMs.Length == 0) { FrameChart = null; return; }
        FrameChart = ChartSeries.FromRaw(Loc.T("frames.chart"), Units.Milliseconds, MetricKind.Other, _frameAt, _frameMs, (long)From, (long)To, 1500, 1200);
    }
    public RelayCommand ImportCommand { get; }
    public RelayCommand CompareCommand { get; }
    public RelayCommand ResetZoomCommand { get; }
    public RelayCommand ZoomCommand { get; }
    public RelayCommand ShowEventCommand { get; }
    public RelayCommand LoadDemoCommand { get; }
    public RelayCommand StartRecordingCommand { get; }

    public bool IsEmpty => Sessions.Count == 0;
    /// <summary>A handful of recordings is seen at a glance, and the answer needs the room more.</summary>
    public bool WorthFiltering => Sessions.Count > 5 || Filtered;
    /// <summary>Games are recorded by themselves; only when that is switched off a recording has to be started by hand.</summary>
    public string EmptyText => Loc.T(Services.Settings.AutoRecordGames ? "sessions.empty.auto" : "sessions.empty.text");
    /// <summary>Without them Windows does not tell when a game shows a frame, so there would be no FPS and no stutters.</summary>
    public bool NeedsAdmin => !Services.Elevated;
    public RelayCommand RestartAdminCommand => Main.Overview.RestartElevatedCommand;
    public bool HasSelection => _data is not null;
    public bool Loading { get => _loading; private set => Set(ref _loading, value); }
    public bool CanSelectMoreForCompare => Sessions.Count(s => s.SelectedForCompare) < 2;
    public string CompareText => Loc.F("sessions.compare", Sessions.Count(s => s.SelectedForCompare));
    public string CompareHint => Loc.F("sessions.compareHint", Sessions.Count(s => s.SelectedForCompare));

    public SessionItem? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) _ = LoadSelectedAsync(); }
    }

    public string Name { get => _name; set { if (Set(ref _name, value)) Raise(nameof(Edited)); } }
    public string Note { get => _note; set { if (Set(ref _note, value)) Raise(nameof(Edited)); } }
    /// <summary>There is something to save; without it the button stands there for nothing.</summary>
    public bool Edited => _data is not null && (Name != _data.Info.Name || (Note ?? "") != _data.Info.Note);
    public double From { get => _from; set => Set(ref _from, value); }
    public double To { get => _to; set => Set(ref _to, value); }
    public double Cursor { get => _cursor; set => Set(ref _cursor, value); }
    public IReadOnlyList<ChartBand> Bands { get => _bands; private set => Set(ref _bands, value); }

    public string InfoLine
    {
        get
        {
            if (_data is null) return "";
            var i = _data.Info;
            var culture = Loc.Instance.Localizer.Culture;
            // Only what differs from the usual: the answer below matters, not how it was measured.
            return string.Join(" · ", new[]
            {
                i.StartedUtc.ToLocalTime().ToString("f", culture), ValueFormatter.Duration(i.DurationMs), i.PeriodMs == 1000 ? "" : Loc.F("sessions.info.period", i.PeriodMs / 1000.0),
                i.Status == SessionStatus.Completed ? "" : Loc.T("session.status." + i.Status),
            }.Where(s => s.Length > 0));
        }
    }

    public string CoverageLine
    {
        get
        {
            if (_data is null) return "";
            double share = Aggregator.FrameCoverage(_data.FrameOffsetsMs, TimeRange.Whole(_data), _data.Info.PeriodMs);
            if (share >= 0.99) return "";
            return Loc.F("sessions.coverage", (share * 100).ToString("0.0", Loc.Instance.Localizer.Culture));
        }
    }

    public string NoEventsText => _data is not null && !_data.Events.Any(e => e.Kind != EventKind.Marker) ? Loc.T("report.noevents") : "";
    public string ZoomText => _data is null ? "" : Loc.F("sessions.range", ValueFormatter.Duration((long)From), ValueFormatter.Duration((long)To));

    private bool IsCurrentRecording(long id) => Services.Recorder.IsRecording && Services.Recorder.SessionId == id;

    public void SelectSession(long id)
    {
        _fromOutside = true;
        _pendingSelect = id;
        Reload();
    }

    private void Reload()
    {
        bool wanted = _pendingSelect is not null;
        long? keep = _pendingSelect ?? _selected?.Id;
        var compare = Sessions.Where(s => s.SelectedForCompare).Select(s => s.Id).ToHashSet();
        _pendingSelect = null;
        List<SessionInfo> list;
        Dictionary<long, string> apps;
        try
        {
            list = Services.Database.ListSessions();
            apps = Services.Database.ListFrameSessions().ToDictionary(s => s.Id, s => s.App);
        }
        catch (Exception ex) { Main.NoticeDamage(ex); return; }

        var items = list.Select(info => new SessionItem(this, info, apps.GetValueOrDefault(info.Id, "")) { Stats = _knownStats.TryGetValue(info.Id, out var known) ? known : null }).ToList();
        var filters = FiltersOf(items);
        var chosen = _game?.App;
        if (!filters.SequenceEqual(GameFilters))
        {
            // Nothing may be selected while the box gets another list: it would stay empty, whatever it is told afterwards.
            _game = null;
            Raise(nameof(Game));
            GameFilters = filters;
            Raise(nameof(GameFilters));
        }
        _game = GameFilters.FirstOrDefault(g => string.Equals(g.App, chosen, StringComparison.OrdinalIgnoreCase)) ?? GameFilters[0];
        // What was asked for must be seen: a new recording of another game would be hidden by the filter.
        if (wanted && items.FirstOrDefault(s => s.Id == keep) is { } hidden && !Shown(hidden)) (_game, _filter, _onlyWithEvents) = (GameFilters[0], "", false);
        Sessions.Clear();
        foreach (var item in items)
        {
            Sessions.Add(item);
            if (compare.Contains(item.Id)) item.SelectedForCompare = true;
        }
        foreach (string p in new[] { nameof(IsEmpty), nameof(WorthFiltering), nameof(HasGameFilters), nameof(Game), nameof(Filter), nameof(OnlyWithEvents), nameof(FilterCount), nameof(DeleteShownText) }) Raise(p);
        _ = ReadStatsAsync([.. items.Where(s => s.Stats is null && apps.ContainsKey(s.Id) && s.Info.Status != SessionStatus.Recording)]);
        var target = Sessions.FirstOrDefault(s => s.Id == keep) ?? (keep is null ? Sessions.FirstOrDefault(s => !IsCurrentRecording(s.Id)) : null);
        _selected = null;
        Selected = target;
        if (target is null) Clear();
        Main.Compare.OnSessionsChanged();
    }

    private readonly Dictionary<long, FrameStatistics> _knownStats = [];
    private int _reading;

    /// <summary>Counting the frames of an old recording takes a moment the first time; the newest come first, and never beside a game.</summary>
    private async Task ReadStatsAsync(List<SessionItem> items)
    {
        int number = ++_reading;
        foreach (var item in items)
        {
            if (number != _reading || Services.Recorder.IsRecording) return;
            try
            {
                if (await Task.Run(() => Services.Database.FrameStatsCached(item.Id)) is not { } stats) continue;
                item.Stats = _knownStats[item.Id] = stats;
            }
            catch (Exception) { return; /* the list does without */ }
        }
    }

    private void Clear()
    {
        _data = null;
        (_frameAt, _frameMs) = ([], []);
        Events.Clear();
        Checks.Clear();
        Charts.Clear();
        RaiseDetail();
    }

    private async Task LoadSelectedAsync()
    {
        var item = _selected;
        if (item is null) { Clear(); return; }
        Loading = true;
        try
        {
            var opened = await Task.Run(() => Open(Services.Database, item.Id));
            if (_selected != item) return;
            Put(opened);
        }
        finally
        {
            Loading = false;
        }
    }

    /// <summary>Also for made-up recordings in tests and pictures.</summary>
    internal void Put(Opened opened)
    {
        var data = _data = opened.Data;
        _frameAt = opened.FrameAt;
        _frameMs = opened.FrameMs;
        _framesApp = opened.App;
        DetailTab = SummaryTab;
        if (data is null) { Clear(); return; }
        Name = data.Info.Name;
        Note = data.Info.Note;
        BuildDetail(opened);
    }

    private void BuildDetail(Opened opened)
    {
        var data = _data!;
        var loc = Loc.Instance.Localizer;
        Why = opened.Limits is null ? null : new StutterPanel(opened.Stutters, data.Events, opened.Limits, opened.Freezes, opened.GpuUsers, opened.WrongCard);
        Raise(nameof(Why));
        Play = new(PlayAnswer.Of(opened, Why, Services.Elevated, IsCurrentRecording(data.Info.Id), Go));
        Raise(nameof(Play));
        if (_fromOutside) AnswerWanted?.Invoke();
        _fromOutside = false;
        Upgrade = opened.Upgrade is null ? null : new UpgradePanel(opened.Upgrade);
        Raise(nameof(Upgrade));
        Events.Clear();
        // The advice and limits are the same for every event of one rule: show them on the first one only.
        var explained = new HashSet<string>();
        foreach (var ev in data.Events)
        {
            string time = ev.EndMs > ev.StartMs ? $"{ValueFormatter.Duration(ev.StartMs)} – {ValueFormatter.Duration(ev.EndMs)}" : ValueFormatter.Duration(ev.StartMs);
            bool first = explained.Add(ev.RuleId ?? ev.Kind.ToString());
            Events.Add(new EventItem(ev, EventText.Title(ev, loc), time, EventText.SeverityName(ev.Severity, loc),
                (Why?.For(ev) is { Length: > 0 } cause ? cause + "\n" : "") + EventText.Message(ev, loc, data.DeviceName(ev.DeviceKey)), first ? EventText.NextStep(ev, loc) : "", first ? EventText.Limits(ev, loc) : ""));
        }

        Checks.Clear();
        foreach (var c in data.Checks)
        {
            string state = loc["check." + c.State];
            if (c.State == CheckState.NotChecked && c.Missing.Count > 0)
                state += " — " + loc.Format("check.missing", string.Join(", ", c.Missing.Select(m => loc.Has("role." + m) ? loc["role." + m] : m)));
            Checks.Add(new CheckItem(loc[$"rule.{c.RuleId}.name"], state, c.State switch { CheckState.Passed => "✓", CheckState.Triggered => "⚠", _ => "?" }));
        }

        MetricChoices = data.Series.Select((s, i) => (s, i)).Where(x => x.s.S.Any(st => st == SampleStatus.Ok))
            .Select(x => new MetricChoice(x.i, $"{data.DeviceName(x.s.Metric.DeviceKey)} — {x.s.Metric.Name}{(x.s.Metric.Unit.Length > 0 ? ", " + Loc.Unit(x.s.Metric.Unit) : "")}"))
            .ToList();
        Raise(nameof(MetricChoices));

        Charts.Clear();
        var defaults = new[] { MetricRole.CpuLoadTotal, MetricRole.CpuTemperature, MetricRole.GpuLoad, MetricRole.GpuTemperature, MetricRole.CommitPercent, MetricRole.CpuFrequency }
            .Select(role => data.Series.FindIndex(s => s.Metric.Role == role && s.S.Any(x => x == SampleStatus.Ok)))
            .Where(i => i >= 0).Distinct().ToList();
        // Charts show what the events are about first.
        foreach (var ev in data.Events.Where(e => e.MetricKey is not null))
        {
            int i = data.Series.FindIndex(s => s.Metric.Key == ev.MetricKey);
            var related = ev.RuleId == RuleIds.ThermalThrottle
                ? data.Series.FindIndex(s => s.Metric.DeviceKey == ev.DeviceKey && s.Metric.Role is MetricRole.CpuTemperature or MetricRole.GpuTemperature)
                : ev.RuleId == RuleIds.CommitHigh ? data.Series.FindIndex(s => s.Metric.Role == MetricRole.CommitPercent) : i;
            if (related >= 0 && !defaults.Contains(related)) defaults.Insert(0, related);
        }
        for (int n = 0; n < 4; n++)
        {
            var choice = n < defaults.Count ? MetricChoices.FirstOrDefault(c => c.Index == defaults[n]) : null;
            Charts.Add(new SessionChart(this, n, choice ?? MetricChoices.ElementAtOrDefault(n)));
        }

        Bands = data.Events.Select(e => new ChartBand(e.StartMs, e.EndMs, e.RuleId == "frame-stutter" ? Loc.T("chart.stutter") : EventText.Title(e, loc), e.EndMs <= e.StartMs, e.Severity == Severity.Critical, e.Kind == EventKind.Marker)).ToList();
        ResetZoom();
        Runs = opened.Runs;
        foreach (string p in new[] { nameof(Runs), nameof(HasRuns), nameof(SeveralRuns) }) Raise(p);
        BuildFrames(opened);
        RaiseDetail();
    }

    private void RaiseDetail()
    {
        Raise(nameof(HasSelection));
        Raise(nameof(Edited));
        Raise(nameof(HasApp));
        Raise(nameof(NeverRecordText));
        Raise(nameof(InfoLine));
        Raise(nameof(CoverageLine));
        Raise(nameof(NoEventsText));
        Raise(nameof(ZoomText));
        Raise(nameof(HasNote));
        Raise(nameof(EventsTabHeader));
    }

    internal void RenderChart(SessionChart chart)
    {
        if (_data is null || chart.Choice is null) { chart.Series = null; return; }
        var s = _data.Series[chart.Choice.Index];
        chart.Series = ChartSeries.FromRaw($"{_data.DeviceName(s.Metric.DeviceKey)} — {s.Metric.Name}", s.Metric.Unit, s.Metric.Kind, s.T, s.V, (long)From, (long)To, s.MaxGapMs(_data.Info.PeriodMs), 800);
    }

    private void SetRange(double from, double to)
    {
        if (_data is null) return;
        var whole = TimeRange.Whole(_data);
        from = Math.Max(whole.FromMs, from);
        to = Math.Min(whole.ToMs, to);
        if (to - from < 2 * _data.Info.PeriodMs) { double mid = (from + to) / 2; from = mid - _data.Info.PeriodMs * 5; to = mid + _data.Info.PeriodMs * 5; }
        From = from;
        To = to;
        foreach (var c in Charts) RenderChart(c);
        RenderFrameChart();
        Raise(nameof(ZoomText));
    }

    private void ResetZoom()
    {
        if (_data is null) return;
        var whole = TimeRange.Whole(_data);
        SetRange(whole.FromMs, Math.Max(whole.FromMs + 1000, whole.ToMs));
    }

    /// <summary>Zooms every chart to the event with some context on both sides.</summary>
    public void ShowEvent(SessionEvent ev)
    {
        if (_data is null) return;
        long length = Math.Max(ev.EndMs - ev.StartMs, 10_000);
        SetRange(ev.StartMs - length, ev.EndMs + length);
        Cursor = ev.StartMs;
        DetailTab = ev.RuleId == "frame-stutter" && HasFrames ? SummaryTab : ChartsTab;
        if (DetailTab == SummaryTab) ChartWanted?.Invoke();
    }

    private void SaveMeta()
    {
        if (_data is null || _selected is null) return;
        string name = string.IsNullOrWhiteSpace(Name) ? _data.Info.Name : Name.Trim();
        Services.Database.UpdateMeta(_data.Info.Id, name, Note ?? "");
        _data.Info.Name = name;
        _data.Info.Note = Note ?? "";
        Raise(nameof(Edited));
        _pendingSelect = _data.Info.Id;
        Services.NotifySessionsChanged();
    }

    private void Export(bool html)
    {
        if (_data is null) return;
        var preview = new ExportPreviewWindow(_data, html) { Owner = Application.Current.MainWindow };
        if (preview.ShowDialog() != true) return;
        var options = new ExportOptions
        {
            IncludeNote = preview.IncludeNote, AppVersion = Services_AppVersion,
            FrameTimesMs = _frameMs.Length > 0 ? _frameMs : null, FramesApp = _framesApp,
        };
        string safeName = string.Concat(_data.Info.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        var dialog = new SaveFileDialog
        {
            Filter = html ? "HTML|*.html" : "JSON|*.json",
            FileName = $"volt-{(safeName.Length > 0 ? safeName : "session")}{(html ? ".html" : ".json")}",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            if (html) Volt.Core.Files.WholeFile.Text(dialog.FileName, HtmlReport.Build(_data, Loc.Instance.Localizer, options));
            else Volt.Core.Files.WholeFile.Write(dialog.FileName, to => JsonExporter.Export(_data, options, to));
            Main.ShowBanner(Loc.F("common.saved", dialog.FileName));
            if (html && preview.OpenAfterSave) Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Main.ShowBanner(Loc.F("common.saveFailed", ex.Message), error: true);
        }
    }

    private static string Services_AppVersion => Volt.Desktop.Services.AppServices.AppVersion;

    private void ExportCsv()
    {
        if (_data is null) return;
        string safeName = string.Concat(_data.Info.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        var dialog = new SaveFileDialog { Filter = "CSV|*.csv", FileName = $"volt-{(safeName.Length > 0 ? safeName : "session")}.csv" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            Volt.Core.Files.WholeFile.Write(dialog.FileName, to =>
            {
                using var writer = new StreamWriter(to, new UTF8Encoding(true), leaveOpen: true);
                CsvExporter.Export(_data, writer);
            });
            Main.ShowBanner(Loc.F("common.saved", dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Main.ShowBanner(Loc.F("common.saveFailed", ex.Message), error: true);
        }
    }

    private void Import()
    {
        var dialog = new OpenFileDialog { Filter = "Volt JSON|*.json" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var data = JsonExporter.Import(File.ReadAllText(dialog.FileName));
            // Imported traces are analysed again with the current rules.
            var (events, checks) = RuleEngine.Run(data);
            data.Events.RemoveAll(e => e.Kind == EventKind.Rule);
            data.Events.AddRange(events);
            data.Checks.Clear();
            data.Checks.AddRange(checks);
            long id = Services.Database.ImportSession(data);
            _pendingSelect = id;
            Services.NotifySessionsChanged();
            Main.ShowBanner(Loc.F("sessions.imported", data.Info.Name));
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException or IOException)
        {
            Main.ShowBanner(Loc.F("sessions.importFailed", ex.Message), error: true);
        }
    }

    internal void OnCompareSelectionChanged()
    {
        Raise(nameof(CanSelectMoreForCompare));
        Raise(nameof(CompareHint));
        Raise(nameof(CompareText));
    }

    private void CompareSelected()
    {
        var two = Sessions.Where(s => s.SelectedForCompare).Select(s => s.Id).ToList();
        if (two.Count != 2) return;
        // Older session is A, newer is B: "before" and "after".
        var ordered = Sessions.Where(s => two.Contains(s.Id)).OrderBy(s => s.Info.StartedUtc).ToList();
        Main.Compare.Select(ordered[0].Id, ordered[1].Id);
        Main.Navigate(Main.Compare);
    }

    public override void OnLanguageChanged()
    {
        Reload();
        base.OnLanguageChanged();
    }

    public override void OnTick()
    {
        Picker.Tick();
        // While recording, the list shows the growing session without reloading its data.
        if (Services.Recorder.IsRecording)
        {
            var current = Sessions.FirstOrDefault(s => s.Id == Services.Recorder.SessionId);
            if (current is null) Reload();
        }
    }
}
