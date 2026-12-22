using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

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
