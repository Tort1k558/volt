using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using Volt.Bench;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Storage;

namespace Volt.Desktop.ViewModels;

public sealed class BenchRow(BenchResult r, System.Globalization.CultureInfo culture) : SpokenItem
{
    public BenchResult Result => r;
    public string Name => Loc.Instance.Localizer.Has("bench.test." + r.Id) ? Loc.T("bench.test." + r.Id) : r.Id;
    public string Id => r.Id;
    public string Value => r.Ok ? Fmt(r.Median) : "—";
    public string Unit => Loc.Unit(r.Unit);
    public string Range => r.Ok ? $"{Fmt(r.Min)} – {Fmt(r.Max)}" : "";
    public string Spread => r.Ok ? $"±{(r.Spread * 50).ToString("0.0", culture)} %" : "";
    public string ValueText => r.Ok ? $"{Value} {Unit}" : "—";
    /// <summary>Shown on pointing at the result.</summary>
    public string? RangeTip => r.Ok ? Loc.F("bench.rangeTip", Range) : null;
    public string? ReferenceTip => ReferenceText.Length > 0 ? Loc.F("bench.referenceTip", ReferenceText, Unit) : null;
    public string Error => r.Error ?? "";
    public bool Failed => !r.Ok;
    public double Reference => BenchScore.Reference.TryGetValue(r.Id, out double v) ? v : double.NaN;
    public string ReferenceText => double.IsNaN(Reference) ? "" : Fmt(Reference);
    /// <summary>Result relative to the reference machine; above 100 % is faster, also for latency.</summary>
    public double Relative => !r.Ok || double.IsNaN(Reference) ? 0 : r.HigherIsBetter ? r.Median / Reference * 100 : Reference / r.Median * 100;
    public string RelativeText => Relative > 0 ? $"{Relative.ToString("0", culture)} %" : "";
    public double BarWidth => Math.Min(200, Relative);

    private string Fmt(double v) => v.ToString(v >= 100 ? "0" : v >= 10 ? "0.0" : "0.00", culture);
}

public sealed record BenchPill(string Text, string Kind) : SpokenRecord;
public sealed record BenchWhy(string Text) : SpokenRecord;

public sealed class BenchmarkViewModel : PageViewModel
{
    // ---- faster or slower than usual, and why ----
    private List<BenchReport> _earlier = [];
    private BenchVerdict? _verdict;
    public string VerdictTitle => _verdict is null ? "" : Loc.T("bench.verdict." + _verdict.Key);
    public string VerdictText => _verdict switch
    {
        null => "",
        { Runs: 0 } => Loc.T("bench.verdict.first.text"),
        { } v => Loc.F(v.Runs < 3 ? "bench.verdict.few" : "bench.verdict.text", v.Runs) + (_report?.Repeated == true ? " " + Loc.T("bench.verdict.twice") : ""),
    };
    public string VerdictGlyph => _verdict?.Key switch { "slower" => "\uE74B", "faster" => "\uE74A", "mixed" => "\uE8CB", "same" => "\uE73E", _ => "\uE946" };
    public string VerdictBrush => _verdict?.Key switch { "slower" => "WarningBrush", "faster" or "same" => "OkBrush", _ => "Line0Brush" };
    public IReadOnlyList<BenchPill> Deltas => _verdict is null ? [] : _verdict.Deltas.Select(PillOf).ToList();
    public IReadOnlyList<BenchWhy> Why => _verdict is null ? [] : _verdict.Reasons.Select(r => new BenchWhy(Loc.F("bench.why." + r.Key, r.Args))).ToList();
    public string WhyTitle => _verdict is null || Why.Count == 0 ? "" : Loc.T(_verdict.Key switch { "slower" or "mixed" => "bench.why.slower", "faster" => "bench.why.changed", _ => "bench.why.now" });

    internal static BenchPill PillOf(BenchDelta d)
    {
        var c = Loc.Instance.Localizer.Culture;
        string name = Loc.T("bench.cat." + (d.Category == BenchCategory.CpuExtended ? "cpuext" : d.Category.ToString().ToLowerInvariant()));
        string change = d.Verdict == BenchChange.Same ? Loc.T("bench.verdict.asUsual") : (d.Change * 100).ToString("+0;−0", c) + " %";
        return new($"{name}: {change}", d.Verdict switch { BenchChange.Slower => "warn", BenchChange.Faster => "ok", _ => "none" });
    }

    /// <summary>What others load the processor with before the first test, and which program it is most.</summary>
    private static BenchCircumstances Around(CancellationToken token)
    {
        var seen = new BenchCircumstances();
        try
        {
            var state = Volt.Windows.Inventory.BusyWatch.Look(TimeSpan.FromSeconds(3), token);
            seen.BackgroundCpu = state.Cpu;
            if (state.Programs is [var top, ..] && top.Cpu >= state.Cpu * 0.4) seen.BackgroundProgram = FreezeReport.Friendly(top.Name);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* then nothing is said about it */ }
        return seen;
    }

    /// <summary>Notes the highest temperature of the processor until the run has ended.</summary>
    private async Task WatchHeatAsync(BenchCircumstances seen, CancellationToken ended)
    {
        if (!Main.SensorsReady) return;
        seen.CpuLimit = (await Services.LimitsAsync()).Cpu;
        while (!ended.IsCancellationRequested)
        {
            if (Services.CpuTemperature() is { } t && !(t <= seen.CpuMax)) seen.CpuMax = t;
            try { await Task.Delay(1000, ended); } catch (OperationCanceledException) { return; }
        }
    }

    public const string RunKind = "benchmark";
    private CancellationTokenSource? _cts;
    private bool _running;
    private string _progress = "";
    private double _progressValue;
    private BenchReport? _report;
    private VoltDatabase.TestRun? _selectedHistory;
    private bool _cpu = true, _memory = true, _cache = true, _cpuExtended = true, _gpu = true;

    public BenchmarkViewModel(MainViewModel main) : base(main)
    {
        RunCommand = new RelayCommand(() => _ = RunAsync(), () => !Running && (Cpu || CpuExtended || Gpu || Memory || Cache));
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => Running);
        ExportCommand = new RelayCommand(Export, () => _report is not null);
        DeleteHistoryCommand = new RelayCommand(DeleteHistory, () => _selectedHistory is not null && !Running);
        LoadHistory();
    }

    private RelayCommand? _latency;
    public RelayCommand LatencyCommand => _latency ??= new RelayCommand(() => Main.Navigate(Main.Latency));
    public RelayCommand RunCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand DeleteHistoryCommand { get; }
    public ObservableCollection<BenchRow> Rows { get; } = [];
    public ObservableCollection<VoltDatabase.TestRun> History { get; } = [];

    public bool Cpu { get => _cpu; set => Set(ref _cpu, value); }
    public bool Memory { get => _memory; set => Set(ref _memory, value); }
    public bool Cache { get => _cache; set => Set(ref _cache, value); }
    public bool CpuExtended { get => _cpuExtended; set => Set(ref _cpuExtended, value); }
    public bool Gpu { get => _gpu; set => Set(ref _gpu, value); }
    public string ScoreGpu => Score(_report?.Scores.Gpu);
    public string ScoreCpuExtended => Score(_report?.Scores.CpuExtended);

    public bool Running
    {
        get => _running;
        private set { if (Set(ref _running, value)) { Raise(nameof(NotRunning)); Raise(nameof(CanRepeat)); } }
    }
    /// <summary>"" on Intel and AMD.</summary>
    public string ArmNote => Volt.Desktop.Services.AppServices.Arm ? Loc.T("bench.arm") : "";
    public bool NotRunning => !Running;
    public string Progress { get => _progress; private set => Set(ref _progress, value); }
    public double ProgressValue { get => _progressValue; private set => Set(ref _progressValue, value); }

    public bool HasReport => _report is not null;
    /// <summary>Before the first result the button stands in the middle of the page.</summary>
    public bool CanRepeat => HasReport && !Running;
    /// <summary>Made-up results for design checks.</summary>
    public void ShowExample()
    {
        var now = Example();
        BenchReport Before(int days, double factor)
        {
            var r = Example();
            r.StartedUtc = now.StartedUtc.AddDays(-days);
            foreach (var t in r.Results) t.Median *= t.Category == BenchCategory.Memory ? (t.HigherIsBetter ? 1.21 : 0.83) * factor : factor;
            r.Snapshot = new() { RamModules = [new() { ConfiguredSpeed = 3600, CapacityBytes = 16L << 30 }] };
            return r;
        }
        now.Snapshot = new() { RamModules = [new() { ConfiguredSpeed = 2133, CapacityBytes = 16L << 30 }] };
        now.Circumstances = new() { BackgroundCpu = 14, BackgroundProgram = "OneDrive" };
        _earlier = [Before(1, 1.01), Before(8, 0.99), Before(20, 1), Before(40, 1.02)];
        Show(now);
    }

    private static BenchReport Example() => new()
    {
        StartedUtc = DateTime.UtcNow, DurationSeconds = 151,
        Results = BenchScore.Reference.Where(x => !x.Key.StartsWith("disk.", StringComparison.Ordinal)).Select((x, i) => new BenchResult { Id = x.Key, Category = BenchScore.CategoryOf(x.Key), HigherIsBetter = !x.Key.EndsWith("latency", StringComparison.Ordinal), Unit = "MB/s", Median = x.Value * (0.7 + i % 7 * 0.1), Min = x.Value * 0.7, Max = x.Value * 1.3, Spread = 0.02 + i % 3 * 0.01, Samples = [1], Error = i == 3 ? "Example error" : null }).ToList(),
    };
    public BenchReport? Report => _report;
    private CommunityPanel? _community;
    public CommunityPanel Community => _community ??= new CommunityPanel(this);
    public string ScoreOverall => Score(_report?.Scores.Overall);
    public string ScoreCpu => Score(_report?.Scores.Cpu);
    public string ScoreMemory => Score(_report?.Scores.Memory);
    public string ScoreCache => Score(_report?.Scores.Cache);
    public string ScoreInfo => _report is null ? "" : Loc.F("bench.scoreInfo", _report.StartedUtc.ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture));
    public string ReportInfo => _report is null ? "" : Loc.F("bench.reportInfo",
        _report.StartedUtc.ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture), _report.DurationSeconds.ToString("0", Loc.Instance.Localizer.Culture),
        _report.Runtime, _report.LogicalProcessors, _report.VectorBits, _report.MethodVersion) + (_report.Cancelled ? " · " + Loc.T("bench.cancelled") : "");

    public VoltDatabase.TestRun? SelectedHistory
    {
        get => _selectedHistory;
        set
        {
            if (!Set(ref _selectedHistory, value) || value is null || Running) return;
            try { Show(JsonSerializer.Deserialize<BenchReport>(value.Json)); }
            catch (JsonException) { /* unreadable old record */ }
        }
    }

    private static string Score(double? value) => value is { } v ? v.ToString("0", Loc.Instance.Localizer.Culture) : "—";

    private double[]? _trendOverall, _trendCpu;
    private string _trendText = "";
    public double[]? TrendOverall { get => _trendOverall; private set => Set(ref _trendOverall, value); }
    public double[]? TrendCpu { get => _trendCpu; private set => Set(ref _trendCpu, value); }
    public string TrendText { get => _trendText; private set => Set(ref _trendText, value); }
    public bool HasTrend => (TrendOverall?.Length ?? 0) >= 2;

    /// <summary>Overall and CPU scores of the saved runs with the current score formula, oldest first.</summary>
    private void BuildTrend()
    {
        _earlier = History.Select(r => { try { return JsonSerializer.Deserialize<BenchReport>(r.Json); } catch (Exception) { return null; } }).OfType<BenchReport>().ToList();
        var points = Enumerable.Reverse(_earlier)
            .Where(r => r?.Scores is { Overall: not null } s && s.FormulaVersion == BenchScore.FormulaVersion)
            .Select(r => (Overall: r.Scores.Overall!.Value, Cpu: r.Scores.Cpu ?? double.NaN))
            .ToList();
        TrendOverall = points.Count > 0 ? points.Select(p => p.Overall).ToArray() : null;
        TrendCpu = points.Count > 0 && points.All(p => !double.IsNaN(p.Cpu)) ? points.Select(p => p.Cpu).ToArray() : null;
        if (points.Count >= 2)
        {
            double first = points[0].Overall, last = points[^1].Overall, prev = points[^2].Overall;
            var c = Loc.Instance.Localizer.Culture;
            string Pct(double a, double b) => ((b - a) / a * 100).ToString("+0.0;−0.0;0", c) + " %";
            TrendText = Loc.F("bench.trend", Pct(prev, last), Pct(first, last), points.Count);
        }
        else TrendText = "";
        Raise(nameof(HasTrend));
    }

    private void LoadHistory()
    {
        History.Clear();
        try { foreach (var run in Services.Database.ListRuns(RunKind)) History.Add(run); }
        catch (Exception ex) { Main.NoticeDamage(ex); /* history is optional */ }
        BuildTrend();
    }

    private async Task RunAsync()
    {
        if (Main.IsRecording)
        {
            var answer = MessageBox.Show(Loc.T("bench.recordingWarning"), "Volt", MessageBoxButton.OKCancel, MessageBoxImage.Information);
            if (answer != MessageBoxResult.OK) return;
        }
        var categories = new List<BenchCategory>();
        if (Cpu) categories.Add(BenchCategory.Cpu);
        if (CpuExtended) categories.Add(BenchCategory.CpuExtended);
        if (Memory) categories.Add(BenchCategory.Memory);
        if (Cache) categories.Add(BenchCategory.Cache);

        _cts = new CancellationTokenSource();
        Running = true;
        Rows.Clear();
        _report = null;
        RaiseReport();
        try
        {
            var caches = await Task.Run(() => Services.CacheSizes());
            var context = new BenchContext { Caches = caches, Cancellation = _cts.Token };
            var tests = BenchRunner.CreateSuite(categories);
            if (Gpu)
            {
                var adapter = await Task.Run(() => Volt.Gpu.GpuDevice.Enumerate().FirstOrDefault());
                if (adapter is not null) tests.AddRange(Volt.Gpu.GpuBench.CreateSuite(adapter));
            }
            var progress = new Progress<BenchProgress>(p =>
            {
                string name = Loc.Instance.Localizer.Has("bench.test." + p.TestId) ? Loc.T("bench.test." + p.TestId) : p.TestId;
                Progress = p.Run == 0 ? Loc.F("bench.preparing", p.Index + 1, p.Count, name) : Loc.F("bench.running", p.Index + 1, p.Count, name, p.Run, p.Runs);
                ProgressValue = (p.Index + (double)p.Run / (p.Runs + 1)) / p.Count * 100;
            });
            Progress = Loc.T("bench.looking");
            var token = _cts.Token;
            var seen = await Task.Run(() => Around(token));
            using var ended = new CancellationTokenSource();
            var heat = WatchHeatAsync(seen, ended.Token);
            BenchReport report;
            try
            {
                report = await Task.Run(() => BenchRunner.Run(tests, context, progress));
                report.Circumstances = seen;
                // Compared only with what it may be compared with, and for that the PC has to be known.
                report.Snapshot = await Task.Run(Services.SnapshotNow);
                if (BenchCompare.Doubtful(report, _earlier) is { Count: > 0 } slower)
                {
                    Progress = Loc.T("bench.again");
                    var again = await Task.Run(() => BenchRunner.Run(tests.Where(t => slower.Contains(t.Category)).ToList(), context, progress));
                    if (!again.Cancelled) BenchCompare.TakeBetter(report, again);
                }
            }
            finally { ended.Cancel(); await heat; }
            report.AppVersion = AppServices.AppVersion;
            Show(report);
            if (report.Results.Count > 0)
            {
                string summary = Loc.F("bench.summary", ScoreOverall, report.Results.Count);
                Services.Database.SaveRun(RunKind, report.StartedUtc, summary, JsonSerializer.Serialize(report));
                LoadHistory();
            }
            Progress = report.Cancelled ? Loc.T("bench.cancelled") : Loc.T("bench.done");
            ProgressValue = 100;
        }
        catch (Exception ex)
        {
            Progress = Loc.F("bench.failed", ex.Message);
        }
        finally
        {
            Running = false;
            _cts.Dispose();
            _cts = null;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    private void Show(BenchReport? report)
    {
        _report = report;
        _verdict = report is { Results.Count: > 0 } ? BenchCompare.Of(report, _earlier) : null;
        Rows.Clear();
        if (report is not null)
            foreach (var r in report.Results) Rows.Add(new BenchRow(r, Loc.Instance.Localizer.Culture));
        RaiseReport();
    }

    private void RaiseReport()
    {
        foreach (string p in new[] { nameof(HasReport), nameof(CanRepeat), nameof(ScoreOverall), nameof(ScoreCpu), nameof(ScoreMemory), nameof(ScoreCache), nameof(ScoreGpu), nameof(ScoreCpuExtended), nameof(ReportInfo), nameof(ScoreInfo),
            nameof(VerdictTitle), nameof(VerdictText), nameof(VerdictGlyph), nameof(VerdictBrush), nameof(Deltas), nameof(Why), nameof(WhyTitle) })
            Raise(p);
    }

    private void Export()
    {
        if (_report is null) return;
        var dialog = new SaveFileDialog { Filter = "JSON|*.json", FileName = $"volt-benchmark-{_report.StartedUtc.ToLocalTime():yyyyMMdd-HHmm}.json" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            Volt.Core.Files.WholeFile.Text(dialog.FileName, ForExport(_report));
            Main.ShowBanner(Loc.F("common.saved", dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Main.ShowBanner(Loc.F("common.saveFailed", ex.Message), error: true); }
    }

    /// <summary>Which programs run on a PC is nobody else's business.</summary>
    internal static string ForExport(BenchReport report)
    {
        var copy = JsonSerializer.Deserialize<BenchReport>(JsonSerializer.Serialize(report))!;
        if (copy.Circumstances is { } c) c.BackgroundProgram = "";
        return JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true });
    }

    private void DeleteHistory()
    {
        if (_selectedHistory is null) return;
        if (MessageBox.Show(Loc.T("bench.deleteConfirm"), "Volt", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Services.Database.DeleteRun(_selectedHistory.Id);
        LoadHistory();
        Show(null);
    }

    public override void OnLanguageChanged()
    {
        Show(_report);
        base.OnLanguageChanged();
    }

    public void Shutdown() => _cts?.Cancel();
}
