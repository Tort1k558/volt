using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.Controls;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed class StutterRow(StutterFinding finding, SessionEvent? ev) : SpokenItem
{
    public SessionEvent? Event => ev;
    public string Time => ValueFormatter.Duration((long)finding.OffsetMs);
    public string Length => Loc.Said($"{finding.FrameMs:0} ms");
    public string Cause => Loc.T("stut.cause." + finding.Cause);
    public string Evidence => StutterPanel.EvidenceText(finding);
    public string BrushKey => StutterPanel.Brush(finding.Cause);
    public string AccessibleName => $"{Time}, {Length}, {Cause}. {Evidence}";
}

/// <summary>"Why did it stutter": the answer for a whole recording, in words.</summary>
public sealed record CaughtRow(string Count, string Text, string Kind) : SpokenRecord;

public sealed class StutterPanel(StutterReport averages, IReadOnlyList<SessionEvent> events, BottleneckResult limits, IReadOnlyList<Volt.Storage.VoltDatabase.FreezeRow> freezes, IReadOnlyList<GpuUser>? gpuUsers = null, WrongCard? wrongCard = null)
{
    private readonly StutterReport report = Refined(averages, freezes);
    private static StutterReport Refined(StutterReport r, IReadOnlyList<Volt.Storage.VoltDatabase.FreezeRow> f) => StutterAnalyzer.Refine(r, f.Select(x => (x.OffsetMs, x.Finding)).ToList());

    // ---- Stutters taken apart by the black box: the strongest evidence there is ----
    private static string Who(FreezeFinding f) => f.Blames ? f.Culprit.ToLowerInvariant() : f.Key == "disk" ? "disk" : f.Key;
    private readonly List<IGrouping<string, FreezeFinding>> _caught = freezes.Select(f => f.Finding).GroupBy(Who).OrderByDescending(g => g.Count()).ToList();
    /// <summary>One program is behind at least half of the examined stutters, and not just once.</summary>
    internal FreezeFinding? CulpritOf => Culprit;
    internal int TracedCount => _caught.Count == 0 ? 0 : _caught[0].Count();
    internal int Examined => freezes.Count;
    private FreezeFinding? Culprit => _caught.Count > 0 && _caught[0].First().Blames && _caught[0].Count() >= 2 && _caught[0].Count() * 2 >= freezes.Count ? _caught[0].First() : null;
    public bool HasCaught => freezes.Count > 0;
    /// <summary>The other program met most often: from the exact examination, otherwise from the averages when it clearly leads.</summary>
    internal string Disturber
    {
        get
        {
            var blamed = _caught.Where(g => g.First().Blames && g.First().Key != "driver").ToList(); // a program, something that can be closed
            if (blamed.Count > 0 && (blamed.Count == 1 || blamed[0].Count() > blamed[1].Count())) return blamed[0].First().Culprit;
            var seen = report.Stutters.Where(s => s.Cause == StutterCause.Background && s.Program.Length > 0).GroupBy(s => s.Program, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ToList();
            return seen.Count > 0 && seen[0].Count() * 2 > seen.Sum(g => g.Count()) ? seen[0].Key : "";
        }
    }
    /// <summary>The program that took the memory in most of the examined cases.</summary>
    internal string Hungry => freezes.Select(f => f.Finding).Where(f => f.Key == "paging" && f.Culprit.Length > 0).GroupBy(f => f.Culprit, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "";
    public string CaughtTitle => Loc.F("stut.caught", freezes.Count);
    public List<CaughtRow> Caught => _caught.Select(g => new CaughtRow($"{g.Count()} ×", FreezeReport.Verdict(g.OrderByDescending(f => f.MainMs).First()), g.First().Blames ? "warn" : "none")).ToList();

    // ---- What limited the frame rate for the rest of the time ----
    public bool HasLimits => limits.Seconds >= 20 || wrongCard is not null;
    internal bool HasMeasuredLimit => limits.Seconds >= 20;
    /// <summary>Who took the processor or the graphics card from the game, when that was the limit; "" when nobody is known.</summary>
    internal string Taker => limits.Main switch
    {
        Limiter.CpuElsewhere => limits.Program,
        Limiter.GpuElsewhere when (gpuUsers ?? []).FirstOrDefault(u => u.Matters) is { } u => u.Name.Contains('.') || u.Name is "System" or "vmmem" or "vmmemWSL" ? u.Name : u.Name + ".exe",
        _ => "",
    };
    internal string LimitKey => limits.Main switch
    {
        Limiter.Gpu => "gpu", Limiter.Cpu or Limiter.CpuThread => "cpu", Limiter.VideoMemory => "vram", Limiter.SystemMemory => "ram", Limiter.GpuElsewhere => "elsewhere", Limiter.CpuElsewhere => "cpuElsewhere", _ => "other",
    };
    public string LimitTitle => wrongCard is not null ? Loc.T("limits.card.title") : Loc.T($"oc.weak.limit.{LimitKey}.title");
    public string LimitAdvice => wrongCard is { } w ? Loc.F("limits.card.text", w.Used, w.Idle)
        : limits is { Main: Limiter.CpuElsewhere, Program: { Length: > 0 } taker } ? FreezeReport.PartOfWindows(taker) is { } part ? Loc.T("frz.advice.part." + part) : Loc.F("stut.advice.Background.named", FreezeReport.Friendly(taker))
        : Loc.T($"oc.weak.limit.{LimitKey}.detail");
    /// <summary>Other programs with a noticeable share of the graphics card or its memory.</summary>
    public string GpuUsersText { get; } = string.Join(", ", (gpuUsers ?? []).Where(u => u.Matters).Take(3).Select(u =>
        Loc.F("limits.gpuUser", FreezeReport.Friendly(u.Name.Contains('.') || u.Name is "System" or "vmmem" or "vmmemWSL" ? u.Name : u.Name + ".exe"), u.Load.ToString("0", Loc.Instance.Localizer.Culture), (u.MemoryMB / 1024).ToString("0.0", Loc.Instance.Localizer.Culture)))) is { Length: > 0 } list
        ? Loc.F("limits.gpuUsers", list) : "";
    public List<ShareSegment> LimitSegments { get; } = limits.Shares.Where(kv => kv.Value >= 0.01).OrderByDescending(kv => kv.Value)
        .Select(kv => new ShareSegment($"{Loc.T("oc.limiter." + kv.Key)} — {kv.Value * 100:0} %", kv.Value, kv.Key switch
        {
            Limiter.Gpu => "Line1Brush", Limiter.Cpu => "Line0Brush", Limiter.CpuThread => "Line3Brush", Limiter.GpuElsewhere or Limiter.CpuElsewhere => "WarningBrush",
            Limiter.VideoMemory => "WarningBrush", Limiter.SystemMemory => "CriticalBrush", _ => "MutedTextBrush",
        })).ToList();

    private static System.Globalization.CultureInfo Culture => Loc.Instance.Localizer.Culture;
    internal int Total => report.Stutters.Count;
    /// <summary>A cause leads when it explains at least 40 % of the stutters; three stutters say too little.</summary>
    private bool Leads(StutterCauseShare c) => c.Cause != StutterCause.Unknown && Total >= 4 && c.Count >= Total * 0.4;
    // A named cause comes before "the game was waiting", but one that explains a single stutter must not hide that the other seven are alike.
    internal StutterCauseShare? Main => report.Causes.FirstOrDefault(c => c.Cause != StutterCause.Wait && Leads(c)) ?? report.Causes.FirstOrDefault(Leads);
    private bool Clear => Main is not null;
    /// <summary>
    /// Measured in the long frames themselves or followed by the black box. What merely went on around them at the same time is likely, no more,
    /// and a delay inside the game can also be a driver as long as nobody has looked.
    /// </summary>
    internal bool Sure => Main is { } m && (report.Stutters.Count(s => s.Cause == m.Cause && s.Exact is not null) * 2 >= m.Count && (m.Cause != StutterCause.Game || DriversRuledOut)
        || double.IsNaN(m.NormalShare) && m.Cause != StutterCause.Game);
    internal int Unseen => report.Stutters.Count(s => s.Cause == StutterCause.Unknown);
    internal bool Old => !report.HasActivity || !report.HasCpuTimes;

    public bool HasStutters => Total > 0;
    public string Title => Culprit is { } c ? Loc.F("stut.culprit", FreezeReport.Friendly(c.Culprit), _caught[0].Count(), freezes.Count)
        : Total == 0 ? Loc.T("stut.none")
        : Clear ? Loc.F("stut.main", Loc.T("stut.cause." + Main!.Cause), Main.Count, Total)
        : Loc.F(Total < 4 ? "stut.few" : "stut.mixed", Total);
    /// <summary>Why this is more than a coincidence.</summary>
    public string Proof => Culprit is not null ? Loc.T("stut.culprit.proof") : !Clear ? "" : double.IsFinite(Main!.NormalShare) ? Loc.F("stut.proof", $"{Main.NormalShare * 100:0}") : Loc.T("stut.proofFrame");
    public string Advice => Culprit is { } c ? FreezeReport.AdviceFor(c) : Clear && Main!.Cause == StutterCause.Background && Disturber is { Length: > 0 } who
        ? FreezeReport.PartOfWindows(who) is { } part ? Loc.T("frz.advice.part." + part) : Loc.F("stut.advice.Background.named", FreezeReport.Friendly(who))
        : Clear && Main!.Cause == StutterCause.Paging && Hungry is { Length: > 0 } hungry ? FreezeReport.PagingAdvice(hungry) : Clear && Main!.Cause == StutterCause.Game && !DriversRuledOut ? Loc.T("stut.advice.Game") + " " + Loc.T("stut.advice.Game.driver")
        : Clear ? Loc.T("stut.advice." + Main!.Cause) : Total == 0 ? "" : Loc.T("stut.advice.mixed");
    /// <summary>In most of the stutters called the game's own, drivers were recorded and were not in the way. The averages cannot see them at all.</summary>
    internal bool DriversRuledOut => report.Stutters.Where(s => s.Cause == StutterCause.Game).ToList() is { Count: > 0 } own && own.Count(s => s.Exact is { Drivers: true }) * 2 >= own.Count;
    public bool HasAdvice => Advice.Length > 0;

    public string Notes => string.Join("\n", new[] { Hints, Total > 0 && Old ? Loc.T("stut.oldRecording") : "" }.Where(n => n.Length > 0));
    /// <summary>What the stutters have in common, besides the cause.</summary>
    internal string Hints
    {
        get
        {
            var notes = new List<string>();
            if (Total > 0 && double.IsFinite(report.PeriodSeconds)) notes.Add(Loc.F("stut.period", report.PeriodSeconds.ToString("0", Culture)));
            if (Total > 0 && report.VideoMemoryAlwaysFull) notes.Add(Loc.T("stut.vramAlways"));
            return string.Join("\n", notes);
        }
    }

    public List<ShareSegment> Segments { get; } = Refined(averages, freezes).Causes.Select(c => new ShareSegment($"{Loc.T("stut.cause." + c.Cause)} — {c.Count}", c.Count, Brush(c.Cause))).ToList();

    public List<StutterRow> Worst { get; } = Refined(averages, freezes).Stutters.OrderByDescending(s => s.FrameMs).Take(12)
        .Select(s => new StutterRow(s, events.LastOrDefault(e => e.RuleId == "frame-stutter" && e.StartMs <= (long)s.OffsetMs))).ToList();

    /// <summary>Short cause for the event list, or "".</summary>
    public string For(SessionEvent ev)
    {
        if (ev.RuleId != "frame-stutter") return "";
        if (freezes.FirstOrDefault(f => f.OffsetMs >= ev.StartMs - 100 && f.OffsetMs <= ev.EndMs + 100) is { } caught) return FreezeReport.Verdict(caught.Finding) + ".";
        var s = report.Stutters.FirstOrDefault(s => (long)s.OffsetMs >= ev.StartMs && (long)s.OffsetMs <= ev.EndMs);
        return s is null || s.Cause == StutterCause.Unknown ? "" : Loc.T("stut.cause." + s.Cause) + ". " + EvidenceText(s);
    }

    internal static string EvidenceText(StutterFinding f)
    {
        string Rate(double v) => ValueFormatter.Bytes((long)v, Culture);
        string N(double v) => v.ToString("0", Culture);
        return f.Cause switch
        {
            _ when f.Exact is { } exact => FreezeReport.Verdict(exact) + ".",
            StutterCause.Loading => Loc.F("stut.ev.Loading", Rate(f.Value), f.Usual < 1 ? "0" : Rate(f.Usual)),
            StutterCause.Background => Loc.F("stut.ev.Background", N(f.Value), N(f.Usual), f.Program),
            StutterCause.Paging or StutterCause.CpuClock or StutterCause.GpuClock or StutterCause.VideoMemory => Loc.F("stut.ev." + f.Cause, N(f.Value), N(f.Usual)),
            StutterCause.Unknown => Loc.T("stut.ev.Unknown"),
            _ => Loc.F("stut.ev." + f.Cause, N(f.Value), N(f.FrameMs)),
        };
    }

    internal static string Brush(StutterCause cause) => cause switch
    {
        StutterCause.Gpu or StutterCause.GpuClock => "Line1Brush",
        StutterCause.VideoMemory or StutterCause.Paging or StutterCause.Driver => "WarningBrush",
        StutterCause.Loading => "Line2Brush",
        StutterCause.Background => "Line3Brush",
        StutterCause.Game or StutterCause.CpuFull or StutterCause.CpuClock => "Line0Brush",
        _ => "MutedTextBrush",
    };
}
