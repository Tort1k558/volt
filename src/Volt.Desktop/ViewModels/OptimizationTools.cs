using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed class SpaceRow(SpaceEntry entry, long max)
{
    public string Name => Path.GetFileName(FullPath);
    public string FullPath => entry.Path;
    public long Bytes => entry.Bytes;
    public string Size => ValueFormatter.Bytes(Bytes, Loc.Instance.Localizer.Culture);
    public double Relative => 100d * Bytes / max;
    public DateTime? Activity => entry.ActivityUtc?.ToLocalTime();
    public string Date => Activity?.ToString("d", Loc.Instance.Localizer.Culture) ?? "—";
}

public sealed class DiskAnalysisPanel : ObservableObject
{
    private static readonly int[] Sizes = [1, 100, 500, 1024, 5120];
    private CancellationTokenSource? _scan;
    private SpaceReport? _report;
    private SpaceProgress? _progress;
    private int _size = 1, _age, _kind;
    private string _message = "";
    private string _root = Path.GetPathRoot(Environment.SystemDirectory)!;
    private SpaceRow? _selected;

    public DiskAnalysisPanel()
    {
        PickCommand = new RelayCommand(Pick, () => !Busy);
        ScanCommand = new RelayCommand(() => _ = ScanAsync(), () => !Busy);
        CancelCommand = new RelayCommand(() => _scan?.Cancel(), () => Busy);
        RevealCommand = new RelayCommand(Reveal, () => Selected != null && !Busy);
        DrillCommand = new RelayCommand(() =>
        {
            if (Selected == null) return;
            Root = Selected.FullPath;
            _ = ScanAsync();
        }, () => Selected != null && Kind == 1 && !Busy);
    }

    public RelayCommand PickCommand { get; }
    public RelayCommand ScanCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand RevealCommand { get; }
    public RelayCommand DrillCommand { get; }
    public IReadOnlyList<string> Drives { get; } = DriveInfo.GetDrives()
        .Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady).Select(d => d.Name).ToList();
    public string? SelectedDrive
    {
        get => Drives.FirstOrDefault(d => d.Equals(Root, StringComparison.OrdinalIgnoreCase));
        set { if (value != null) Root = value; }
    }

    public string Root
    {
        get => _root;
        set
        {
            if (Busy || !Set(ref _root, value)) return;
            Raise(nameof(SelectedDrive));
            _progress = null;
            _report = null;
            _message = "";
            Filter();
        }
    }
    public bool Busy => _scan != null;
    public bool Idle => !Busy;
    public int Kind { get => _kind; set { if (value is 0 or 1 && Set(ref _kind, value)) Filter(); } }
    public int SizeIndex { get => _size; set { if (value >= 0 && value < Sizes.Length && Set(ref _size, value)) Filter(); } }
    public int AgeIndex { get => _age; set { if (value >= 0 && value < DiskUsage.Ages.Count && Set(ref _age, value)) Filter(); } }
    public string[] SizeChoices => Sizes.Select(x => Loc.F("space.from", ValueFormatter.Bytes(x * DiskUsage.MiB, Loc.Instance.Localizer.Culture))).ToArray();
    public string[] AgeChoices => DiskUsage.Ages.Select(d => d == 0 ? Loc.T("space.any") : Loc.F("space.older", d)).ToArray();
    public IReadOnlyList<SpaceRow> Rows { get; private set; } = [];
    public SpaceRow? Selected { get => _selected; set { if (Set(ref _selected, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string Summary => _message.Length > 0 ? _message : _progress == null ? Loc.T("space.startHint") :
        Loc.F("space.progress", _progress.Files, _progress.Bytes == 0 ? "0 MB" : ValueFormatter.Bytes(_progress.Bytes, Loc.Instance.Localizer.Culture), _progress.Skipped);
    public string Results => _report == null ? "" : Rows.Count == 0 ? Loc.T("space.empty") : Loc.F("space.results", Rows.Count, DiskUsage.Limit);

    private void Pick()
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("space.pick") };
        if (dialog.ShowDialog() == true) Root = dialog.FolderName;
    }

    private void Reveal()
    {
        if (Selected is not { } row) return;
        try
        {
            if (!File.Exists(row.FullPath) && !Directory.Exists(row.FullPath)) throw new FileNotFoundException();
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                $"/select,\"{row.FullPath}\"") { UseShellExecute = false });
        }
        catch (Exception ex) { _message = Loc.F("opt.failed", ex.Message); Raise(nameof(Summary)); }
    }

    private async Task ScanAsync()
    {
        if (Busy) return;
        if (!Path.IsPathFullyQualified(Root) || Root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            _message = Loc.T("space.invalid");
            Raise(nameof(Summary));
            return;
        }
        using var source = new CancellationTokenSource();
        _scan = source;
        string path = Root;
        _message = "";
        _report = null;
        _progress = new(0, 0, 0);
        Filter();
        UpdateBusy();
        var progress = new Progress<SpaceProgress>(p =>
        {
            if (_scan != source) return;
            _progress = p;
            Raise(nameof(Summary));
        });
        try
        {
            _report = await Task.Run(() => DiskUsage.Scan(path, source.Token, progress));
            _progress = _report.Totals;
        }
        catch (OperationCanceledException) { _message = Loc.T("space.cancelled"); }
        catch (Exception ex) { _message = Loc.F("opt.failed", ex.Message); }
        finally
        {
            _scan = null;
            Filter();
            UpdateBusy();
        }
    }

    private void UpdateBusy()
    {
        Raise(nameof(Busy));
        Raise(nameof(Idle));
        CommandManager.InvalidateRequerySuggested();
    }

    private void Filter()
    {
        Selected = null;
        var entries = _report?.Largest(Kind == 1, Sizes[SizeIndex] * DiskUsage.MiB, DiskUsage.Ages[AgeIndex]).ToList();
        Rows = entries?.Select(e => new SpaceRow(e, entries[0].Bytes)).ToList() ?? [];
        Raise(nameof(Rows));
        Raise(nameof(Results));
        Raise(nameof(Summary));
    }

    public void RefreshTexts() { Filter(); RaiseAll(); }
}

public sealed class TaskRow(ScheduledJob job)
{
    public string Name => job.Name;
    public string Path => job.Path;
    public int State => job.State;
    public string Status => Loc.T("jobs." + (State is >= 1 and <= 4 ? State : 0));
    public string Kind => State switch { 4 => "ok", 2 or 3 => "info", _ => "none" };
    public DateTime? Last => job.LastRun;
    public DateTime? Next => job.NextRun;
    public string LastText => Last?.ToString("g", Loc.Instance.Localizer.Culture) ?? "—";
    public string NextText => Next?.ToString("g", Loc.Instance.Localizer.Culture) ?? "—";
    public string Result => job.Result switch { null => "—", 0 => "0", int code => $"0x{code:X8}" };
}

public sealed class SchedulerPanel : ObservableObject
{
    private JobReport? _report;
    private int _filter;
    private string _search = "", _error = "";
    private bool _busy;
    public SchedulerPanel()
    {
        RefreshCommand = new RelayCommand(() => _ = ReadAsync(), () => !Busy);
        OpenCommand = new RelayCommand(() =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "mmc.exe"))
                {
                    ArgumentList = { Path.Combine(Environment.SystemDirectory, "taskschd.msc") }
                });
            }
            catch (Exception ex) { _error = Loc.F("opt.failed", ex.Message); Raise(nameof(Summary)); }
        });
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand OpenCommand { get; }
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    public int Filter { get => _filter; set { if (value >= 0 && Set(ref _filter, value)) Apply(); } }
    public string Search { get => _search; set { if (Set(ref _search, value)) Apply(); } }
    public IReadOnlyList<TaskRow> Rows { get; private set; } = [];
    public string Summary => _error.Length > 0 ? _error : Busy ? Loc.T("opt.reading") : _report == null ? "" :
        Loc.F("jobs.summary", Rows.Count, _report.Jobs.Count, _report.Skipped);
    public void OnShown() { if (_report == null && !Busy) _ = ReadAsync(); }

    private async Task ReadAsync()
    {
        if (Busy) return;
        _error = "";
        Busy = true;
        Raise(nameof(Summary));
        try { _report = await Task.Run(ScheduledJobs.Read); }
        catch (Exception ex) { _report = null; _error = Loc.F("opt.failed", ex.Message); }
        finally { Busy = false; Apply(); CommandManager.InvalidateRequerySuggested(); }
    }

    private void Apply()
    {
        string query = Search.Trim();
        Rows = _report?.Jobs.Where(j => j.Path.Contains(query, StringComparison.OrdinalIgnoreCase) && Filter switch
        {
            1 => j.State == 4,
            2 => j.State == 1,
            3 => j.NextRun.HasValue,
            4 => j.Result is not null and not 0,
            _ => true,
        }).Select(j => new TaskRow(j)).ToList() ?? [];
        Raise(nameof(Rows));
        Raise(nameof(Summary));
    }
    public void RefreshTexts() { Apply(); RaiseAll(); }
}
