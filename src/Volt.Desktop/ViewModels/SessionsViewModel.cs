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

    public SessionItem(SessionsViewModel owner, SessionInfo info)
    {
        _owner = owner;
        Info = info;
    }

    public SessionInfo Info { get; }
    public long Id => Info.Id;
    public string Name => Info.Name;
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

public sealed class EventItem(SessionEvent ev, string title, string time, string severity, string message, string next, string limits)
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

public sealed class CheckItem(string name, string state, string symbol)
{
    public string Kind => Symbol switch { "✓" => "ok", "⚠" => "warn", _ => "none" };
    public string Name { get; } = name;
    public string State { get; } = state;
    public string Symbol { get; } = symbol;
}

/// <summary>A run measured with the key while playing.</summary>
public sealed class RunItem(MeasuredRun run, FrameStatistics stats)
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
    /// <summary>Tabs of a recording: the answer first, then events, then charts. Without frames there is no summary.</summary>
    public const int SummaryTab = 0, EventsTab = 1, ChartsTab = 2;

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
    public UpgradePanel? Upgrade { get; private set; }
    public RelayCommand ShowStutterCommand => _showStutter ??= new RelayCommand(p => { if (p is StutterRow { Event: { } ev }) ShowEvent(ev); });

    public SessionsViewModel(MainViewModel main) : base(main)
    {
        SaveMetaCommand = new RelayCommand(SaveMeta, () => _data is not null && (Name != _data.Info.Name || Note != _data.Info.Note));
        DeleteCommand = new RelayCommand(Delete, () => _selected is not null && !IsCurrentRecording(_selected.Id));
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
                _sessionsView.Filter = o => o is SessionItem s && Matches(s, _filter, _onlyWithEvents);
            }
            return _sessionsView;
        }
    }

    public string Filter { get => _filter; set { if (Set(ref _filter, value ?? "")) { SessionsView.Refresh(); Raise(nameof(FilterCount)); } } }
    public bool OnlyWithEvents { get => _onlyWithEvents; set { if (Set(ref _onlyWithEvents, value)) { SessionsView.Refresh(); Raise(nameof(FilterCount)); } } }
    public string FilterCount => _filter.Length == 0 && !_onlyWithEvents ? "" : Loc.F("sessions.filterCount", Sessions.Count(s => Matches(s, _filter, _onlyWithEvents)), Sessions.Count);

    public static bool Matches(SessionItem s, string filter, bool onlyWithEvents)
    {
        if (onlyWithEvents && s.Info.EventCount == 0) return false;
        string text = $"{s.Name} {s.Info.Note} {s.Subtitle}";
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
    /// <summary>The frames look generated: then the numbers above need a word.</summary>
    public string Bunches { get; private set; } = "";
    public string FrameMedian => Num(_frameStats.MedianMs, "0.0") + " ms";
    public string FrameP99 => Num(_frameStats.P99Ms, "0.0") + " ms";
    public string FrameMax => Num(_frameStats.MaxMs, "0") + " ms";
    public string Stutters => _frameStats.HasData ? _frameStats.Stutters.ToString(Loc.Instance.Localizer.Culture) : "—";
    public string FramesCount => _frameStats.HasData ? Loc.F("frames.count", _frameStats.Frames.ToString("N0", Loc.Instance.Localizer.Culture), ValueFormatter.Duration((long)(_frameStats.DurationSeconds * 1000))) : "";
    private string Num(double v, string format) => _frameStats.HasData && double.IsFinite(v) ? v.ToString(format, Loc.Instance.Localizer.Culture) : "—";

    private void BuildFrames(Opened opened)
    {
        _frameStats = opened.Stats;
        var other = opened.Lows;
        OtherLows = _frameStats.HasData ? Loc.F("frames.others", Num(other.CapFrameX, "0"), Num(other.Afterburner, other.Afterburner < 10 ? "0.0" : "0")) : "";
        Bunches = opened.Bunch > 1 && _frameStats.HasData ? Loc.F("frames.bunches", opened.Bunch, Num(_frameStats.AverageFps / opened.Bunch, "0"), Num(_frameStats.AverageFps, "0")) : "";
        Raise(nameof(OtherLows));
        Raise(nameof(Bunches));
        RenderFrameChart();
        foreach (string p in new[] { nameof(HasFrames), nameof(FramesApp), nameof(FpsAverage), nameof(FpsLow1), nameof(FpsLow01), nameof(FrameMedian), nameof(FrameP99), nameof(FrameMax), nameof(Stutters), nameof(FramesCount) })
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
    /// <summary>Games are recorded by themselves; only when that is switched off a recording has to be started by hand.</summary>
    public string EmptyText => Loc.T(Services.Settings.AutoRecordGames ? "sessions.empty.auto" : "sessions.empty.text");
    /// <summary>Without them Windows does not tell when a game shows a frame, so there would be no FPS and no stutters.</summary>
    public bool NeedsAdmin => !Services.Elevated;
    public RelayCommand RestartAdminCommand => Main.Overview.RestartElevatedCommand;
    public bool HasSelection => _data is not null;
    public bool Loading { get => _loading; private set => Set(ref _loading, value); }
    public bool CanSelectMoreForCompare => Sessions.Count(s => s.SelectedForCompare) < 2;
    public string CompareHint => Loc.F("sessions.compareHint", Sessions.Count(s => s.SelectedForCompare));

    public SessionItem? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) _ = LoadSelectedAsync(); }
    }

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Note { get => _note; set => Set(ref _note, value); }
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
        _pendingSelect = id;
        Reload();
    }

    private void Reload()
    {
        long? keep = _pendingSelect ?? _selected?.Id;
        var compare = Sessions.Where(s => s.SelectedForCompare).Select(s => s.Id).ToHashSet();
        _pendingSelect = null;
        List<SessionInfo> list;
        try { list = Services.Database.ListSessions(); }
        catch (Exception) { return; }

        Sessions.Clear();
        foreach (var info in list)
        {
            var item = new SessionItem(this, info);
            Sessions.Add(item);
            if (compare.Contains(info.Id)) item.SelectedForCompare = true;
        }
        Raise(nameof(IsEmpty));
        Raise(nameof(FilterCount));
        var target = Sessions.FirstOrDefault(s => s.Id == keep) ?? (keep is null ? Sessions.FirstOrDefault(s => !IsCurrentRecording(s.Id)) : null);
        _selected = null;
        Selected = target;
        if (target is null) Clear();
        Main.Compare.OnSessionsChanged();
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
            var data = _data = opened.Data;
            _frameAt = opened.FrameAt;
            _frameMs = opened.FrameMs;
            _framesApp = opened.App;
            DetailTab = _frameMs.Length > 0 ? SummaryTab : EventsTab;
            if (data is null) { Clear(); return; }
            Name = data.Info.Name;
            Note = data.Info.Note;
            BuildDetail(opened);
        }
        finally
        {
            Loading = false;
        }
    }

    private void BuildDetail(Opened opened)
    {
        var data = _data!;
        var loc = Loc.Instance.Localizer;
        Why = opened.Limits is null ? null : new StutterPanel(opened.Stutters, data.Events, opened.Limits, opened.Freezes, opened.GpuUsers, opened.WrongCard);
        Raise(nameof(Why));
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
            .Select(x => new MetricChoice(x.i, $"{data.DeviceName(x.s.Metric.DeviceKey)} — {x.s.Metric.Name}{(x.s.Metric.Unit.Length > 0 ? ", " + x.s.Metric.Unit : "")}"))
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

        Bands = data.Events.Select(e => new ChartBand(e.StartMs, e.EndMs, EventText.Title(e, loc), e.EndMs <= e.StartMs, e.Severity == Severity.Critical)).ToList();
        ResetZoom();
        Runs = opened.Runs;
        foreach (string p in new[] { nameof(Runs), nameof(HasRuns), nameof(SeveralRuns) }) Raise(p);
        BuildFrames(opened);
        RaiseDetail();
    }

    private void RaiseDetail()
    {
        Raise(nameof(HasSelection));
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
    }

    private void SaveMeta()
    {
        if (_data is null || _selected is null) return;
        string name = string.IsNullOrWhiteSpace(Name) ? _data.Info.Name : Name.Trim();
        Services.Database.UpdateMeta(_data.Info.Id, name, Note ?? "");
        _data.Info.Name = name;
        _data.Info.Note = Note ?? "";
        _pendingSelect = _data.Info.Id;
        Services.NotifySessionsChanged();
    }

    private void Delete()
    {
        if (_selected is null) return;
        var answer = MessageBox.Show(Loc.F("sessions.deleteConfirm", _selected.Name), "Volt", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        long id = _selected.Id;
        int index = Sessions.IndexOf(_selected);
        Services.Database.DeleteSession(id);
        _pendingSelect = Sessions.ElementAtOrDefault(index + 1)?.Id ?? Sessions.ElementAtOrDefault(index - 1)?.Id;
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
            if (html) File.WriteAllText(dialog.FileName, HtmlReport.Build(_data, Loc.Instance.Localizer, options), new UTF8Encoding(false));
            else
            {
                using var stream = File.Create(dialog.FileName);
                JsonExporter.Export(_data, options, stream);
            }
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
            using var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true));
            CsvExporter.Export(_data, writer);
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
        // While recording, the list shows the growing session without reloading its data.
        if (Services.Recorder.IsRecording)
        {
            var current = Sessions.FirstOrDefault(s => s.Id == Services.Recorder.SessionId);
            if (current is null) Reload();
        }
    }
}
