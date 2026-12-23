using System.Collections.ObjectModel;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Crashes;

namespace Volt.Desktop.ViewModels;

/// <summary>The recording that broke off with a crash, and what it shows at the end.</summary>
public sealed class CrashRecording(long id, Volt.Core.Analysis.LastMoments m)
{
    private static System.Globalization.CultureInfo C => Loc.Instance.Localizer.Culture;
    private static string N(double v) => double.IsFinite(v) ? v.ToString("0", C) : "—";
    public long Id => id;
    public string Kind => m.Verdict switch { "hot" or "memory" => "bad", "calm" => "ok", _ => "none" };
    public string Badge => Loc.T("last.badge." + m.Verdict);
    public string Text => Loc.T("last." + m.Verdict);
    public string Title => Loc.F("last.title", m.EndUtc.ToLocalTime().ToString("G", C));
    public string Cpu => Loc.F("last.cpu", N(m.CpuTemp), N(m.CpuLoad));
    public string Gpu => Loc.F("last.gpu", N(m.GpuTemp), N(m.GpuHotspot), N(m.GpuLoad));
    public string Memory => Loc.F("last.ram", N(m.Memory), N(m.Commit)) + (double.IsFinite(m.PowerEnd) ? "\n" + Loc.F("last.power", N(m.PowerEnd), N(m.PowerPeak)) : "");
    /// <summary>What the power drawn at the end says about a PC that went off without a trace.</summary>
    public string PowerAdvice => m.PowerVerdict is { Length: > 0 } p ? Loc.T("last.power." + p) : "";
}

public sealed record StopGroup(string Kind, int Count, string Dates)
{
    public string Title => Loc.T("stop." + Kind);
    public string Advice => Loc.T($"stop.{Kind}.advice");
    public string CountText => $"{Count} ×";
}

/// <param name="Traceless">Neither the button nor a shutdown: here the power supply is a suspect.</param>
public sealed record StopRow(string Time, string What, CrashRecording Recording, bool Traceless)
{
    public string PowerAdvice => Traceless ? Recording.PowerAdvice : "";
}

public sealed class CrashRow(CrashInfo c, CrashRecording? recording = null)
{
    public CrashRecording? Recording => recording;
    public bool HasRecording => recording is not null;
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

    // ---- the PC went off without a blue screen ----
    public ObservableCollection<StopGroup> StopGroups { get; } = [];
    public ObservableCollection<StopRow> StopRows { get; } = [];
    public int StopCount { get; private set; }
    public bool HasStops => StopCount > 0;
    public string StopSummary => Loc.F("stop.summary", StopCount);
    private RelayCommand? _openRecording;
    public RelayCommand OpenRecordingCommand => _openRecording ??= new RelayCommand(p =>
    {
        if (p is not CrashRecording r) return;
        Main.Sessions.SelectSession(r.Id);
        Main.Navigate(Main.Sessions);
    });

    /// <summary>Finds the recordings that broke off with a crash. Only those are loaded: half an hour of data is a lot.</summary>
    private Func<DateTime, CrashRecording?> Recordings(StopHistory history)
    {
        var broken = Services.Database.ListSessions().Where(s => s.Status == Volt.Core.Model.SessionStatus.Interrupted && s.DurationMs > 0)
            .Select(s => new StopHistory.Broken(s.Id, s.StartedUtc, s.StartedUtc.AddMilliseconds(s.DurationMs))).ToList();
        var known = new Dictionary<long, CrashRecording?>();
        return noted =>
        {
            if (broken.Count == 0 || history.RecordingBefore(noted, broken, StopHistory.LastSignOfLife) is not { } r) return null;
            if (!known.TryGetValue(r.Id, out var made))
                known[r.Id] = made = Services.Database.LoadSession(r.Id) is { } data && Volt.Core.Analysis.LastMoments.Of(data) is { } m ? new(r.Id, m) : null;
            return made;
        };
    }

    /// <summary>Blue screens and sudden ends one soon after the other.</summary>
    public string StopSeriesText { get; private set; } = "";
    private static string Dark(SuddenStop s) => s.Kind is not ("power" or "restart") || s.Dark is not { } d ? ""
        : " (" + (d.TotalMinutes < 1 ? Loc.F("stop.dark.seconds", Math.Max(1, (int)Math.Round(d.TotalSeconds))) : d.TotalHours < 2 ? Loc.F("stop.dark.minutes", (int)Math.Round(d.TotalMinutes)) : Loc.F("stop.dark.hours", (int)Math.Round(d.TotalHours))) + ")";

    private void ShowStops(StopHistory history, List<StopRow> withRecording)
    {
        var culture = Loc.Instance.Localizer.Culture;
        StopCount = history.Stops.Count;
        StopGroups.Clear();
        foreach (var g in history.Stops.GroupBy(s => s.Kind).OrderByDescending(g => g.Count()))
        {
            var dates = g.Take(3).Select(s => s.TimeUtc.ToLocalTime().ToString("d", culture) + Dark(s));
            StopGroups.Add(new(g.Key, g.Count(), Loc.F("stop.last", string.Join(", ", dates))));
        }
        string One(StopSeries s) => Loc.F("stop.series.one", s.FirstUtc.ToLocalTime().ToString("g", culture), s.Count, Math.Max(1, (int)Math.Round((s.LastUtc - s.FirstUtc).TotalMinutes)));
        StopSeriesText = history.Series.Count == 0 ? "" : Loc.F("stop.series", string.Join("; ", history.Series.Take(4).Select(One)));
        Raise(nameof(StopSeriesText));
        StopRows.Clear();
        foreach (var row in withRecording) StopRows.Add(row);
        foreach (string p in new[] { nameof(StopCount), nameof(HasStops), nameof(StopSummary) }) Raise(p);
    }

    /// <summary>Made-up last moments for design checks.</summary>
    public void ShowExample()
    {
        CrashRecording Make(double temp) => new(0, new(DateTime.UtcNow.AddHours(-2), temp, 41, 68, 84, 97, 71, 78));
        if (_all.Count > 0) _all[0] = new CrashRow(_all[0].Info, Make(63));
        FilterRows();
        StopRows.Add(new(DateTime.Now.AddDays(-19).ToString("g", Loc.Instance.Localizer.Culture), Loc.T("stop.restart"), new(0, new(DateTime.UtcNow.AddDays(-19), 74, 62, 71, 84, 98, 61, 58) { PowerEnd = 298, PowerPeak = 312 }), Traceless: true));
    }
    public ObservableCollection<DriverCount> TopDrivers { get; } = [];

    // ---- not enough memory ----
    private ShortageReport? _shortage;
    public bool HasShortage => _shortage is not null;
    public string ShortageSummary => _shortage is { } s ? Loc.F("short.summary", s.Count, s.LastUtc.ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture)) : "";
    public string ShortagePrograms => _shortage is { Programs.Count: > 0 } s ? Loc.F("short.who", string.Join(", ", s.Programs.Select(p => Loc.F("short.program", FreezeReport.Friendly(p.Name), Gb(p.MostBytes), p.Times)))) : "";
    public string ShortageAdvice => _shortage is { } s ? Loc.F("short.advice." + s.Advice, Gb(s.LimitBytes), Gb(s.RamBytes), Gb(s.LimitNowBytes)) : "";
    public bool ShortagePageFile => _shortage is { Advice: "small" };
    private RelayCommand? _openPageFile;
    public RelayCommand OpenPageFileCommand => _openPageFile ??= new RelayCommand(() => Main.Navigate(Main.Optimization));
    private static string Gb(long bytes) => (bytes / (double)(1L << 30)).ToString("0", Loc.Instance.Localizer.Culture);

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
            _shortage = await Task.Run(() => MemoryShortages.Report(MemoryShortages.Read(), DateTime.UtcNow, MemoryShortages.LimitNow()));
            foreach (string p in new[] { nameof(HasShortage), nameof(ShortageSummary), nameof(ShortagePrograms), nameof(ShortageAdvice), nameof(ShortagePageFile) }) Raise(p);
            NeedsAdmin = needsAdmin;
            var (rows, history, stopRows) = await Task.Run(() =>
            {
                var h = StopHistory.Read();
                var find = Recordings(h);
                return (crashes.OrderByDescending(c => c.TimeUtc).Select(c => new CrashRow(c, find(c.TimeUtc))).ToList(), h,
                    h.Stops.Select(s => (Stop: s, Recording: find(s.TimeUtc))).Where(x => x.Recording is not null).Take(5)
                        .Select(x => new StopRow(x.Stop.TimeUtc.ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture), Loc.T("stop." + x.Stop.Kind), x.Recording!, x.Stop.Kind is "power" or "restart")).ToList());
            });
            _all = rows;
            ShowStops(history, stopRows);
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
