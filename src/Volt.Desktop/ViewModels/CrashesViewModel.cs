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
    internal Volt.Core.Analysis.LastMoments Moments => m;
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

public sealed record StopGroup(string Kind, int Count, string Dates) : SpokenRecord
{
    public string Title => Loc.T("stop." + Kind);
    public string Advice => Loc.T($"stop.{Kind}.advice");
    public string CountText => $"{Count} ×";
}

/// <param name="Traceless">Neither the button nor a shutdown: here the power supply is a suspect.</param>
/// <param name="Hint">What a stop code usually means; "" for a stop without one.</param>
public sealed record StopRow(string Time, string What, CrashRecording Recording, bool Traceless, DateTime TimeUtc = default, string Hint = "") : SpokenRecord
{
    /// <summary>Fresh enough to be the reason why somebody opens this page.</summary>
    public const int RecentDays = 7;
    public string Advice => Traceless ? Recording.PowerAdvice : Hint;
    /// <summary>The newest crash with a recording, if it is fresh.</summary>
    public static StopRow? Latest(IEnumerable<StopRow> all, DateTime nowUtc) => all.Where(r => r.TimeUtc > nowUtc.AddDays(-RecentDays)).MaxBy(r => r.TimeUtc);
    public string PowerAdvice => Traceless ? Recording.PowerAdvice : "";
}

public sealed class CrashRow(CrashInfo c, CrashRecording? recording = null) : SpokenItem
{
    public CrashRecording? Recording => recording;
    public bool HasRecording => recording is not null;
    public CrashInfo Info => c;
    public string Time => c.TimeUtc.ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture);
    public string Code => c.Code;
    public string Name => CrashAnalyzer.Name(c.BugCheck);
    public string Driver => c.Hardware is { Kind.Length: > 0 } h ? Loc.F("whea.by", Loc.T("whea." + h.Kind)) : c.ProbableDriver is { } driver ? Loc.T("crash.driver") + ": " + Named(driver)
        : (c.Source == "dump" ? Loc.T("crash.noDriver") : "");
    /// <summary>"rtwlane.sys (Realtek, Wi-Fi)"</summary>
    internal static string Named(string driver) => DriverDelayViewModel.Known(driver) is { Length: > 0 } about ? $"{driver} ({about})" : driver;
    public string Stack => c.StackDrivers.Count > 1 ? Loc.F("crash.stack", string.Join(", ", c.StackDrivers)) : "";
    public string Parameters => string.Join("  ", c.Parameters.Select(p => $"0x{p:X}"));
    public string Hint => CrashAnalyzer.HintKey(c) is { } key ? Loc.T(key) : "";
    public bool HasHint => Hint.Length > 0;
    public bool HasStack => Stack.Length > 0;
}

/// <summary>Who reported hardware errors, how often, and what to do.</summary>
/// <param name="again">The same advice stands above already.</param>
public sealed class HardwareRow(HardwareErrorGroup g, IReadOnlyList<string> devices, bool again = false) : SpokenItem
{
    private static System.Globalization.CultureInfo C => Loc.Instance.Localizer.Culture;
    private string Key => g.Kind.Length > 0 ? g.Kind : "unknown";
    public string Title => Loc.T("whea." + Key) + (devices.Count > 0 ? ": " + string.Join(", ", devices) : "");
    public string CountText => g.Count >= HardwareErrors.Most ? $"{HardwareErrors.Most.ToString("N0", C)}+" : $"{g.Count.ToString("N0", C)} ×";
    public string Badge => g.Fatal ? "bad" : "warn";
    /// <summary>The number of the thread helps whoever tunes single cores, but only when it is always the same one.</summary>
    public string Detail => Loc.F(g.Fatal ? "whea.fatal" : "whea.corrected", g.LastUtc.ToLocalTime().ToString("g", C)) + (g.Kind is "cache" or "core" && g.Apics.Count == 1 && g.Count > 1 ? " " + Loc.F("whea.thread", g.Apics[0]) : "");
    public string Advice => again ? "" : Loc.T("whea." + Key + ".advice");
}

public sealed class DriverCount(string driver, int count)
{
    public string About { get; } = DriverDelayViewModel.Known(driver);
    public string Driver { get; } = driver;
    public int Count { get; } = count;
}

/// <summary>Blue screens: when, which stop code, which driver is most likely involved.</summary>
public sealed partial class CrashesViewModel : PageViewModel
{
    private bool _busy, _loaded, _needsAdmin;

    public CrashesViewModel(MainViewModel main) : base(main)
    {
        RefreshCommand = new RelayCommand(() => _ = LoadAsync(), () => !Busy);
        RestartAdminCommand = new RelayCommand(() => Main.Overview.RestartElevatedCommand.Execute(null), () => !Services.Elevated);
        OpenFolderCommand = new RelayCommand(() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", CrashAnalyzer.MinidumpFolder) { UseShellExecute = true }));
    }

    private List<CrashRow> _all = [];
    private void FilterRows()
    {
        Rows.Clear();
        foreach (var row in _all) Rows.Add(row);
        foreach (string p in new[] { nameof(HasCrashes), nameof(LogSummary) }) Raise(p);
    }
    public bool HasCrashes => _all.Count > 0;
    public string LogSummary => _all.Count > 0 ? Loc.F("crash.log.summary", _all.Count, _all[0].Info.TimeUtc.ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture)) : "";
    public bool HasDumps { get; private set; }
    /// <summary>Windows overwrites the oldest entries of its log; usually it reaches back less than the year Volt asks for.</summary>
    public string SinceText { get; private set; } = "";

    public ObservableCollection<CrashRow> Rows { get; } = [];

    // ---- the PC went off without a blue screen ----
    public ObservableCollection<StopGroup> StopGroups { get; } = [];
    public ObservableCollection<StopRow> StopRows { get; } = [];
    public int StopCount { get; private set; }
    /// <summary>Shown at the top: whoever comes here after a crash is looking for this one.</summary>
    public StopRow? LastCrash { get; private set; }
    public bool HasLastCrash => LastCrash is not null;
    public bool HasStops => StopGroups.Count > 0;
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

    private PlannedRestart? _planned;

    /// <summary>Blue screens and sudden ends one soon after the other.</summary>
    public string StopSeriesText { get; private set; } = "";
    private static string Dark(SuddenStop s) => s.Kind is not ("power" or "restart") || s.Dark is not { } d ? ""
        : " (" + (d.TotalMinutes < 1 ? Loc.F("stop.dark.seconds", Math.Max(1, (int)Math.Round(d.TotalSeconds))) : d.TotalHours < 2 ? Loc.F("stop.dark.minutes", (int)Math.Round(d.TotalMinutes)) : Loc.F("stop.dark.hours", (int)Math.Round(d.TotalHours))) + ")";

    private void ShowStops(StopHistory history, List<StopRow> withRecording)
    {
        var culture = Loc.Instance.Localizer.Culture;
        StopCount = history.Stops.Count(s => s.Kind != "wake");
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
    /// <param name="once">One blue screen whose code names nobody.</param>
    public void ShowExample(bool stops = false, bool once = false)
    {
        CrashRecording Make(double temp) => new(0, new(DateTime.UtcNow.AddHours(-2), temp, 41, 68, 84, 97, 71, 78));
        if (_all.Count == 0)
        {
            // A PC without crashes, as the servers are: then the whole page is made up.
            CrashInfo C(int days, uint code, string? driver) => new() { TimeUtc = DateTime.UtcNow.AddDays(-days), BugCheck = code, Parameters = [1, 2, 3, 4], ProbableDriver = driver, StackDrivers = driver is null ? [] : [driver, "dxgkrnl.sys", "example_filter.sys"], Source = "dump" };
            _crashes = [C(1, 0xD1, "rtwlane.sys"), C(3, 0x116, "nvlddmkm.sys"), C(8, 0x19, null), C(15, 0x124, null), C(16, 0x124, null), C(40, 0x116, "nvlddmkm.sys")];
            foreach (var c in _crashes.Where(c => c.BugCheck == 0x124)) c.Hardware = new(c.TimeUtc, true, "pcie");
            _all = [.. _crashes.Select(c => new CrashRow(c))];
            var now = DateTime.UtcNow;
            ShowHardware([new(new("pcie", true, null, 2, now.AddDays(-15), []), ["Intel(R) Arc(TM) B580 Graphics"]), new(new("pcie", false, null, HardwareErrors.Most, now, []), ["Qualcomm QCA9377 802.11ac Wireless Network Adapter"], again: true), new(new("cache", false, null, 14, now, [4]), [])]);
            foreach (var g in _crashes.Where(c => c.ProbableDriver is not null).GroupBy(c => c.ProbableDriver!)) TopDrivers.Add(new DriverCount(g.Key, g.Count()));
            AppCrashRows.Clear();
            foreach (var g in new AppCrashGroup[] { new("ExampleGame-Win64-Shipping.exe", "nvwgf2umx.dll", 7, now, "gpu"), new("OtherGame.exe", "RTSSHooks64.dll", 4, now, "stranger", By: "RivaTuner Statistics Server (MSI Afterburner)"), new("ExampleTool.exe", "KERNELBASE.dll", 3, now, "net.missing", Net: "System.IO.FileNotFoundException"), new("ExampleAi.exe", "example.dll", 2, now, "instruction"), new("OldGame.exe", "", 2, now, "start.vc") { Needs = "VCRUNTIME140_1.dll" } })
                AppCrashRows.Add(new(RowOf(g, g.App), Loc.F("appcrash.last", "29.12.2026 18:04") + " · " + MeaningOf(g), g.ModuleKind == "gpu"));
            ShowUnrelated(["a", "b", "c", "d"]);
            (YearCount, AppCrashCount, AppCrashSummary) = (_all.Count, 7, Loc.F("appcrash.summary", 7, 1));
            foreach (string p in new[] { nameof(HasTopDrivers), nameof(YearCount), nameof(AppCrashCount) }) Raise(p);
            (_facts, _) = ReadFacts(new([], []));
            (_case, _made) = (new() { Crashes = _crashes, Facts = _facts, Stops = _stops, Moments = _moments, Apps = _all.Count > 1 ? [new("ExampleGame-Win64-Shipping.exe", "nvwgf2umx.dll", 7, DateTime.UtcNow.AddDays(-2), "gpu")] : [], Marks = Services.Settings.CrashSteps }, true);
            PlanOpen = true;
            BuildPlan();
        }
        if (once)
        {
            _crashes = [new() { TimeUtc = DateTime.UtcNow.AddHours(-3), BugCheck = 0xC5, Parameters = [8, 2, 0, 0xFFFFF80512345111] }];
            (_facts, _all) = (new() { Dumps = 0 }, [.. _crashes.Select(c => new CrashRow(c))]);
            TopDrivers.Clear();
            ShowHardware([]);
            (_case, _made) = (new() { Crashes = _crashes, Facts = _facts, Stops = _stops, Moments = _moments, Apps = _all.Count > 1 ? [new("ExampleGame-Win64-Shipping.exe", "nvwgf2umx.dll", 7, DateTime.UtcNow.AddDays(-2), "gpu")] : [], Marks = Services.Settings.CrashSteps }, true);
            PlanOpen = true;
            BuildPlan();
            FilterRows();
            YearCount = 1;
            foreach (string p in new[] { nameof(YearCount), nameof(HasTopDrivers) }) Raise(p);
            return;
        }
        if (stops)
        {
            // A PC that never shows a blue screen but goes off, freezes and loses its graphics card.
            var now = DateTime.UtcNow;
            _crashes = [];
            _facts = new() { GraphicsHangs = [now.AddDays(-2), now.AddDays(-9), now.AddDays(-20)], HangStops = 1 };
            _stops = [new(now.AddDays(-2), "button") { Clue = "gpu" }, new(now.AddDays(-4), "power"), new(now.AddDays(-6), "restart"), new(now.AddDays(-19), "restart"), new(now.AddDays(-25), "button"), new(now.AddDays(-30), "button")];
            _moments = [new(now.AddDays(-4), 74, 62, 71, 84, 98, 61, 58) { PowerEnd = 298, PowerPeak = 312 }];
            ShowStops(new([], _stops), []);
            (_case, _made) = (new() { Crashes = _crashes, Facts = _facts, Stops = _stops, Moments = _moments, Apps = _all.Count > 1 ? [new("ExampleGame-Win64-Shipping.exe", "nvwgf2umx.dll", 7, DateTime.UtcNow.AddDays(-2), "gpu")] : [], Marks = Services.Settings.CrashSteps }, true);
            PlanOpen = true;
            BuildPlan();
        }
        _all[0] = new CrashRow(_all[0].Info, Make(63));
        FilterRows();
        StopRows.Add(new(DateTime.Now.AddDays(-19).ToString("g", Loc.Instance.Localizer.Culture), Loc.T("stop.restart"), new(0, new(DateTime.UtcNow.AddDays(-19), 74, 62, 71, 84, 98, 61, 58) { PowerEnd = 298, PowerPeak = 312 }), Traceless: true));
    }
    public ObservableCollection<DriverCount> TopDrivers { get; } = [];

    // ---- hardware errors (WHEA) ----
    public ObservableCollection<HardwareRow> HardwareRows { get; } = [];
    public bool HasHardware => HardwareRows.Count > 0;
    public string HardwareSummary => HasHardware ? HardwareRows[0].Title + ", " + HardwareRows[0].CountText : "";
    private void ShowHardware(IEnumerable<HardwareRow> rows)
    {
        HardwareRows.Clear();
        foreach (var row in rows) HardwareRows.Add(row);
        foreach (string p in new[] { nameof(HasHardware), nameof(HardwareSummary) }) Raise(p);
    }
    private static List<HardwareRow> ReadHardware()
    {
        var told = new HashSet<string>();
        return [.. HardwareErrors.Group(HardwareErrors.Read()).Take(6).Select(g => new HardwareRow(g, g.Place is { } p ? Volt.Windows.Inventory.PciDevices.Behind(p) : [], !told.Add(g.Kind)))];
    }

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

    public sealed record AppCrashRow(string Title, string Detail, bool IsGpu) : SpokenRecord;
    /// <summary>A command the processor does not know means something else on one without AVX2.</summary>
    internal static string KindOf(AppCrashGroup g) => g.ModuleKind == "instruction" && System.Runtime.Intrinsics.X86.X86Base.IsSupported && !System.Runtime.Intrinsics.X86.Avx2.IsSupported ? "instruction.old" : g.ModuleKind;
    /// <summary>What a crash of a program means, and what to do.</summary>
    internal static string MeaningOf(AppCrashGroup g) => Loc.F("appcrash.kind." + KindOf(g), g.By, g.Net[(g.Net.LastIndexOf('.') + 1)..], g.Needs);
    /// <param name="name">With the folder on the page, without it in a report.</param>
    internal static string RowOf(AppCrashGroup g, string name) => g.NotStarted ? Loc.F("appcrash.row.start", name, g.Count) : Loc.F("appcrash.row", name, g.Module.Length > 0 && g.Module != "unknown" ? g.Module : "?", g.Count);
    /// <summary>Four or more programs that have nothing in common.</summary>
    public string UnrelatedText { get; private set; } = "";
    private void ShowUnrelated(IReadOnlyList<string> programs)
    {
        UnrelatedText = programs.Count == 0 ? "" : Loc.F("appcrash.unrelated", programs.Count);
        Raise(nameof(UnrelatedText));
    }
    private RelayCommand? _openMemory;
    public RelayCommand OpenMemoryCommand => _openMemory ??= new RelayCommand(() => Main.Navigate(Main.Memory));
    public ObservableCollection<AppCrashRow> AppCrashRows { get; } = [];
    private string _appSummary = "";
    public string AppCrashSummary { get => _appSummary; private set => Set(ref _appSummary, value); }
    private DateTime? _appsSince;
    public string AppCrashTitle => TitleOf(_appsSince);
    /// <param name="since">First day the log knows, when it does not reach back over the 30 days.</param>
    internal static string TitleOf(DateTime? since) => since is { } from ? Loc.F("appcrash.title.since", Day(from)) : Loc.T("appcrash.title");
    private static string Day(DateTime utc) => utc.ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture);
    public RelayCommand RefreshCommand { get; }
    public RelayCommand RestartAdminCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    public bool NeedsAdmin { get => _needsAdmin; private set => Set(ref _needsAdmin, value); }
    /// <summary>Windows did not hand out its log. Zero crashes would be a claim then that nobody can make.</summary>
    public bool LogUnread { get; private set; }
    public bool LogRead => !LogUnread;
    public int YearCount { get; private set; }
    public int AppCrashCount { get; private set; }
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
            (var appGroups, var unrelated, _appsSince) = await Task.Run(() =>
            {
                var all = AppCrashes.Read(30);
                return (AppCrashes.Group(all.Concat(AppCrashes.Starts(30))), AppCrashes.Unrelated(all), AppCrashes.Since(30));
            });
            foreach (string p in new[] { nameof(AppCrashTitle) }) Raise(p);
            AppCrashRows.Clear();
            var culture = Loc.Instance.Localizer.Culture;
            foreach (var g in appGroups.Take(10))
                AppCrashRows.Add(new AppCrashRow(RowOf(g, g.Shown),
                    Loc.F("appcrash.last", g.LastUtc.ToLocalTime().ToString("g", culture)) + " · " + MeaningOf(g), g.ModuleKind == "gpu"));
            ShowUnrelated(unrelated);
            ShowHardware(await Task.Run(ReadHardware));
            AppCrashSummary = appGroups.Count == 0 ? Loc.T("appcrash.none") : Loc.F("appcrash.summary", appGroups.Sum(g => g.Count), appGroups.Count);
            _shortage = await Task.Run(() => MemoryShortages.Report(MemoryShortages.Read(), DateTime.UtcNow, MemoryShortages.LimitNow()));
            foreach (string p in new[] { nameof(HasShortage), nameof(ShortageSummary), nameof(ShortagePrograms), nameof(ShortageAdvice), nameof(ShortagePageFile) }) Raise(p);
            _planned = await Task.Run(() => PlannedRestarts.Last());
            NeedsAdmin = needsAdmin;
            var (rows, history, stopRows) = await Task.Run(() =>
            {
                var h = StopHistory.Read();
                var find = Recordings(h);
                return (crashes.OrderByDescending(c => c.TimeUtc).Select(c => new CrashRow(c, find(c.TimeUtc))).ToList(), h,
                    h.Stops.Select(s => (Stop: s, Recording: find(s.TimeUtc))).Where(x => x.Recording is not null).Take(5)
                        .Select(x => new StopRow(x.Stop.TimeUtc.ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture), Loc.T("stop." + x.Stop.Kind), x.Recording!, x.Stop.Kind is "power" or "restart", x.Stop.TimeUtc)).ToList());
            });
            _all = rows;
            _stops = history.Stops;
            _moments = [.. stopRows.Where(r => r.Traceless && r.TimeUtc > DateTime.UtcNow.AddDays(-StopPlan.Days)).Select(r => r.Recording.Moments)];
            LastCrash = StopRow.Latest([.. stopRows, .. rows.Where(r => r.HasRecording).Select(r => new StopRow(r.Time, Loc.T("crash.blueScreen") + " " + r.Name, r.Recording!, false, r.Info.TimeUtc, r.Hint))], DateTime.UtcNow);
            Raise(nameof(LastCrash));
            Raise(nameof(HasLastCrash));
            if (LastCrash is { } shown) stopRows.Remove(shown); // once is enough
            ShowStops(history, stopRows);
            TopDrivers.Clear();
            // Looking for the file of a driver takes a while.
            foreach (var d in await Task.Run(() => crashes.Where(c => c.ProbableDriver is not null).GroupBy(c => c.ProbableDriver!, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => new DriverCount(g.Key, g.Count())).ToList()))
                TopDrivers.Add(d);
            Raise(nameof(HasTopDrivers));
            YearCount = crashes.Count;
            AppCrashCount = appGroups.Sum(g => g.Count);
            (var begins, HasDumps) = await Task.Run(() => (CrashAnalyzer.LogBegins(), CrashAnalyzer.HasDumps()));
            LogUnread = begins is null;
            SinceText = begins is not { } from ? "" : from > DateTime.UtcNow.AddDays(-360) ? Loc.F("crash.since", from.ToLocalTime().ToString("d", culture)) : Loc.T("crash.sinceYear");
            foreach (string p in new[] { nameof(SinceText), nameof(HasDumps), nameof(LogUnread), nameof(LogRead) }) Raise(p);
            foreach (string p in new[] { nameof(YearCount), nameof(AppCrashCount) }) Raise(p);
            _crashes = crashes;
            ((_facts, _cutTests), InnocentText) = await Task.Run(() => (ReadFacts(history), crashes.Count > 0 ? ReadInnocent() : ""));
            _made = false;
            _case = new()
            {
                RanSince = await Task.Run(RunDays.Read), LogRead = LogRead, LogBegins = begins, NeedsAdmin = needsAdmin, Crashes = crashes, Stops = history.Stops, Series = history.Series, Facts = _facts, Moments = _moments, CutTests = _cutTests,
                Apps = appGroups, Unrelated = unrelated, Shortage = _shortage, Planned = _planned,
            };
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
