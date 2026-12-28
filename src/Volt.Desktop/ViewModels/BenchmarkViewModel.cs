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

public sealed class BenchRow(BenchResult r, System.Globalization.CultureInfo culture)
{
    public BenchResult Result => r;
    public string Name => Loc.Instance.Localizer.Has("bench.test." + r.Id) ? Loc.T("bench.test." + r.Id) : r.Id;
    public string Id => r.Id;
    public string Value => r.Ok ? Fmt(r.Median) : "—";
    public string Unit => r.Unit;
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

public sealed class DriveChoice(DriveInfo drive, string label)
{
    public DriveInfo Drive { get; } = drive;
    public string Label { get; } = label;
    public override string ToString() => Label;
}

public sealed class BenchmarkViewModel : PageViewModel
{
    public const string RunKind = "benchmark";
    private CancellationTokenSource? _cts;
    private bool _running;
    private string _progress = "";
    private double _progressValue;
    private BenchReport? _report;
    private VoltDatabase.TestRun? _selectedHistory;
    private bool _cpu = true, _memory = true, _cache = true, _disk, _cpuExtended = true, _gpu = true;
    private DriveChoice? _drive;
    private int _diskSizeIndex = 1;

    public BenchmarkViewModel(MainViewModel main) : base(main)
    {
        RunCommand = new RelayCommand(() => _ = RunAsync(), () => !Running && (Cpu || CpuExtended || Gpu || Memory || Cache || (Disk && Drive is not null)));
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => Running);
        ExportCommand = new RelayCommand(Export, () => _report is not null);
        DeleteHistoryCommand = new RelayCommand(DeleteHistory, () => _selectedHistory is not null && !Running);
        LoadDrives();
        LoadHistory();
    }

    private RelayCommand? _latency;
    public RelayCommand LatencyCommand => _latency ??= new RelayCommand(() => Main.Navigate(Main.Latency));
    public RelayCommand RunCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand DeleteHistoryCommand { get; }
    public ObservableCollection<BenchRow> Rows { get; } = [];
    public ObservableCollection<DriveChoice> Drives { get; } = [];
    public ObservableCollection<VoltDatabase.TestRun> History { get; } = [];

    public bool Cpu { get => _cpu; set => Set(ref _cpu, value); }
    public bool Memory { get => _memory; set => Set(ref _memory, value); }
    public bool Cache { get => _cache; set => Set(ref _cache, value); }
    public bool Disk { get => _disk; set => Set(ref _disk, value); }
    public bool CpuExtended { get => _cpuExtended; set => Set(ref _cpuExtended, value); }
    public bool Gpu { get => _gpu; set => Set(ref _gpu, value); }
    public string ScoreGpu => Score(_report?.Scores.Gpu);
    public string ScoreCpuExtended => Score(_report?.Scores.CpuExtended);
    public DriveChoice? Drive { get => _drive; set => Set(ref _drive, value); }
    public string[] DiskSizes { get; } = ["256 MB", "1 GB", "4 GB"];
    public int DiskSizeIndex { get => _diskSizeIndex; set => Set(ref _diskSizeIndex, value); }

    public bool Running
    {
        get => _running;
        private set { if (Set(ref _running, value)) { Raise(nameof(NotRunning)); Raise(nameof(CanRepeat)); } }
    }
    public bool NotRunning => !Running;
    public string Progress { get => _progress; private set => Set(ref _progress, value); }
    public double ProgressValue { get => _progressValue; private set => Set(ref _progressValue, value); }

    public bool HasReport => _report is not null;
    /// <summary>Before the first result the button stands in the middle of the page.</summary>
    public bool CanRepeat => HasReport && !Running;
    /// <summary>Made-up results for design checks.</summary>
    public void ShowExample() => Show(new BenchReport
    {
        StartedUtc = DateTime.UtcNow, DurationSeconds = 151,
        Results = BenchScore.Reference.Select((x, i) => new BenchResult { Id = x.Key, Unit = "MB/s", Median = x.Value * (0.7 + i % 7 * 0.1), Min = x.Value * 0.7, Max = x.Value * 1.3, Spread = 0.02 + i % 3 * 0.01, Samples = [1], Error = i == 3 ? "Example error" : null }).ToList(),
    });
    public BenchReport? Report => _report;
    private CommunityPanel? _community;
    public CommunityPanel Community => _community ??= new CommunityPanel(this);
    public string ScoreOverall => Score(_report?.Scores.Overall);
    public string ScoreCpu => Score(_report?.Scores.Cpu);
    public string ScoreMemory => Score(_report?.Scores.Memory);
    public string ScoreCache => Score(_report?.Scores.Cache);
    public string ScoreDisk => Score(_report?.Scores.Disk);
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

    private void LoadDrives() => _ = LoadDrivesAsync();

    private async Task LoadDrivesAsync()
    {
        var culture = Loc.Instance.Localizer.Culture;
        DriveChoice Choice(DriveInfo d) => new(d, $"{d.Name.TrimEnd('\\')} {(string.IsNullOrEmpty(d.VolumeLabel) ? "" : d.VolumeLabel + " ")}— {ValueFormatter.Bytes(d.AvailableFreeSpace, culture)} {Loc.T("system.free")}");
        string system = Volt.Desktop.Services.LocalDrives.System;
        if (Drives.Count == 0) { Drives.Add(Choice(new DriveInfo(system))); Drive = Drives[0]; }
        var all = await Volt.Desktop.Services.LocalDrives.ReadAsync(removable: false, Choice);
        if (Running || all.Count == 0) return;
        string keep = Drive?.Drive.Name ?? system;
        Drives.Clear();
        foreach (var d in all) Drives.Add(d);
        Drive = Drives.FirstOrDefault(d => d.Drive.Name.Equals(keep, StringComparison.OrdinalIgnoreCase)) ?? Drives.FirstOrDefault(d => d.Drive.Name.Equals(system, StringComparison.OrdinalIgnoreCase)) ?? Drives[0];
    }

    private double[]? _trendOverall, _trendCpu;
    private string _trendText = "";
    public double[]? TrendOverall { get => _trendOverall; private set => Set(ref _trendOverall, value); }
    public double[]? TrendCpu { get => _trendCpu; private set => Set(ref _trendCpu, value); }
    public string TrendText { get => _trendText; private set => Set(ref _trendText, value); }
    public bool HasTrend => (TrendOverall?.Length ?? 0) >= 2;

    /// <summary>Overall and CPU scores of the saved runs with the current score formula, oldest first.</summary>
    private void BuildTrend()
    {
        var points = History.Reverse()
            .Select(r => { try { return JsonSerializer.Deserialize<BenchReport>(r.Json); } catch (Exception) { return null; } })
            .Where(r => r?.Scores is { Overall: not null } s && s.FormulaVersion == BenchScore.FormulaVersion)
            .Select(r => (Overall: r!.Scores.Overall!.Value, Cpu: r.Scores.Cpu ?? double.NaN))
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
        catch (Exception) { /* history is optional */ }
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
        if (Disk && Drive is not null) categories.Add(BenchCategory.Disk);

        _cts = new CancellationTokenSource();
        Running = true;
        Rows.Clear();
        _report = null;
        RaiseReport();
        string dir = Path.Combine(Drive?.Drive.RootDirectory.FullName ?? Path.GetTempPath(), "VoltBench");
        if (Drive is not null && Drive.Drive.RootDirectory.FullName.Equals(Path.GetPathRoot(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
            dir = Path.Combine(Path.GetTempPath(), "VoltBench");
        long diskBytes = DiskSizeIndex switch { 0 => 256L << 20, 2 => 4L << 30, _ => 1L << 30 };

        try
        {
            var caches = await Task.Run(() => Services.CacheSizes());
            var context = new BenchContext { Caches = caches, DiskDirectory = dir, DiskFileBytes = diskBytes, Cancellation = _cts.Token };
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
            var report = await Task.Run(() => BenchRunner.Run(tests, context, progress));
            report.AppVersion = AppServices.AppVersion;
            report.Snapshot = await Task.Run(Services.SnapshotNow);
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
            try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch (IOException) { }
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    private void Show(BenchReport? report)
    {
        _report = report;
        Rows.Clear();
        if (report is not null)
            foreach (var r in report.Results) Rows.Add(new BenchRow(r, Loc.Instance.Localizer.Culture));
        RaiseReport();
    }

    private void RaiseReport()
    {
        foreach (string p in new[] { nameof(HasReport), nameof(CanRepeat), nameof(ScoreOverall), nameof(ScoreCpu), nameof(ScoreMemory), nameof(ScoreCache), nameof(ScoreDisk), nameof(ScoreGpu), nameof(ScoreCpuExtended), nameof(ReportInfo) })
            Raise(p);
    }

    private void Export()
    {
        if (_report is null) return;
        var dialog = new SaveFileDialog { Filter = "JSON|*.json", FileName = $"volt-benchmark-{_report.StartedUtc.ToLocalTime():yyyyMMdd-HHmm}.json" };
        if (dialog.ShowDialog() != true) return;
        File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(_report, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        Main.ShowBanner(Loc.F("common.saved", dialog.FileName));
    }

    private void DeleteHistory()
    {
        if (_selectedHistory is null) return;
        if (MessageBox.Show(Loc.T("bench.deleteConfirm"), "Volt", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Services.Database.DeleteRun(_selectedHistory.Id);
        LoadHistory();
        Show(null);
    }

    public override void OnShown()
    {
        if (!Running) LoadDrives();
    }

    public override void OnLanguageChanged()
    {
        Show(_report);
        if (!Running) LoadDrives();
        base.OnLanguageChanged();
    }

    public void Shutdown() => _cts?.Cancel();
}
