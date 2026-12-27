using System.Collections.ObjectModel;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed class CompareRowItem(CompareRow row, System.Globalization.CultureInfo culture)
{
    public string Device => row.DeviceName;
    public string Metric => row.Metric.Name;
    public string Unit => row.Metric.Unit;
    public string AvgA => ValueFormatter.Number(row.A.Avg, row.Metric.Kind, culture);
    public string AvgB => ValueFormatter.Number(row.B.Avg, row.Metric.Kind, culture);
    public string DeltaAvg => ValueFormatter.Delta(row.DeltaAvg, row.Metric.Kind, culture);
    public string MaxA => ValueFormatter.Number(row.A.Max, row.Metric.Kind, culture);
    public string MaxB => ValueFormatter.Number(row.B.Max, row.Metric.Kind, culture);
    public string DeltaMax => ValueFormatter.Delta(row.DeltaMax, row.Metric.Kind, culture);
    public string Coverage => $"{(row.A.Coverage * 100).ToString("0", culture)} / {(row.B.Coverage * 100).ToString("0", culture)} %";
    public bool IsKey => row.Metric.Role != MetricRole.None;
}

public sealed class FrameCompareRow(string name, string a, string b, string delta, bool? better)
{
    public string Name { get; } = name;
    public string A { get; } = a;
    public string B { get; } = b;
    public string Delta { get; } = delta;
    /// <summary>true = B is better, false = worse, null = no meaningful change.</summary>
    public string Verdict { get; } = better switch { true => "✓ " + Loc.T("compare.better"), false => "✗ " + Loc.T("compare.worse"), _ => "" };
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

    public CompareViewModel(MainViewModel main) : base(main)
    {
        CompareCommand = new RelayCommand(() => _ = RunAsync(), () => _a is not null && _b is not null && _a.Id != _b.Id);
        SaveHtmlCommand = new RelayCommand(SaveHtml, () => _result is not null);
        SwapCommand = new RelayCommand(() => { (_a, _b) = (_b, _a); Raise(nameof(A)); Raise(nameof(B)); _ = LoadAsync(); });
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
        sb.Append("<tr><th>A</th><td>").Append(E($"{_a?.Name} · {_a?.StartedUtc.ToLocalTime().ToString("g", c)} · {FromA}–{ToA}")).Append("</td></tr>");
        sb.Append("<tr><th>B</th><td>").Append(E($"{_b?.Name} · {_b?.StartedUtc.ToLocalTime().ToString("g", c)} · {FromB}–{ToB}")).Append("</td></tr></table>");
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

    public bool NotEnough => SessionList.Count < 2;
    public bool HasResult => _result is not null;
    public string Error { get => _error; set => Set(ref _error, value); }

    public SessionInfo? A { get => _a; set { if (Set(ref _a, value)) _ = LoadAsync(); } }
    public SessionInfo? B { get => _b; set { if (Set(ref _b, value)) _ = LoadAsync(); } }
    public string FromA { get => _fromA; set => Set(ref _fromA, value); }
    public string ToA { get => _toA; set => Set(ref _toA, value); }
    public string FromB { get => _fromB; set => Set(ref _fromB, value); }
    public string ToB { get => _toB; set => Set(ref _toB, value); }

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
        _ = LoadAsync();
    }

    public override void OnShown()
    {
        if (_a is null && _b is null && SessionList.Count >= 2)
        {
            // Default: the two most recent sessions, older as A.
            _b = SessionList[0];
            _a = SessionList[1];
            Raise(nameof(A));
            Raise(nameof(B));
            _ = LoadAsync();
        }
    }

    private async Task LoadAsync()
    {
        _result = null;
        Rows.Clear();
        Warnings.Clear();
        Raise(nameof(HasResult));
        if (_a is null || _b is null) return;
        long ia = _a.Id, ib = _b.Id;
        var (da, db, fa0, fb0) = await Task.Run(() => (Services.Database.LoadSession(ia), Services.Database.LoadSession(ib),
            Services.Database.LoadFrameTimings(ia), Services.Database.LoadFrameTimings(ib)));
        if (_a?.Id != ia || _b?.Id != ib) return;
        _framesA = fa0;
        _framesB = fb0;
        _dataA = da;
        _dataB = db;
        if (da is null || db is null) return;
        FromA = "0:00";
        ToA = ValueFormatter.Duration(TimeRange.Whole(da).ToMs);
        FromB = "0:00";
        ToB = ValueFormatter.Duration(TimeRange.Whole(db).ToMs);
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
        var da = _dataA;
        var db = _dataB;
        var (framesA, framesB) = (_framesA, _framesB);
        // Two long games are millions of frames: sorting them belongs on a worker thread as well.
        var (result, a, b) = await Task.Run(() => (SessionComparer.Compare(da, new TimeRange(fa, ta), db, new TimeRange(fb, tb)), Pace(framesA, fa, ta), Pace(framesB, fb, tb)));
        if (da != _dataA || db != _dataB) return; // another recording was chosen meanwhile
        _result = result;
        FillFrames(a, b);
        Fill();
    }

    private static (FrameStatistics Stats, double[]? Curve) Pace(List<FrameTiming> frames, long from, long to)
    {
        var times = frames.Where(p => p.OffsetMs >= from && p.OffsetMs <= to).Select(p => p.FrameMs).ToList();
        var stats = FrameStats.Compute(times);
        return (stats, stats.HasData ? FrameStats.PercentileCurve(times) : null);
    }

    private void FillFrames((FrameStatistics Stats, double[]? Curve) a, (FrameStatistics Stats, double[]? Curve) b)
    {
        FrameRows.Clear();
        var (sa, sb) = (a.Stats, b.Stats);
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
        Raise(nameof(HasFrames));
    }

    private void Fill()
    {
        Rows.Clear();
        Warnings.Clear();
        if (_result is null) { Raise(nameof(HasResult)); return; }
        var culture = Loc.Instance.Localizer.Culture;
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
        Fill();
        base.OnLanguageChanged();
    }
}
