using Volt.Desktop.Infrastructure;
using Volt.Windows.Crashes;

namespace Volt.Desktop.ViewModels;

/// <summary>Everything that is known about the crashes of a PC: read from Windows, or made up for tests and pictures.</summary>
public sealed record CrashCase
{
    public DateTime Now { get; init; } = DateTime.UtcNow;
    /// <summary>False when Windows did not hand out its log.</summary>
    public bool LogRead { get; init; } = true;
    /// <summary>Oldest entry of the log; null when it is not known.</summary>
    public DateTime? LogBegins { get; init; }
    /// <summary>There are dumps, and only administrators may read them.</summary>
    public bool NeedsAdmin { get; init; }
    public IReadOnlyList<CrashInfo> Crashes { get; init; } = [];
    public IReadOnlyList<SuddenStop> Stops { get; init; } = [];
    public IReadOnlyList<StopSeries> Series { get; init; } = [];
    public CrashFacts Facts { get; init; } = new();
    public IReadOnlyList<Volt.Core.Analysis.LastMoments> Moments { get; init; } = [];
    public int CutTests { get; init; }
    public IReadOnlyList<AppCrashGroup> Apps { get; init; } = [];
    /// <summary>Programs that crashed each in a place of its own.</summary>
    public IReadOnlyList<string> Unrelated { get; init; } = [];
    public ShortageReport? Shortage { get; init; }
    public PlannedRestart? Planned { get; init; }
    /// <summary>Days since a moment on which the PC ran (see <see cref="RunDays"/>).</summary>
    public Func<DateTime, int?>? RanSince { get; init; }
    /// <summary>Steps of the plan that were done, by their id.</summary>
    public IReadOnlyDictionary<string, DateTime> Marks { get; init; } = new Dictionary<string, DateTime>();
}

public sealed partial class CrashesViewModel
{
    /// <summary>Shows a made-up PC, without a look at this one.</summary>
    internal void Put(CrashCase c)
    {
        var culture = Loc.Instance.Localizer.Culture;
        (_crashes, _facts, _stops, _moments, _cutTests) = ([.. c.Crashes], c.Facts, c.Stops, [.. c.Moments], c.CutTests);
        _all = [.. c.Crashes.OrderByDescending(x => x.TimeUtc).Select(x => new CrashRow(x))];
        (_planned, _shortage, LastCrash, LogUnread, NeedsAdmin) = (c.Planned, c.Shortage, null, !c.LogRead, c.NeedsAdmin);
        (YearCount, AppCrashCount, InnocentText, SinceText) = (c.Crashes.Count, c.Apps.Sum(g => g.Count), "", Loc.T("crash.sinceYear"));
        TopDrivers.Clear();
        foreach (var g in c.Crashes.Where(x => x.ProbableDriver is not null).GroupBy(x => x.ProbableDriver!)) TopDrivers.Add(new DriverCount(g.Key, g.Count()));
        AppCrashRows.Clear();
        foreach (var g in c.Apps) AppCrashRows.Add(new(RowOf(g, g.Shown), Loc.F("appcrash.last", g.LastUtc.ToLocalTime().ToString("g", culture)) + " · " + MeaningOf(g), g.ModuleKind == "gpu"));
        AppCrashSummary = c.Apps.Count == 0 ? Loc.T("appcrash.none") : Loc.F("appcrash.summary", AppCrashCount, c.Apps.Count);
        ShowUnrelated(c.Unrelated);
        ShowHardware([]);
        ShowStops(new([], c.Stops) { Series = c.Series }, []);
        (_case, _made) = (c, true);
        BuildPlan();
        FilterRows();
        RaiseAll();
    }
}
