using System.Text.RegularExpressions;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Crashes;

namespace Volt.Desktop.ViewModels;

/// <summary>
/// "What was it, how sure is that, what do I do next, and may I go on using the PC?" for the last thing that happened. The judges look at
/// a whole year; whoever opens the page means the crash of just now, so the suspect has to belong to that one.
/// </summary>
internal static class CrashAnswer
{
    public const int Days = 30;
    /// <summary>So fresh that a later crash of a single program does not push it aside.</summary>
    private const int FreshDays = 7;
    /// <summary>Suspects for ends without a blue screen.</summary>
    internal static readonly HashSet<string> OfStops = ["heat", "battery", "off", "freeze"];
    /// <summary>For these the log knows no culprit, and none is claimed.</summary>
    internal static bool Open(CrashSuspect s) => s.Id is "off" or "freeze" or "process";

    /// <param name="Kind">"blue", "hang" (the graphics card, without a blue screen) or the kind of a sudden stop.</param>
    internal sealed record End(DateTime Utc, string Kind, string Clue = "");

    internal static End? LastEnd(CrashCase c, IReadOnlyList<CrashSuspect> suspects)
    {
        var ends = c.Crashes.Select(x => new End(x.TimeUtc, "blue")).Concat(c.Stops.Select(s => new End(s.TimeUtc, s.Kind, s.Clue)));
        // A card that stopped once in three months is no suspect, and then it is no answer either.
        if (suspects.Any(s => s.Id == "gpu")) ends = ends.Concat(c.Facts.GraphicsHangs.Select(t => new End(t, "hang")));
        return ends.MaxBy(e => e.Utc);
    }

    /// <summary>The suspect that belongs to this end; null when there is none.</summary>
    internal static CrashSuspect? Focus(CrashCase c, End? end, IReadOnlyList<CrashSuspect> suspects) => end switch
    {
        null => null,
        { Kind: "blue" } => OfBlue(c, [.. suspects.Where(s => !OfStops.Contains(s.Id))]),
        { Kind: "hang" } or { Clue: "gpu" } => suspects.FirstOrDefault(s => s.Id == "gpu"),
        { Kind: "heat" } => suspects.FirstOrDefault(s => s.Id == "heat"),
        { Clue: "battery" } => suspects.FirstOrDefault(s => s.Id == "battery"),
        { Kind: "power" or "restart" } => suspects.FirstOrDefault(s => s.Id == "off"),
        { Kind: "button" or "hung" } => suspects.FirstOrDefault(s => s.Id == "freeze"),
        _ => null,
    };

    /// <summary>
    /// A driver that crashed today must not be explained with the graphics card of last month. Two things outweigh a single crash, because
    /// they only show in all of them together: a different driver every time, and errors that a test has found. Null when nothing that is
    /// known belongs to this crash: then older ones do not explain it either.
    /// </summary>
    private static CrashSuspect? OfBlue(CrashCase c, List<CrashSuspect> suspects)
    {
        if (suspects.Count == 0 || suspects[0].Evidence.Any(e => e.Key is "scattered" or "testErrors")) return suspects.FirstOrDefault();
        var latest = c.Crashes.MaxBy(x => x.TimeUtc)!;
        var alone = CrashInvestigator.Build([latest], c.Facts with { GraphicsHangs = [], HangStops = 0 }).Select(s => s.Id).ToHashSet();
        if (suspects.FirstOrDefault(s => alone.Contains(s.Id)) is { } own) return own;
        // Some codes speak only together with others: "a process has ended" beside a drive that did not answer.
        var before = CrashInvestigator.Build([.. c.Crashes.Where(x => x != latest)], c.Facts).ToDictionary(s => s.Id, s => s.Score);
        return suspects.FirstOrDefault(s => s.Score > before.GetValueOrDefault(s.Id));
    }

    private static string When(DateTime utc) => utc.ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture);
    private static string Day(DateTime utc) => utc.ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture);
    /// <summary>In the middle of a sentence; "USB" stays as it is.</summary>
    private static string Small(string text) => text.Length > 1 && !char.IsUpper(text[1]) ? char.ToLower(text[0], Loc.Instance.Localizer.Culture) + text[1..] : text;
    private static string FirstSentence(string text) => Regex.Split(text, @"(?<=[.!?])\s")[0];
    /// <summary>"In the tray is enough." says nothing without the sentence after it.</summary>
    private static string Beginning(string text) => Regex.Split(text, @"(?<=[.!?])\s") is [{ Length: < 40 } one, var two, ..] ? one + " " + two : FirstSentence(text);

    /// <summary>The driver by its name, if the dump of this crash has named one; that of an older crash may be another.</summary>
    private static string NameOf(CrashSuspect s, CrashInfo? latest) => s.Id == "driver" && latest?.ProbableDriver is { } driver ? Loc.F("crash.a.driver", CrashRow.Named(driver)) : Small(Loc.T("inv.suspect." + s.Id));

    /// <param name="go">Opens what a button leads to: plan, programs, stops, admin, report, apps, pagefile, or a page by its key.</param>
    /// <param name="mark">Ticks a step of the plan.</param>
    public static Answer Of(CrashCase c, bool elevated, Action<string> go, Action<CrashStep> mark)
    {
        TroubleAction Button(string target, string text, bool main) => new(Loc.T(text), new(() => go(target)), main);
        var everything = CrashesViewModel.Everything(c.Crashes, c.Facts, c.Stops, c.Moments, c.CutTests, c.Now);
        var suspects = CrashesViewModel.Ordered(c).All;
        var end = LastEnd(c, everything);
        bool recent = end is not null && end.Utc > c.Now.AddDays(-Days), fresh = end is not null && end.Utc > c.Now.AddDays(-FreshDays);
        var app = c.Apps.MaxBy(a => a.LastUtc);
        DateTime? programs = new[] { app?.LastUtc, c.Shortage?.LastUtc }.Where(t => t > c.Now.AddDays(-Days)).Max();

        if (!c.LogRead) return new(Loc.T("crash.a.unread"), Loc.T("crash.a.unread.step")) { More = [Loc.T("crash.noLog")] };
        AnswerFigure[] figures =
        [
            new(c.Crashes.Count.ToString(Loc.Instance.Localizer.Culture), Loc.T("crash.stat.year"), c.Crashes.Count > 0),
            new(c.Stops.Count(s => s.Kind != "wake").ToString(Loc.Instance.Localizer.Culture), Loc.T("stop.stat"), c.Stops.Any(s => s.Kind != "wake")),
            new(c.Apps.Sum(a => a.Count).ToString(Loc.Instance.Localizer.Culture), Loc.T("crash.stat.apps"), c.Apps.Count > 0),
        ];
        string planned = c.Planned is { } p && p.TimeUtc > c.Now.AddDays(-Days) ? Loc.F(p.Update ? "crash.planned.update" : "crash.planned", When(p.TimeUtc), FreezeReport.Friendly(p.By)) + "." : "";

        Answer a;
        if (recent && (fresh || programs is not { } t || end!.Utc >= t)) a = OfEnd(c, end!, Focus(c, end, everything), suspects, elevated, go, mark);
        else if (c.Planned is { } asked && asked.TimeUtc > c.Now.AddDays(-2) && !(programs > asked.TimeUtc))
            a = new(planned.TrimEnd('.'), Loc.T(asked.Update ? "crash.planned.update.text" : "crash.a.planned.step")) { GoOn = Loc.T("crash.go.yes"), GoOnFine = true, More = asked.Update ? [] : [Loc.T("crash.planned.text")] };
        else if (programs is not null) a = OfProgram(c, app, go);
        else
        {
            // The log may begin later than 30 days ago, and nobody can speak for the time before.
            bool whole = !(c.LogBegins > c.Now.AddDays(-Days));
            a = new(whole ? Loc.T("crash.a.none") : Loc.F("crash.a.none.since", Day(c.LogBegins!.Value)), end is null ? Loc.T("crash.a.none.step") : Loc.F("crash.a.none.older", Day(end.Utc)))
            {
                GoOn = Loc.T("crash.go.yes"), GoOnFine = true, Actions = suspects.Count > 0 ? [Button("plan", "crash.a.plan", false)] : [],
            };
        }
        bool told = planned.Length == 0 || a.Title == planned.TrimEnd('.');
        var more = a.More.Where(m => m.Length > 0).Distinct().ToList();
        if (!told) more.Add(planned);
        // Whatever has crashed: with a drive that reports errors nobody hears "go on" without a word about the files.
        if (a.GoOnFine && a.GoOn != Loc.T("crash.go.copied") && c.Facts.SystemDriveErrors is { Count: >= 2 } drive && drive.LastUtc > c.Now.AddDays(-Days))
        {
            a = a with { GoOn = Loc.T("crash.go.driveErrors"), GoOnFine = false };
            // "Nothing to do" would be wrong then.
            if (!recent && programs is null && a.Title != planned.TrimEnd('.')) a = a with { Step = Loc.T("crash.a.none.drive"), Actions = [Button("nav.disks", "nav.disks", true), .. a.Actions] };
            string line = CrashEvidenceLine.Of(new("driveErrors", drive.Model, drive.Count, drive.LastUtc), Loc.Instance.Localizer.Culture).Text;
            if (!more.Contains(line)) more.Insert(0, line);
        }
        // Whoever reads of the BIOS only here has to know of the key here.
        if (BiosNote.Text.Length > 0 && a.Caution.Length == 0 && more.Any(m => m.Contains("BIOS")) && !more.Any(m => m.Contains(BiosNote.Text.Trim()))) more.Add(BiosNote.Text.Trim());
        return a with { Figures = figures, More = more };
    }

    private static Answer OfEnd(CrashCase c, End end, CrashSuspect? focus, IReadOnlyList<CrashSuspect> suspects, bool elevated, Action<string> go, Action<CrashStep> mark)
    {
        TroubleAction Button(string target, string text, bool main) => new(Loc.T(text), new(() => go(target)), main);
        var latest = end.Kind == "blue" ? c.Crashes.MaxBy(x => x.TimeUtc) : null;
        string what = end.Kind switch { "blue" => Loc.F("crash.a.blue", When(end.Utc)), "hang" => Loc.F("crash.a.hang", When(end.Utc)), _ => Loc.T("stop." + end.Kind) + ", " + When(end.Utc) };
        string hint = latest is not null ? CrashAnalyzer.HintKey(latest) is { } key ? Loc.T(key) : "" : end.Kind == "hang" ? "" : Loc.T($"stop.{end.Kind}.advice");
        if (latest is { BugCheck: 0xE2 }) return new(Loc.F("crash.a.manual", When(end.Utc)), Loc.T("crash.a.none.step")) { GoOn = Loc.T("crash.go.yes"), GoOnFine = true, More = [hint] };

        var (good, goes) = GoOn(c, focus);
        var plan = Button("plan", "crash.a.plan", false);
        // A driver is only known by name from a dump. To read it costs nothing and may end the guessing.
        bool named = focus is { Id: "driver" } && focus.Evidence.Any(e => e.Key == "named");
        bool dump = c.NeedsAdmin && !elevated && latest is not null && (focus is null || focus.Weak || focus.Id == "process" || focus.Id == "driver" && !named);
        var admin = Button("admin", "overview.restartAdmin", true);
        if (focus is null)
        {
            string once = "crash.a.once." + end.Kind;
            // Older blue screens do not explain this one, but they are worth a look.
            string older = latest is not null && suspects.Count > 0 ? Loc.F("crash.a.others", string.Join(", ", suspects.Select(s => Small(Loc.T("inv.suspect." + s.Id))))) : "";
            return new(Loc.F("crash.a.open", what), Loc.T(dump ? "crash.a.admin" : latest is not null ? "crash.a.unknown.step" : Loc.Instance.Localizer.Has(once) ? once : $"stop.{end.Kind}.advice"))
            {
                GoOn = goes, GoOnFine = good, More = [hint, end.Clue == "hardware" ? Loc.F("inv.ev.offHardware", 1) : "", older], Actions = dump ? older.Length > 0 ? [admin, plan] : [admin] : older.Length > 0 ? [plan] : end.Kind is "button" ? [Button("nav.memory", "nav.memory", true)] : end.Kind == "wake" ? [Button("nav.optimization", "nav.optimization", true)] : [],
            };
        }

        // One crash without a name beside older ones with one: what the older ones prove does not hold for this one.
        bool borrowed = named && latest?.ProbableDriver is null && !focus.Evidence.Any(e => e.Key is "faults" or "overwritten" && e.Args is [int and >= 2, ..]);
        string title = Open(focus) ? Loc.F("crash.a.open", what) : focus.Id == "heat" ? what
            : Loc.F(focus.Weak || borrowed ? "crash.a.first" : "crash.a.main", what, NameOf(focus, latest));

        // ---- the next step: one change at a time, and then time to see what it did
        var done = focus.Steps.Where(s => c.Marks.ContainsKey(s.Id)).ToList();
        var change = done.Where(s => s.Change).MaxBy(s => c.Marks[s.Id]);
        var outcome = change is null ? null : CrashInvestigator.Judge(focus.TimesUtc ?? c.Crashes.Select(x => x.TimeUtc), c.Marks[change.Id], c.Now, c.RanSince);
        var next = focus.Steps.FirstOrDefault(s => !c.Marks.ContainsKey(s.Id));
        string Name(CrashStep s) => Loc.T("inv.step." + s.Id);
        string step, caution = "";
        var more = new List<string>();
        List<TroubleAction> actions = [plan];
        if (outcome is { Kind: "helped" or "waiting", EveryDay: true }) more.Add(Loc.T("crash.a.everyDay"));
        if (outcome is { Kind: "failed" }) more.Add(Loc.F("crash.a.failed", Name(change!), outcome.NewCrashes));
        if (outcome is { Kind: "helped" })
        {
            title = Loc.F("crash.a.helped", outcome.QuietDays, Name(change!));
            (step, goes, good) = (Loc.T("crash.a.helped.step"), Loc.T("crash.go.yes"), true);
        }
        else if (outcome is { Kind: "waiting" }) step = Loc.F("crash.a.waiting", Name(change!), outcome.QuietDays, outcome.NeededDays);
        else if (dump) (step, actions) = (Loc.T("crash.a.admin"), [admin, plan]);
        else if (next is null) (step, actions) = (Loc.T("crash.a.allDone"), [Button("report", "nav.health", true), plan]);
        else
        {
            string why = Loc.T($"inv.step.{next.Id}.why");
            step = Name(next) + ". " + Beginning(why);
            if (next.Id == "drv.update") step = named ? Loc.F(latest?.ProbableDriver is null ? "crash.a.update.older" : "crash.a.update", latest?.ProbableDriver ?? focus.Evidence.First(e => e.Key == "named").Args[0]) : Loc.T("crash.a.update.any");
            if (next.Id == "disk.copy") (good, goes) = (true, Loc.T("crash.go.copied"));
            if (BiosNote.Steps.Contains(next.Id)) caution = BiosNote.Text.Trim();
            more.Add(why);
            actions = [.. next.Page.Length > 0 ? [Button(next.Page, next.Page, true)] : Array.Empty<TroubleAction>(), new(Loc.T("crash.a.done"), new(() => mark(next)), false), plan];
        }

        var culture = Loc.Instance.Localizer.Culture;
        more.InsertRange(0, focus.Evidence.Take(3).Select(e => CrashEvidenceLine.Of(e, culture).Text));
        // The evidence for a suspect comes from all crashes; what the code of the last one means is said as well.
        if (hint.Length > 0 && !Open(focus)) more.Add(hint);
        if (c.NeedsAdmin && !elevated && latest is not null && !dump) more.Add(Loc.T("crash.needsAdmin"));
        var others = suspects.Where(s => s.Id != focus.Id).ToList();
        if (others.Count > 0) more.Add(Loc.F("crash.a.others", string.Join(", ", others.Select(s => Small(Loc.T("inv.suspect." + s.Id))))));
        if (!Open(focus)) more.Add(Loc.T("inv.note"));
        return new(title, step) { Caution = caution, GoOn = goes, GoOnFine = good, More = more, Also = others.Count, Actions = actions };
    }

    /// <summary>Whether the PC may be used in the meantime, and with what care.</summary>
    private static (bool Fine, string Text) GoOn(CrashCase c, CrashSuspect? focus)
    {
        string key = c.Series.Any(s => s.Count >= 3 && s.LastUtc > c.Now.AddDays(-2)) ? "series"
            : focus is { Id: "storage", Weak: false } || c.Facts.SystemDriveErrors is { Count: >= 2 } ? "disk"
            : focus is { Id: "memory", Weak: false } || c.Facts.TestErrors > 0 ? "memory" : focus?.Id is "heat" or "battery" ? focus.Id : "careful";
        return (key is "careful" or "battery", Loc.T("crash.go." + key));
    }

    private static Answer OfProgram(CrashCase c, AppCrashGroup? app, Action<string> go)
    {
        TroubleAction Button(string target, string text, bool main) => new(Loc.T(text), new(() => go(target)), main);
        var list = Button("programs", "crash.a.programs", false);
        if (c.Unrelated.Count > 0) return new(Loc.F("crash.a.unrelated", c.Unrelated.Count), Loc.T("crash.a.unrelated.step"))
            { GoOn = Loc.T("crash.go.memory"), More = [Loc.F("appcrash.unrelated", c.Unrelated.Count)], Actions = [Button("nav.memory", "nav.memory", true), list] };
        if (c.Shortage is { } s && (app is null || s.LastUtc > app.LastUtc.AddMinutes(3))) return new(Loc.F("crash.a.short", When(s.LastUtc)), Loc.T("crash.a.short." + s.Advice))
            { GoOn = Loc.T("crash.go.yes"), GoOnFine = true, More = [Loc.T("short.what")], Actions = s.Advice == "small" ? [Button("pagefile", "short.open", true)] : [] };
        var g = app!;
        string kind = CrashesViewModel.KindOf(g);
        object[] args = [g.By, g.Net[(g.Net.LastIndexOf('.') + 1)..], g.Needs];
        var main = kind switch
        {
            "gpu" => Button("nav.drivers", "nav.drivers", true), "read" => Button("nav.disks", "nav.disks", true),
            "short" or "net.memory" => Button("pagefile", "short.open", true), _ => Button("apps", "crash.a.apps", true),
        };
        return new(Loc.F(g.NotStarted ? "crash.a.app.start" : "crash.a.app", FreezeReport.Friendly(g.App), Loc.F("crash.app." + kind, args)), Loc.F($"crash.app.{kind}.step", args))
        {
            GoOn = Loc.T(kind == "read" ? "crash.go.disk" : "crash.go.yes"), GoOnFine = kind != "read", More = [Loc.F("crash.a.app.last", When(g.LastUtc), g.Count), Loc.T("appcrash.note")], Actions = [main, list],
        };
    }
}
