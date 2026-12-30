using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text.RegularExpressions;
using Volt.Core.Analysis;

namespace Volt.Windows.Crashes;

/// <summary>
/// Times at which the graphics card stopped responding without a blue screen. The picture stands still or goes black, and either
/// Windows brings the card back, or people reach for the power button.
/// </summary>
public static partial class GraphicsHangs
{
    [GeneratedRegex(@"\bWATCHDOG-(\d{8}-\d{4})(?:-\d+)?\.dmp", RegexOptions.IgnoreCase)] private static partial Regex DumpName();

    /// <summary>
    /// When it really happened. The event cannot tell: Windows files old reports again and again (seen: 7029 events for 33 reports, all
    /// dated today), but the dump keeps the local time in its name.
    /// </summary>
    internal static DateTime? TimeOf(string files) => DumpName().Match(files) is { Success: true } m
        && DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd-HHmm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;

    /// <summary>One incident often leaves several reports, for one engine and then for the whole card, within a minute or two.</summary>
    internal static List<DateTime> Incidents(IEnumerable<(string Code, string Files)> reports, IEnumerable<DateTime> resets, DateTime sinceUtc)
    {
        var list = new List<DateTime>();
        DateTime last = default;
        // 117 = the driver was reset, 141 = one part of the card did not finish its work.
        foreach (var at in reports.Where(r => r.Code is "117" or "141").Select(r => TimeOf(r.Files)).OfType<DateTime>().Concat(resets).Where(t => t >= sinceUtc).Distinct().Order())
        {
            if (list.Count == 0 || at - last > TimeSpan.FromMinutes(2)) list.Add(at);
            last = at;
        }
        return list;
    }

    public static List<DateTime> Read(int days = 90)
    {
        const int most = 5000;
        var reports = new HashSet<(string, string)>();
        var resets = new List<DateTime>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName, "*[System[Provider[@Name='Windows Error Reporting'] and EventID=1001]] and *[EventData[Data='LiveKernelEvent']]") { ReverseDirection = true });
            for (int n = 0; n < most && reader.ReadEvent() is { } e; n++)
                using (e)
                    if (e.Properties.Count > 15) reports.Add((e.Properties[5].Value?.ToString() ?? "", DumpName().Match(e.Properties[15].Value?.ToString() ?? "").Value));
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { }
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, $"*[System[Provider[@Name='Display'] and EventID=4101 and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
            while (reader.ReadEvent() is { } e)
                using (e)
                    if (e.TimeCreated is { } at) resets.Add(at.ToUniversalTime());
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { }
        return Incidents(reports, resets, DateTime.UtcNow.AddDays(-days));
    }
}

/// <summary>What Windows wrote down around a sudden end, by time.</summary>
public sealed record StopSigns
{
    public IReadOnlyList<DateTime> Hangs { get; init; } = [];
    /// <summary>A watchdog reset the PC because Windows no longer responded (Kernel-Power 142).</summary>
    public IReadOnlyList<DateTime> Watchdog { get; init; } = [];
    /// <summary>Windows switched off because a sensor of the board reached its limit (Kernel-Power 86).</summary>
    public IReadOnlyList<DateTime> Heat { get; init; } = [];
    /// <summary>Hardware errors that could not be corrected.</summary>
    public IReadOnlyList<DateTime> Hardware { get; init; } = [];
    /// <summary>Changes between mains and battery (Kernel-Power 105).</summary>
    public IReadOnlyList<(DateTime Utc, bool Mains)> Power { get; init; } = [];

    private static readonly TimeSpan Near = TimeSpan.FromMinutes(10);

    /// <summary>Adds to every end what the log says about it, and the ends by heat, which are orderly and leave no other trace.</summary>
    public List<SuddenStop> Explain(IEnumerable<SuddenStop> stops)
    {
        var heat = Heat.ToList();
        var list = new List<SuddenStop>();
        foreach (var s in stops)
        {
            if (s.BootUtc is not { } boot || s.Kind == "wake") { list.Add(s); continue; }
            var alive = s.AliveUtc;
            bool After(DateTime t) => t >= boot && t <= boot + Near;
            bool Before(DateTime t) => alive is { } a && t >= a - Near && t <= a.AddMinutes(2);
            if (heat.RemoveAll(t => After(t) || Before(t)) > 0) { list.Add(s with { Kind = "heat" }); continue; }
            if (s.Kind == "transition") { list.Add(s); continue; }
            string kind = Watchdog.Any(After) ? "hung" : s.Kind;
            // The last change before the end; an old one may have been followed by others the log no longer holds.
            bool battery = kind is "power" or "restart" && alive is { } end && Power.Where(p => p.Utc <= end.AddMinutes(2) && p.Utc > end.AddDays(-2)).OrderBy(p => p.Utc).Select(p => (bool?)p.Mains).LastOrDefault() == false;
            list.Add(s with { Kind = kind, Clue = Hangs.Any(Before) ? "gpu" : Hardware.Any(After) ? "hardware" : battery ? "battery" : "" });
        }
        list.AddRange(heat.Select(t => new SuddenStop(t, "heat")));
        return [.. list.OrderByDescending(s => s.TimeUtc)];
    }

    public static StopSigns Read(int days)
    {
        List<DateTime> watchdog = [], heat = [];
        var power = new List<(DateTime, bool)>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName,
                $"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=86 or EventID=105 or EventID=142) and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
            while (reader.ReadEvent() is { } e)
                using (e)
                {
                    if (e.TimeCreated?.ToUniversalTime() is not { } at) continue;
                    if (e.Id == 142) watchdog.Add(at);
                    else if (e.Id == 86) heat.Add(at);
                    else if (e.Properties.Count > 0 && e.Properties[0].Value is bool mains) power.Add((at, mains));
                }
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { }
        return new() { Watchdog = watchdog, Heat = heat, Power = power, Hangs = GraphicsHangs.Read(days), Hardware = [.. HardwareErrors.Read(days).Where(e => e.Fatal).Select(e => e.TimeUtc)] };
    }
}

/// <summary>
/// A plan for a PC that goes off or freezes without a blue screen. Here the log mostly knows nothing, and the plan says so: its steps
/// divide the possible causes instead of naming one.
/// </summary>
public static class StopPlan
{
    public const int Days = 90;

    /// <param name="moments">Last minutes before ends without a trace, where Volt was recording.</param>
    /// <param name="cutTests">Checks of Volt during which the PC went down.</param>
    public static List<CrashSuspect> Build(IEnumerable<SuddenStop> all, IReadOnlyList<LastMoments> moments, int cutTests, DateTime nowUtc)
    {
        // What the graphics card did stands in its own card.
        var stops = all.Where(s => s.TimeUtc > nowUtc.AddDays(-Days) && s.Clue != "gpu").ToList();
        var plans = new List<CrashSuspect>();
        void Add(string id, List<SuddenStop> of, List<CrashEvidence> evidence, List<CrashStep> steps) => plans.Add(new(id, of.Count, evidence, steps) { TimesUtc = [.. of.Select(s => s.TimeUtc)] });

        var hot = stops.Where(s => s.Kind == "heat").ToList();
        if (hot.Count > 0) Add("heat", hot, [new("heat", hot.Count)], [new("heat.clean", "", true), new("heat.watch", "nav.sensors", false)]);

        var battery = stops.Where(s => s.Clue == "battery").ToList();
        if (battery.Count > 0) Add("battery", battery, [new("battery", battery.Count)], [new("battery.state", "nav.system", false), new("battery.charger", "", true)]);

        var off = stops.Where(s => s.Kind is "power" or "restart" && s.Clue != "battery").ToList();
        // Once may have been the mains or somebody at the socket.
        if (off.Count >= 2 || off.Count == 1 && cutTests > 0)
        {
            var evidence = new List<CrashEvidence> { new("offNothing", off.Count) };
            int load = moments.Count(m => m.PowerVerdict == "load"), calm = moments.Count(m => m.PowerVerdict == "calm"), heat = moments.Count(m => m.Verdict == "hot"), hardware = off.Count(s => s.Clue == "hardware");
            if (hardware > 0) evidence.Add(new("offHardware", hardware));
            if (cutTests > 0) evidence.Add(new("offTest", cutTests));
            if (heat > 0) evidence.Add(new("offHot", heat, moments.Count));
            if (load > 0) evidence.Add(new("offLoad", load, moments.Count));
            if (calm > 0) evidence.Add(new("offCalm", calm, moments.Count));
            var steps = new List<CrashStep>();
            if (moments.Count == 0) steps.Add(new("stop.record", "", false));
            if (heat > 0) steps.Add(new("heat.clean", "", true));
            steps.Add(new("stop.mains", "", true));
            steps.Add(new("stop.defaults", "", true));
            // It went down under load already; to provoke that again proves nothing new.
            if (cutTests == 0 && load == 0) steps.Add(new("stop.load", "nav.stress", false));
            else steps.Add(new("stop.limit", "nav.overclock", true));
            steps.Add(new("stop.swap", "", true));
            Add("off", off, evidence, steps);
        }

        List<SuddenStop> frozen = [.. stops.Where(s => s.Kind is "button" or "hung")];
        int hung = frozen.Count(s => s.Kind == "hung");
        if (frozen.Count >= 2 || hung > 0)
        {
            var evidence = new List<CrashEvidence>();
            if (hung > 0) evidence.Add(new("hung", hung));
            if (frozen.Count > hung) evidence.Add(new("button", frozen.Count - hung));
            Add("freeze", frozen, evidence, [new("mem.test", "nav.memory", false), new("disk.health", "nav.disks", false), new("stop.defaults", "", true), new("stop.drivers", "nav.drivers", true)]);
        }
        return plans;
    }
}
