using System.Collections.ObjectModel;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.Controls;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed class CompareRowItem(CompareRow row, System.Globalization.CultureInfo culture) : SpokenItem
{
    public string Device => row.DeviceName;
    public string Metric => row.Metric.Name;
    public string Unit => row.Metric.Unit;
    public string Title => Unit.Length > 0 ? $"{Metric} ({Unit})" : Metric;
    public string AvgA => ValueFormatter.Number(row.A.Avg, row.Metric.Kind, culture);
    public string AvgB => ValueFormatter.Number(row.B.Avg, row.Metric.Kind, culture);
    public string DeltaAvg => ValueFormatter.Delta(row.DeltaAvg, row.Metric.Kind, culture);
    public string MaxA => ValueFormatter.Number(row.A.Max, row.Metric.Kind, culture);
    public string MaxB => ValueFormatter.Number(row.B.Max, row.Metric.Kind, culture);
    public string DeltaMax => ValueFormatter.Delta(row.DeltaMax, row.Metric.Kind, culture);
    public string Coverage => $"{(row.A.Coverage * 100).ToString("0", culture)} / {(row.B.Coverage * 100).ToString("0", culture)} %";
    public bool IsKey => row.Metric.Role != MetricRole.None;
}

public sealed class FrameCompareRow(string name, string a, string b, string delta, bool? better) : SpokenItem
{
    public string Name { get; } = name;
    public string A { get; } = a;
    public string B { get; } = b;
    public string Delta { get; } = delta;
    /// <summary>true = B is better, false = worse, null = no meaningful change.</summary>
    public string Verdict { get; } = better switch { true => "✓ " + Loc.T("compare.better"), false => "✗ " + Loc.T("compare.worse"), _ => "" };
}

/// <summary>What of a recording is compared: all of it or a run the player has measured. Number 0 = all.</summary>
public sealed record CompareSection(int Number, long FromMs, long ToMs)
{
    public string Title => Number == 0 ? Loc.T("compare.whole") : Loc.F("testrun.name", Number);
    public override string ToString() => Title;

    public static List<CompareSection> Of(SessionData data) =>
        [new(0, 0, TimeRange.Whole(data).ToMs), .. MeasuredRuns.Of(data).Select(r => new CompareSection(r.Number, r.FromMs, r.ToMs))];

    /// <summary>Whoever has measured a run means it and not the hour around it. Within one recording the last two runs are compared.</summary>
    public static (CompareSection A, CompareSection B) Default(List<CompareSection> a, List<CompareSection> b, bool sameRecording) =>
        (sameRecording && a.Count > 1 ? a[^2] : a[^1], b[^1]);
}

public sealed class CompareViewModel : PageViewModel
{
    private SessionInfo? _a, _b;
    private SessionData? _dataA, _dataB;
    private List<FrameTiming> _framesA = [], _framesB = [];
    private double[]? _curveA, _curveB;
    private string _fromA = "", _toA = "", _fromB = "", _toB = "";
    private bool _onlyKey = true;
    private string _error = "";
    private CompareResult? _result;
    /// <summary>The times the numbers on the page were made from. Others may have been typed since, without pressing "Compare".</summary>
    private (string FromA, string ToA, string FromB, string ToB, CompareSection? A, CompareSection? B) _told = ("", "", "", "", null, null);

    public CompareViewModel(MainViewModel main) : base(main)
    {
        CompareCommand = new RelayCommand(() => _ = RunAsync(), () => _a is not null && _b is not null);
        SaveHtmlCommand = new RelayCommand(SaveHtml, () => _result is not null);
        SwapCommand = new RelayCommand(Swap, () => _dataA is not null && _dataB is not null);
        CopyPictureCommand = new RelayCommand(() =>
        {
            if (Picture() is not { } picture) return;
            bool copied = ResultPicture.Copy(picture);
            Main.ShowBanner(Loc.T(copied ? "picture.copied" : "picture.failed"), error: !copied);
        }, () => HasFrames);
    }

    /// <summary>The chosen intervals change sides together with their recordings.</summary>
    private void Swap()
    {
        (_a, _b) = (_b, _a);
        (_dataA, _dataB) = (_dataB, _dataA);
        (_framesA, _framesB) = (_framesB, _framesA);
        (_appA, _appB) = (_appB, _appA);
        (SectionsA, SectionsB) = (SectionsB, SectionsA);
        (_sectionA, _sectionB) = (_sectionB, _sectionA);
        (_fromA, _toA, _fromB, _toB) = (_fromB, _toB, _fromA, _toA);
        RaiseSides();
        _ = RunAsync();
    }

    private void RaiseSides()
    {
        // Nothing may be selected while a box gets another list: it would stay empty, whatever it is told afterwards.
        var (a, b) = (_sectionA, _sectionB);
        (_sectionA, _sectionB) = (null, null);
        foreach (string p in new[] { nameof(SectionA), nameof(SectionB), nameof(SectionsA), nameof(SectionsB) }) Raise(p);
        (_sectionA, _sectionB) = (a, b);
        foreach (string p in new[] { nameof(A), nameof(B), nameof(HasSectionsA), nameof(HasSectionsB), nameof(SectionA), nameof(SectionB), nameof(FromA), nameof(ToA), nameof(FromB), nameof(ToB) }) Raise(p);
    }

    // ---- a run instead of the whole recording ----
    private string _appA = "", _appB = "";
    private CompareSection? _sectionA, _sectionB;
    public List<CompareSection> SectionsA { get; private set; } = [];
    public List<CompareSection> SectionsB { get; private set; } = [];
    public bool HasSectionsA => SectionsA.Count > 1;
    public bool HasSectionsB => SectionsB.Count > 1;
    /// <summary>Null after somebody has typed times of his own.</summary>
    public CompareSection? SectionA { get => _sectionA; set { if (value is null || value == _sectionA) return; UseA(value); RaiseSides(); _ = RunAsync(); } }
    public CompareSection? SectionB { get => _sectionB; set { if (value is null || value == _sectionB) return; UseB(value); RaiseSides(); _ = RunAsync(); } }
    private void UseA(CompareSection s) => (_sectionA, _fromA, _toA) = (s, ValueFormatter.Duration(s.FromMs), ValueFormatter.Duration(s.ToMs));
    private void UseB(CompareSection s) => (_sectionB, _fromB, _toB) = (s, ValueFormatter.Duration(s.FromMs), ValueFormatter.Duration(s.ToMs));

    // ---- the answer ----
    private RunComparison? _verdict;
    private FrameStatistics _statsA, _statsB;
    public bool HasVerdict => _verdict is not null;
    public string VerdictTitle => _verdict is { } v ? TitleOf(v) : "";
    public string VerdictText => _verdict is { } v ? TextOf(v, _statsA, _statsB) : "";
    public string VerdictBadge => _verdict is { Outcome: not (RunOutcome.Short or RunOutcome.Generated) } v ? Percent(v.Average) + " FPS" : "";
    public string VerdictKind => _verdict?.Outcome switch { RunOutcome.Better => "ok", RunOutcome.Worse => "bad", RunOutcome.Mixed or RunOutcome.Generated => "warn", _ => "none" };

    private static string Percent(double share) => (share * 100).ToString("+0;−0;0", Loc.Instance.Localizer.Culture) + " %";

    internal static string TitleOf(RunComparison v) => v.Outcome switch
    {
        RunOutcome.Better => Loc.T(v.AverageSign > 0 ? "compare.verdict.faster" : "compare.verdict.smoother"),
        RunOutcome.Worse => Loc.T(v.AverageSign < 0 ? "compare.verdict.slower" : "compare.verdict.rougher"),
        RunOutcome.Mixed => Loc.T(v.AverageSign > 0 ? "compare.verdict.moreFps" : "compare.verdict.fewerFps"),
        RunOutcome.Same => Loc.T("compare.verdict.same"),
        RunOutcome.Generated => Loc.T("compare.verdict.generated"),
        _ => Loc.F("compare.verdict.short", (int)RunVerdict.LeastSeconds),
    };

    internal static string TextOf(RunComparison v, FrameStatistics a, FrameStatistics b)
    {
        var c = Loc.Instance.Localizer.Culture;
        if (v.Outcome == RunOutcome.Short) return "";
        if (v.Outcome == RunOutcome.Generated) return Loc.T("compare.verdict.generated.text");
        string text = Loc.F("compare.verdict.numbers", a.AverageFps.ToString("0", c), b.AverageFps.ToString("0", c), a.Low1Fps.ToString("0", c), b.Low1Fps.ToString("0", c));
        return v.Outcome == RunOutcome.Same ? text + " " + Loc.F("compare.verdict.same.text", (v.AverageLimit * 100).ToString("0", c)) : text;
    }

    internal PictureContent? Picture()
    {
        if (!HasFrames || _dataA is null || _dataB is null || _a is null || _b is null) return null;
        var c = Loc.Instance.Localizer.Culture;
        bool sameGame = _appA.Equals(_appB, StringComparison.OrdinalIgnoreCase), sameRecording = _a.Id == _b.Id;
        string Game(string app) => app.Length > 0 ? app : Loc.T("games.unknownApp");
        PictureRow Row(string side, string recording, CompareSection? section, FrameStatistics s, List<FrameTiming> frames, string from, string to) => new(
            side + "  " + (sameRecording ? section?.Title ?? $"{from} – {to}" : recording),
            [s.AverageFps.ToString("0", c), s.Low1Fps.ToString("0", c), s.Low01Fps.ToString("0", c), (s.Stutters / Math.Max(1e-9, s.DurationSeconds / 60)).ToString("0.0", c)],
            ValueFormatter.TryParseDuration(from, out long f) && ValueFormatter.TryParseDuration(to, out long t) ? Within(frames, f, t) : []);
        string pcA = ResultPicture.PcLine(_dataA.Info.Snapshot), pcB = ResultPicture.PcLine(_dataB.Info.Snapshot);
        return new(sameGame ? Game(_appA) : $"{Game(_appA)} / {Game(_appB)}",
            Loc.F("compare.picture.time", ValueFormatter.Duration((long)(_statsA.DurationSeconds * 1000)), ValueFormatter.Duration((long)(_statsB.DurationSeconds * 1000))),
            VerdictTitle + (VerdictBadge.Length > 0 ? $"  ({VerdictBadge})" : ""),
            [Loc.T("frames.avg"), Loc.T("frames.low1"), Loc.T("frames.low01"), Loc.T("games.col.stutters")],
            [Row("A", _a.Name, _told.A, _statsA, _framesA, _told.FromA, _told.ToA), Row("B", _b.Name, _told.B, _statsB, _framesB, _told.FromB, _told.ToB)],
            pcA == pcB ? [pcA] : ["A:  " + pcA, "B:  " + pcB]);
    }

    public ObservableCollection<SessionInfo> SessionList { get; } = [];
    public ObservableCollection<CompareRowItem> Rows { get; } = [];
    public ObservableCollection<string> Warnings { get; } = [];
    public ObservableCollection<FrameCompareRow> FrameRows { get; } = [];
    public bool HasFrames => FrameRows.Count > 0;
    public double[]? CurveA { get => _curveA; private set => Set(ref _curveA, value); }
    public double[]? CurveB { get => _curveB; private set => Set(ref _curveB, value); }
    public RelayCommand CompareCommand { get; }
    public RelayCommand SwapCommand { get; }
    public RelayCommand SaveHtmlCommand { get; }
    public RelayCommand CopyPictureCommand { get; }

    /// <summary>Self-contained HTML: both sessions, the ranges, warnings, frames and every compared metric.</summary>
    public string BuildHtml()
    {
        static string E(string s) => System.Net.WebUtility.HtmlEncode(s);
        var c = Loc.Instance.Localizer.Culture;
        var sb = new System.Text.StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"").Append(E(Loc.Instance.Language)).Append("\"><head><meta charset=\"utf-8\"><title>Volt — ").Append(E(Loc.T("nav.compare"))).Append("</title><style>")
          .Append(":root{color-scheme:light dark}body{font:14px/1.5 \"Segoe UI\",system-ui,sans-serif;max-width:1100px;margin:24px auto;padding:0 16px}")
          .Append("table{border-collapse:collapse;width:100%;margin-bottom:16px}th,td{text-align:left;padding:3px 8px;border-bottom:1px solid #8884}td.n{text-align:right;font-variant-numeric:tabular-nums}")
          .Append(".better{color:#2a9d4b}.worse{color:#d1453b}.warn{color:#c98a00}</style></head><body>");
        sb.Append("<h1>Volt — ").Append(E(Loc.T("nav.compare"))).Append("</h1><table>");
        sb.Append("<tr><th>A</th><td>").Append(E($"{_a?.Name} · {_a?.StartedUtc.ToLocalTime().ToString("g", c)} · {_told.FromA}–{_told.ToA}")).Append("</td></tr>");
        sb.Append("<tr><th>B</th><td>").Append(E($"{_b?.Name} · {_b?.StartedUtc.ToLocalTime().ToString("g", c)} · {_told.FromB}–{_told.ToB}")).Append("</td></tr></table>");
        if (HasVerdict) sb.Append("<h2>").Append(E(VerdictTitle)).Append("</h2><p>").Append(E(VerdictText)).Append("</p>");
        foreach (var w in Warnings) sb.Append("<p class=\"warn\">").Append(E(w)).Append("</p>");
        if (FrameRows.Count > 0)
        {
            sb.Append("<h2>").Append(E(Loc.T("compare.frames.title"))).Append("</h2><table><tr><th>").Append(E(Loc.T("report.col.metric"))).Append("</th><th>A</th><th>B</th><th>B − A</th><th></th></tr>");
            foreach (var r in FrameRows)
            {
                string cls = r.Verdict.StartsWith('✓') ? "better" : r.Verdict.StartsWith('✗') ? "worse" : "";
                sb.Append("<tr><td>").Append(E(r.Name)).Append("</td><td class=\"n\">").Append(E(r.A)).Append("</td><td class=\"n\">").Append(E(r.B))
                  .Append("</td><td class=\"n\">").Append(E(r.Delta)).Append("</td><td class=\"").Append(cls).Append("\">").Append(E(r.Verdict)).Append("</td></tr>");
            }
            sb.Append("</table>");
        }
        sb.Append("<h2>").Append(E(Loc.T("report.aggregates"))).Append("</h2><table><tr>");
        foreach (string k in new[] { "report.col.device", "report.col.metric", "report.col.unit", "compare.col.avgA", "compare.col.avgB", "compare.col.deltaAvg", "compare.col.maxA", "compare.col.maxB", "compare.col.deltaMax", "compare.col.coverage" })
            sb.Append("<th>").Append(E(Loc.T(k))).Append("</th>");
        sb.Append("</tr>");
        foreach (var r in _result!.Rows.Select(r => new CompareRowItem(r, c)))
            sb.Append("<tr><td>").Append(E(r.Device)).Append("</td><td>").Append(E(r.Metric)).Append("</td><td>").Append(E(r.Unit))
              .Append("</td><td class=\"n\">").Append(E(r.AvgA)).Append("</td><td class=\"n\">").Append(E(r.AvgB)).Append("</td><td class=\"n\"><b>").Append(E(r.DeltaAvg))
              .Append("</b></td><td class=\"n\">").Append(E(r.MaxA)).Append("</td><td class=\"n\">").Append(E(r.MaxB)).Append("</td><td class=\"n\"><b>").Append(E(r.DeltaMax))
              .Append("</b></td><td class=\"n\">").Append(E(r.Coverage)).Append("</td></tr>");
        sb.Append("</table><p>").Append(E(Loc.T("compare.legend"))).Append("</p><p>").Append(E(Loc.T("report.privacy"))).Append("</p></body></html>");
        return sb.ToString();
    }

    private void SaveHtml()
    {
        if (SaveDialog.Ask("HTML|*.html", $"volt-compare-{DateTime.Now:yyyy-MM-dd}.html") is not { } path) return;
        try
        {
            System.IO.File.WriteAllText(path, BuildHtml(), new System.Text.UTF8Encoding(false));
            Main.ShowBanner(Loc.F("common.saved", path));
        }
        catch (Exception ex) { Main.ShowBanner(Loc.F("common.saveFailed", ex.Message), error: true); }
    }

    /// <summary>One recording is enough when it holds two runs; then both sides have been chosen already.</summary>
    public bool NotEnough => SessionList.Count < 2 && (_a is null || _b is null);
    public bool HasResult => _result is not null;
    public string Error { get => _error; set => Set(ref _error, value); }

    public SessionInfo? A { get => _a; set { if (Set(ref _a, value)) _ = LoadAsync(); } }
    public SessionInfo? B { get => _b; set { if (Set(ref _b, value)) _ = LoadAsync(); } }
    public string FromA { get => _fromA; set { if (Set(ref _fromA, value)) TypedA(); } }
    public string ToA { get => _toA; set { if (Set(ref _toA, value)) TypedA(); } }
    public string FromB { get => _fromB; set { if (Set(ref _fromB, value)) TypedB(); } }
    public string ToB { get => _toB; set { if (Set(ref _toB, value)) TypedB(); } }
    private void TypedA() { _sectionA = null; Raise(nameof(SectionA)); }
    private void TypedB() { _sectionB = null; Raise(nameof(SectionB)); }

    public bool OnlyKey
    {
        get => _onlyKey;
        set { if (Set(ref _onlyKey, value)) Fill(); }
    }

    public string Legend => Loc.T("compare.legend");

    public void OnSessionsChanged()
    {
        long? a = _a?.Id, b = _b?.Id;
        SessionList.Clear();
        foreach (var s in Services.Database.ListSessions().Where(s => s.Status != SessionStatus.Recording)) SessionList.Add(s);
        _a = SessionList.FirstOrDefault(s => s.Id == a);
        _b = SessionList.FirstOrDefault(s => s.Id == b);
        Raise(nameof(A));
        Raise(nameof(B));
        Raise(nameof(NotEnough));
    }

    public void Select(long a, long b)
    {
        _a = SessionList.FirstOrDefault(s => s.Id == a);
        _b = SessionList.FirstOrDefault(s => s.Id == b);
        Raise(nameof(A));
        Raise(nameof(B));
        Raise(nameof(NotEnough));
        _ = LoadAsync();
    }

    public override void OnShown()
    {
        if (_a is null && _b is null && SessionList.Count >= 2)
        {
            // Default: the newest recording of a game and the one of the same game before it; two different games say nothing.
            var games = Services.Database.ListFrameSessions().Where(s => SessionList.Any(x => x.Id == s.Id)).OrderByDescending(s => s.StartedUtc).ToList();
            var newest = games.FirstOrDefault(s => s.App.Length > 0 && games.Count(x => x.App.Equals(s.App, StringComparison.OrdinalIgnoreCase)) > 1);
            var before = newest is null ? null : games.First(s => s.Id != newest.Id && s.App.Equals(newest.App, StringComparison.OrdinalIgnoreCase));
            _b = SessionList.FirstOrDefault(s => s.Id == newest?.Id) ?? SessionList[0];
            _a = SessionList.FirstOrDefault(s => s.Id == before?.Id) ?? SessionList[1];
            Raise(nameof(A));
            Raise(nameof(B));
            _ = LoadAsync();
        }
    }

    private async Task LoadAsync()
    {
        _result = null;
        (_dataA, _dataB) = (null, null);
        Rows.Clear();
        Warnings.Clear();
        FillFrames(default, default);
        Raise(nameof(HasResult));
        if (_a is null || _b is null) return;
        long ia = _a.Id, ib = _b.Id;
        var (da, db, fa0, fb0) = await Task.Run(() => (Services.Database.LoadSession(ia), Services.Database.LoadSession(ib),
            Services.Database.LoadFrameTimings(ia), Services.Database.LoadFrameTimings(ib)));
        var (appA, appB) = (Services.Database.FramesApp(ia), Services.Database.FramesApp(ib));
        if (_a?.Id != ia || _b?.Id != ib) return;
        (_appA, _appB) = (appA, appB);
        _framesA = fa0;
        _framesB = fb0;
        _dataA = da;
        _dataB = db;
        if (da is null || db is null) return;
        (SectionsA, SectionsB) = (CompareSection.Of(da), CompareSection.Of(db));
        var (first, second) = CompareSection.Default(SectionsA, SectionsB, ia == ib);
        UseA(first);
        UseB(second);
        RaiseSides();
        await RunAsync();
    }

    private async Task RunAsync()
    {
        Error = "";
        if (_dataA is null || _dataB is null) return;
        if (!ValueFormatter.TryParseDuration(FromA, out long fa) || !ValueFormatter.TryParseDuration(ToA, out long ta) ||
            !ValueFormatter.TryParseDuration(FromB, out long fb) || !ValueFormatter.TryParseDuration(ToB, out long tb) || ta <= fa || tb <= fb)
        {
            Error = Loc.T("compare.badRange");
            return;
        }
        var told = (FromA, ToA, FromB, ToB, _sectionA, _sectionB);
        var da = _dataA;
        var db = _dataB;
        var (framesA, framesB) = (_framesA, _framesB);
        // Two long games are millions of frames: sorting them belongs on a worker thread as well.
        int number = ++_calculation;
        var (result, a, b, verdict) = await Task.Run(() =>
        {
            var (x, y) = (Within(framesA, fa, ta), Within(framesB, fb, tb));
            return (SessionComparer.Compare(da, new TimeRange(fa, ta), db, new TimeRange(fb, tb)), Pace(x), Pace(y), RunVerdict.Judge(x, y));
        });
        if (number != _calculation || da != _dataA || db != _dataB) return; // something else was chosen meanwhile
        _result = result;
        _told = told;
        _verdict = verdict;
        FillFrames(a, b);
        Fill();
    }

    private int _calculation;

    private static List<double> Within(List<FrameTiming> frames, long from, long to) => frames.Where(p => p.OffsetMs >= from && p.OffsetMs <= to).Select(p => p.FrameMs).ToList();

    private static (FrameStatistics Stats, double[]? Curve) Pace(List<double> times)
    {
        var stats = FrameStats.Compute(times);
        return (stats, stats.HasData ? FrameStats.PercentileCurve(times) : null);
    }

    private void FillFrames((FrameStatistics Stats, double[]? Curve) a, (FrameStatistics Stats, double[]? Curve) b)
    {
        FrameRows.Clear();
        var (sa, sb) = (a.Stats, b.Stats);
        (_statsA, _statsB) = (sa, sb);
        if (!sa.HasData || !sb.HasData) _verdict = null; // a comparison of sensors alone
        CurveA = a.Curve;
        CurveB = b.Curve;
        if (sa.HasData && sb.HasData)
        {
            var c = Loc.Instance.Localizer.Culture;
            void Row(string key, double a, double b, string format, bool higherIsBetter)
            {
                double change = a != 0 ? (b - a) / Math.Abs(a) * 100 : double.NaN;
                // Changes under 3 % are within run-to-run noise of frame times and are not marked.
                bool? better = double.IsFinite(change) && Math.Abs(change) >= 3 ? (change > 0) == higherIsBetter : null;
                string delta = (b - a).ToString("+" + format + ";−" + format + ";0", c) + (double.IsFinite(change) ? $" ({change.ToString("+0;−0;0", c)} %)" : "");
                FrameRows.Add(new FrameCompareRow(Loc.T(key), a.ToString(format, c), b.ToString(format, c), delta, better));
            }
            Row("frames.avg", sa.AverageFps, sb.AverageFps, "0.0", true);
            Row("frames.low1", sa.Low1Fps, sb.Low1Fps, "0.0", true);
            Row("frames.low01", sa.Low01Fps, sb.Low01Fps, "0.0", true);
            Row("frames.median", sa.MedianMs, sb.MedianMs, "0.00", false);
            Row("frames.p99", sa.P99Ms, sb.P99Ms, "0.00", false);
            Row("frames.max", sa.MaxMs, sb.MaxMs, "0.0", false);
            Row("compare.frames.stuttersPerMin", sa.Stutters / Math.Max(1e-9, sa.DurationSeconds / 60), sb.Stutters / Math.Max(1e-9, sb.DurationSeconds / 60), "0.0", false);
        }
        foreach (string p in new[] { nameof(HasFrames), nameof(HasVerdict), nameof(VerdictTitle), nameof(VerdictText), nameof(VerdictBadge), nameof(VerdictKind) }) Raise(p);
    }

    private void Fill()
    {
        Rows.Clear();
        Warnings.Clear();
        if (_result is null) { Raise(nameof(HasResult)); return; }
        var culture = Loc.Instance.Localizer.Culture;
        if (_appA.Length > 0 && _appB.Length > 0 && !_appA.Equals(_appB, StringComparison.OrdinalIgnoreCase)) Warnings.Add("⚠ " + Loc.F("compare.warn.game", _appA, _appB));
        foreach (var row in _result.Rows.Select(r => new CompareRowItem(r, culture)).Where(r => !OnlyKey || r.IsKey)) Rows.Add(row);
        foreach (var w in _result.Warnings)
        {
            string a = w.A, b = w.B;
            if (w.Key == "compare.warn.status")
            {
                a = Loc.T("session.status." + w.A);
                b = Loc.T("session.status." + w.B);
            }
            if (w.Key == "compare.warn.gaps") (a, b) = (a.Replace(".", culture.NumberFormat.NumberDecimalSeparator), b.Replace(".", culture.NumberFormat.NumberDecimalSeparator));
            Warnings.Add("⚠ " + Loc.F(w.Key, a, b));
        }
        Raise(nameof(HasResult));
    }

    public override void OnLanguageChanged()
    {
        FillFrames((_statsA, CurveA), (_statsB, CurveB));
        // The names of the sections are texts as well; new lists make the boxes read them again.
        (SectionsA, SectionsB) = ([.. SectionsA], [.. SectionsB]);
        Fill();
        base.OnLanguageChanged();
        RaiseSides();
    }
}
