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

public sealed class LatencySummaryRow(string name, string value, string note) : SpokenItem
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

    public LatencyViewModel(MainViewModel main) : base(main)
    {
        RunAllCommand = new RelayCommand(() => _ = RunAsync(), () => !Running);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => Running);
        ExportCommand = new RelayCommand(Export, () => _curve is not null || _matrix is not null);
        LoadLast();
    }

    public RelayCommand RunAllCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ExportCommand { get; }
    public ObservableCollection<LatencySummaryRow> Summary { get; } = [];

    public bool Running { get => _running; private set { if (Set(ref _running, value)) { Raise(nameof(NotRunning)); Raise(nameof(CanRepeat)); } } }
    public bool NotRunning => !Running;
    public string Progress { get => _progress; private set => Set(ref _progress, value); }
    public IReadOnlyList<LatencyPoint>? Curve { get => _curve; private set { Set(ref _curve, value); Raise(nameof(HasCurve)); Raise(nameof(HasData)); Raise(nameof(CanRepeat)); } }
    public double[,]? Matrix { get => _matrix; private set { Set(ref _matrix, value); Raise(nameof(HasMatrix)); Raise(nameof(HasData)); Raise(nameof(CanRepeat)); } }
    public IReadOnlyList<(long Bytes, string Label)>? Markers { get => _markers; private set => Set(ref _markers, value); }
    public bool HasCurve => _curve is not null;
    public bool HasMatrix => _matrix is not null;
    public bool HasData => HasCurve || HasMatrix;
    /// <summary>Before the first measurement the button stands in the middle of the page.</summary>
    public bool CanRepeat => HasCurve && !Running;

    /// <summary>Made-up results for design checks.</summary>
    public void ShowExample()
    {
        Curve = LatencyProbe.CurveSizes().Select(s => new LatencyPoint(s, s < 32 << 10 ? 1 : s < 512 << 10 ? 3 : s < 16 << 20 ? 11 : 85)).ToList();
        var m = new double[12, 12];
        for (int i = 0; i < 12; i++) for (int j = 0; j < 12; j++) m[i, j] = i == j ? double.NaN : i / 2 == j / 2 ? 9 : i / 6 == j / 6 ? 28 : 74;
        Matrix = m;
        _measuredUtc = DateTime.UtcNow;
        BuildSummary();
    }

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

    private async Task RunAsync()
    {
        if (Main.IsRecording) Main.ShowBanner(Loc.T("latency.recordingNote"));
        Running = true;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        try
        {
            var sizes = LatencyProbe.CurveSizes();
            var curve = new Progress<(int Index, int Count)>(p => Progress = Loc.F("latency.progress.curve", p.Index, p.Count));
            Curve = await Task.Run(() => LatencyProbe.MeasureCurve(sizes, 0.15, curve, token), token);
            var matrix = new Progress<(int Done, int Total)>(p => Progress = Loc.F("latency.progress.matrix", p.Done, p.Total));
            Matrix = await Task.Run(() => LatencyProbe.MeasureCoreToCore(Environment.ProcessorCount, 4000, matrix, token), token);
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
            Summary.Add(new LatencySummaryRow("L1d", Loc.Said($"{At(caches.L1Data / 2).ToString("0.00", culture)} ns"), LatencyCurveView.SizeText(caches.L1Data)));
            Summary.Add(new LatencySummaryRow("L2", Loc.Said($"{At(caches.L2 / 2).ToString("0.00", culture)} ns"), LatencyCurveView.SizeText(caches.L2)));
            Summary.Add(new LatencySummaryRow("L3", Loc.Said($"{At(caches.L3 / 2).ToString("0.00", culture)} ns"), $"{LatencyCurveView.SizeText(caches.L3)} × {caches.L3Instances}"));
            Summary.Add(new LatencySummaryRow(Loc.T("latency.ram"), Loc.Said($"{c[^1].Nanoseconds.ToString("0.0", culture)} ns"), LatencyCurveView.SizeText(c[^1].Bytes)));
        }
        if (_matrix is { } m)
        {
            var values = new List<double>();
            foreach (double v in m) if (!double.IsNaN(v)) values.Add(v);
            if (values.Count > 0)
            {
                Summary.Add(new LatencySummaryRow(Loc.T("latency.c2c.min"), Loc.Said($"{values.Min().ToString("0", culture)} ns"), Loc.T("latency.c2c.minNote")));
                Summary.Add(new LatencySummaryRow(Loc.T("latency.c2c.max"), Loc.Said($"{values.Max().ToString("0", culture)} ns"), Loc.T("latency.c2c.maxNote")));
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
        try
        {
            Volt.Core.Files.WholeFile.Text(dialog.FileName, sb.ToString());
            Main.ShowBanner(Loc.F("common.saved", dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Main.ShowBanner(Loc.F("common.saveFailed", ex.Message), error: true); }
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
