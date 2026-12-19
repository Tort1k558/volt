using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Volt.Bench;
using Volt.Core.Localization;
using Volt.Desktop.Controls;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed class DpcRow(Volt.Windows.Latency.DriverLatency d, double seconds)
{
    private static string Us(double v) => v <= 0 ? "—" : v.ToString(v >= 100 ? "0" : "0.0", Loc.Instance.Localizer.Culture);
    public string Driver => d.Driver;
    public string DpcCount => d.DpcCount.ToString("N0", Loc.Instance.Localizer.Culture);
    public string DpcMax => Us(d.DpcMaxUs);
    public string DpcAvg => d.DpcCount == 0 ? "—" : Us(d.DpcTotalUs / d.DpcCount);
    public string IsrCount => d.IsrCount.ToString("N0", Loc.Instance.Localizer.Culture);
    public string IsrMax => Us(d.IsrMaxUs);
    public string Cpu => (d.CpuShare(seconds) * 100).ToString("0.000", Loc.Instance.Localizer.Culture) + " %";
    public double Max => d.MaxUs;
    public string Verdict => d.MaxUs >= 1000 ? "⛔ " + Loc.T("dpc.verdict.bad") : d.MaxUs >= 500 ? "⚠ " + Loc.T("dpc.verdict.warn") : "✓";
}

public sealed class LatencySummaryRow(string name, string value, string note)
{
    public string Name { get; } = name;
    public string Value { get; } = value;
    public string Note { get; } = note;
}

/// <summary>Memory/cache latency curve and core-to-core latency matrix.</summary>
public sealed class LatencyViewModel : PageViewModel
{
    public const string RunKind = "latency";
    private CancellationTokenSource? _cts;
    private bool _running;
    private string _progress = "";
    private IReadOnlyList<LatencyPoint>? _curve;
    private double[,]? _matrix;
    private IReadOnlyList<(long Bytes, string Label)>? _markers;
    private DateTime _measuredUtc;
    private string _dpcStatus = "";
    private int _dpcSecondsIndex = 1;

    public LatencyViewModel(MainViewModel main) : base(main)
    {
        RunCurveCommand = new RelayCommand(() => _ = RunAsync(curve: true, matrix: false), () => !Running);
        RunMatrixCommand = new RelayCommand(() => _ = RunAsync(curve: false, matrix: true), () => !Running);
        RunAllCommand = new RelayCommand(() => _ = RunAsync(curve: true, matrix: true), () => !Running);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => Running);
        ExportCommand = new RelayCommand(Export, () => _curve is not null || _matrix is not null);
        RunDpcCommand = new RelayCommand(() => _ = RunDpcAsync(), () => !Running && Services.Elevated);
        RestartAdminCommand = new RelayCommand(() => Main.Overview.RestartElevatedCommand.Execute(null), () => !Services.Elevated);
        LoadLast();
    }

    public RelayCommand RunCurveCommand { get; }
    public RelayCommand RunMatrixCommand { get; }
    public RelayCommand RunAllCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand RunDpcCommand { get; }
    public RelayCommand RestartAdminCommand { get; }
    public ObservableCollection<DpcRow> DpcRows { get; } = [];
    public bool Elevated => Services.Elevated;
    public string DpcStatus { get => _dpcStatus; private set => Set(ref _dpcStatus, value); }
    public string[] DpcDurations => [Loc.F("dpc.seconds", 10), Loc.F("dpc.seconds", 30), Loc.F("stress.minutes", 2), Loc.F("stress.minutes", 5)];
    public int DpcSecondsIndex { get => _dpcSecondsIndex; set => Set(ref _dpcSecondsIndex, value); }

    private async Task RunDpcAsync()
    {
        Running = true;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var duration = TimeSpan.FromSeconds(DpcSecondsIndex switch { 0 => 10, 2 => 120, 3 => 300, _ => 30 });
        try
        {
            DpcStatus = Loc.T("dpc.running");
            var progress = new Progress<double>(p => DpcStatus = Loc.F("dpc.progress", (p * 100).ToString("0")));
            var report = await Task.Run(() => Volt.Windows.Latency.DpcMonitor.Measure(duration, token, progress));
            DpcRows.Clear();
            if (report.Error is not null) { DpcStatus = Loc.F("dpc.failed", report.Error); return; }
            foreach (var d in report.Drivers) DpcRows.Add(new DpcRow(d, report.Seconds));
            var culture = Loc.Instance.Localizer.Culture;
            var worst = report.Drivers.FirstOrDefault();
            DpcStatus = Loc.F("dpc.done", report.Seconds.ToString("0", culture), report.MaxDpcUs.ToString("0", culture), report.MaxIsrUs.ToString("0", culture), worst?.Driver ?? "—")
                        + " " + (Math.Max(report.MaxDpcUs, report.MaxIsrUs) >= 500 ? Loc.T("dpc.summary.bad") : Loc.T("dpc.summary.ok"));
        }
        catch (Exception ex)
        {
            DpcStatus = Loc.F("dpc.failed", ex.Message);
        }
        finally
        {
            Running = false;
            _cts?.Dispose();
            _cts = null;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
    public ObservableCollection<LatencySummaryRow> Summary { get; } = [];

    public bool Running { get => _running; private set { if (Set(ref _running, value)) Raise(nameof(NotRunning)); } }
    public bool NotRunning => !Running;
    public string Progress { get => _progress; private set => Set(ref _progress, value); }
    public IReadOnlyList<LatencyPoint>? Curve { get => _curve; private set { Set(ref _curve, value); Raise(nameof(HasCurve)); } }
    public double[,]? Matrix { get => _matrix; private set { Set(ref _matrix, value); Raise(nameof(HasMatrix)); } }
    public IReadOnlyList<(long Bytes, string Label)>? Markers { get => _markers; private set => Set(ref _markers, value); }
    public bool HasCurve => _curve is not null;
    public bool HasMatrix => _matrix is not null;

    private sealed class Saved
    {
        public DateTime MeasuredUtc { get; set; }
        public List<LatencyPoint>? Curve { get; set; }
        public double[][]? Matrix { get; set; }
    }

    private void LoadLast()
    {
        try
        {
            var last = Services.Database.ListRuns(RunKind).FirstOrDefault();
            if (last is null) return;
            var saved = JsonSerializer.Deserialize<Saved>(last.Json);
            if (saved is null) return;
            _measuredUtc = saved.MeasuredUtc;
            Curve = saved.Curve;
            Matrix = saved.Matrix is null ? null : ToMatrix(saved.Matrix);
        }
        catch (Exception) { /* old or damaged record */ }
    }

    public override void OnShown()
    {
        if (Markers is null) _ = Task.Run(BuildMarkers);
        BuildSummary();
    }

    private void BuildMarkers()
    {
        var caches = Services.CacheSizes();
        var markers = new List<(long, string)> { (caches.L1Data, "L1d"), (caches.L2, "L2"), (caches.L3, "L3") };
        Ui(() => { Markers = markers; BuildSummary(); });
    }

    private async Task RunAsync(bool curve, bool matrix)
    {
        if (Main.IsRecording) Main.ShowBanner(Loc.T("latency.recordingNote"));
        Running = true;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        try
        {
            if (curve)
            {
                var sizes = LatencyProbe.CurveSizes();
                var progress = new Progress<(int Index, int Count)>(p => Progress = Loc.F("latency.progress.curve", p.Index, p.Count));
                Curve = await Task.Run(() => LatencyProbe.MeasureCurve(sizes, 0.15, progress, token), token);
            }
            if (matrix)
            {
                var progress = new Progress<(int Done, int Total)>(p => Progress = Loc.F("latency.progress.matrix", p.Done, p.Total));
                Matrix = await Task.Run(() => LatencyProbe.MeasureCoreToCore(Environment.ProcessorCount, 4000, progress, token), token);
            }
            _measuredUtc = DateTime.UtcNow;
            Progress = Loc.T("bench.done");
            Save();
        }
        catch (OperationCanceledException)
        {
            Progress = Loc.T("bench.cancelled");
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
            BuildSummary();
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    private void Save()
    {
        try
        {
            var saved = new Saved { MeasuredUtc = _measuredUtc, Curve = _curve?.ToList(), Matrix = _matrix is null ? null : FromMatrix(_matrix) };
            Services.Database.SaveRun(RunKind, _measuredUtc, Loc.T("nav.latency"), JsonSerializer.Serialize(saved));
        }
        catch (Exception) { /* history is optional */ }
    }

    /// <summary>Plain-language reading of the measurements: level latencies and the slowest core pair.</summary>
    private void BuildSummary()
    {
        Summary.Clear();
        var culture = Loc.Instance.Localizer.Culture;
        if (_curve is { Count: > 0 } c)
        {
            double At(long bytes) => c.MinBy(p => Math.Abs(Math.Log2(p.Bytes) - Math.Log2(Math.Max(4096, bytes)))).Nanoseconds;
            var caches = Services.CacheSizes();
            Summary.Add(new LatencySummaryRow("L1d", $"{At(caches.L1Data / 2).ToString("0.00", culture)} ns", LatencyCurveView.SizeText(caches.L1Data)));
            Summary.Add(new LatencySummaryRow("L2", $"{At(caches.L2 / 2).ToString("0.00", culture)} ns", LatencyCurveView.SizeText(caches.L2)));
            Summary.Add(new LatencySummaryRow("L3", $"{At(caches.L3 / 2).ToString("0.00", culture)} ns", $"{LatencyCurveView.SizeText(caches.L3)} × {caches.L3Instances}"));
            Summary.Add(new LatencySummaryRow(Loc.T("latency.ram"), $"{c[^1].Nanoseconds.ToString("0.0", culture)} ns", LatencyCurveView.SizeText(c[^1].Bytes)));
        }
        if (_matrix is { } m)
        {
            var values = new List<double>();
            foreach (double v in m) if (!double.IsNaN(v)) values.Add(v);
            if (values.Count > 0)
            {
                Summary.Add(new LatencySummaryRow(Loc.T("latency.c2c.min"), $"{values.Min().ToString("0", culture)} ns", Loc.T("latency.c2c.minNote")));
                Summary.Add(new LatencySummaryRow(Loc.T("latency.c2c.max"), $"{values.Max().ToString("0", culture)} ns", Loc.T("latency.c2c.maxNote")));
            }
        }
        if (_measuredUtc != default)
            Summary.Add(new LatencySummaryRow(Loc.T("latency.measured"), _measuredUtc.ToLocalTime().ToString("g", culture), ""));
    }

    private void Export()
    {
        var dialog = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "volt-latency.csv" };
        if (dialog.ShowDialog() != true) return;
        var sb = new StringBuilder();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (_curve is not null)
        {
            sb.AppendLine("block_bytes,latency_ns");
            foreach (var p in _curve) sb.AppendLine($"{p.Bytes},{p.Nanoseconds.ToString("0.###", inv)}");
            sb.AppendLine();
        }
        if (_matrix is not null)
        {
            int n = _matrix.GetLength(0);
            sb.AppendLine("core_to_core_ns," + string.Join(",", Enumerable.Range(0, n)));
            for (int i = 0; i < n; i++)
                sb.AppendLine(i + "," + string.Join(",", Enumerable.Range(0, n).Select(j => double.IsNaN(_matrix[i, j]) ? "" : _matrix[i, j].ToString("0.#", inv))));
        }
        File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(false));
        Main.ShowBanner(Loc.F("common.saved", dialog.FileName));
    }

    private static double[][] FromMatrix(double[,] m) =>
        Enumerable.Range(0, m.GetLength(0)).Select(i => Enumerable.Range(0, m.GetLength(1)).Select(j => double.IsNaN(m[i, j]) ? -1 : m[i, j]).ToArray()).ToArray();

    private static double[,] ToMatrix(double[][] rows)
    {
        var m = new double[rows.Length, rows.Length];
        for (int i = 0; i < rows.Length; i++)
            for (int j = 0; j < rows.Length; j++) m[i, j] = rows[i][j] < 0 ? double.NaN : rows[i][j];
        return m;
    }

    public void Shutdown() => _cts?.Cancel();

    public override void OnLanguageChanged()
    {
        BuildSummary();
        base.OnLanguageChanged();
    }
}
