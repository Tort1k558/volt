using System.Collections.ObjectModel;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Crashes;

namespace Volt.Desktop.ViewModels;

public sealed class CrashRow(CrashInfo c)
{
    public CrashInfo Info => c;
    public string Time => c.TimeUtc.ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture);
    public string Code => c.Code;
    public string Name => CrashAnalyzer.Name(c.BugCheck);
    public string Driver => c.ProbableDriver is { } driver ? Loc.T("crash.driver") + ": " + driver
        : Loc.T(c.Source == "dump" ? "crash.noDriver" : "crash.eventsOnly");
    public string Stack => c.StackDrivers.Count > 1 ? Loc.F("crash.stack", string.Join(", ", c.StackDrivers)) : "";
    public string Parameters => string.Join("  ", c.Parameters.Select(p => $"0x{p:X}"));
    public string Hint => CrashAnalyzer.HintKey(c.BugCheck) is { } key ? Loc.T(key) : "";
    public bool HasHint => Hint.Length > 0;
    public bool HasStack => Stack.Length > 0;
}

public sealed class DriverCount(string driver, int count)
{
    public string Driver { get; } = driver;
    public int Count { get; } = count;
}

/// <summary>Blue screens: when, which stop code, which driver is most likely involved.</summary>
public sealed partial class CrashesViewModel : PageViewModel
{
    private bool _busy, _loaded, _needsAdmin;
    private string _summary = "";

    public CrashesViewModel(MainViewModel main) : base(main)
    {
        RefreshCommand = new RelayCommand(() => _ = LoadAsync(), () => !Busy);
        RestartAdminCommand = new RelayCommand(() => Main.Overview.RestartElevatedCommand.Execute(null), () => !Services.Elevated);
        OpenFolderCommand = new RelayCommand(() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", CrashAnalyzer.MinidumpFolder) { UseShellExecute = true }));
    }

    private List<CrashRow> _all = [];
    private int _period = 1;
    private DateTime _cutoff;
    public int Period
    {
        get => _period;
        set { if (value is 0 or 1 && Set(ref _period, value)) FilterRows(); }
    }
    public string EmptyText => _loaded && Rows.Count == 0 ? Loc.T(Period == 0 ? "crash.recentEmpty" : "crash.none") : "";
    private void FilterRows()
    {
        Rows.Clear();
        foreach (var row in _all.Where(r => Period == 1 || r.Info.TimeUtc > _cutoff)) Rows.Add(row);
        Raise(nameof(EmptyText));
    }

    public ObservableCollection<CrashRow> Rows { get; } = [];
    public ObservableCollection<DriverCount> TopDrivers { get; } = [];

    public sealed record AppCrashRow(string Title, string Detail, bool IsGpu);
    public ObservableCollection<AppCrashRow> AppCrashRows { get; } = [];
    private string _appSummary = "";
    public string AppCrashSummary { get => _appSummary; private set => Set(ref _appSummary, value); }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand RestartAdminCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    public bool NeedsAdmin { get => _needsAdmin; private set => Set(ref _needsAdmin, value); }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    private string _codes = "";
    public string CodesSummary { get => _codes; private set => Set(ref _codes, value); }
    public int YearCount { get; private set; }
    public int RecentCount { get; private set; }
    public int AppCrashCount { get; private set; }
    public ObservableCollection<string> TopCodes { get; } = [];
    public bool HasTopDrivers => TopDrivers.Count > 0;

    public override void OnShown()
    {
        Main.Freeze.OnShown();
        // Again on every visit: a finished memory test or a fixed driver changes the plan.
        if (!Busy) _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        Busy = true;
        try
        {
            var (crashes, needsAdmin) = await Task.Run(() => (CrashAnalyzer.Read(), CrashAnalyzer.DumpsNeedAdmin()));
            var appGroups = await Task.Run(() => AppCrashes.Group(AppCrashes.Read(30)));
            AppCrashRows.Clear();
            var culture = Loc.Instance.Localizer.Culture;
            foreach (var g in appGroups.Take(10))
                AppCrashRows.Add(new AppCrashRow(Loc.F("appcrash.row", g.App, g.Module.Length > 0 ? g.Module : "?", g.Count),
                    Loc.F("appcrash.last", g.LastUtc.ToLocalTime().ToString("g", culture)) + " · " + Loc.T("appcrash.kind." + g.ModuleKind), g.ModuleKind == "gpu"));
            AppCrashSummary = appGroups.Count == 0 ? Loc.T("appcrash.none") : Loc.F("appcrash.summary", appGroups.Sum(g => g.Count), appGroups.Count);
            NeedsAdmin = needsAdmin;
            _all = crashes.OrderByDescending(c => c.TimeUtc).Select(c => new CrashRow(c)).ToList();
            _cutoff = DateTime.UtcNow.AddDays(-30);
            TopDrivers.Clear();
            foreach (var g in crashes.Where(c => c.ProbableDriver is not null).GroupBy(c => c.ProbableDriver!, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()))
                TopDrivers.Add(new DriverCount(g.Key, g.Count()));
            Raise(nameof(HasTopDrivers));
            var recent = crashes.Count(c => c.TimeUtc > _cutoff);
            Summary = crashes.Count == 0 ? Loc.T("crash.none") : Loc.F("crash.summary", crashes.Count, recent);
            // The most frequent stop codes: repeated codes point to one cause more than single ones.
            var top = crashes.GroupBy(c => c.BugCheck).OrderByDescending(g => g.Count()).Take(3)
                .Select(g => $"{g.First().Code} {CrashAnalyzer.Name(g.Key)} × {g.Count()}");
            CodesSummary = crashes.Count > 1 ? Loc.F("crash.topCodes", string.Join(" · ", top)) : "";
            YearCount = crashes.Count;
            RecentCount = recent;
            AppCrashCount = appGroups.Sum(g => g.Count);
            TopCodes.Clear();
            foreach (var g in crashes.GroupBy(c => c.BugCheck).OrderByDescending(g => g.Count()).Take(4))
                TopCodes.Add($"{CrashAnalyzer.Name(g.Key)} × {g.Count()}");
            foreach (string p in new[] { nameof(YearCount), nameof(RecentCount), nameof(AppCrashCount) }) Raise(p);
            _crashes = crashes;
            (_facts, InnocentText) = await Task.Run(() => (ReadFacts(), crashes.Count > 0 ? ReadInnocent() : ""));
            BuildPlan();
            _loaded = true;
            FilterRows();
        }
        finally
        {
            Busy = false;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    public override void OnLanguageChanged()
    {
        if (_loaded) _ = LoadAsync();
        base.OnLanguageChanged();
    }
}
