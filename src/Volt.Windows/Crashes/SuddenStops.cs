using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Xml.Linq;

namespace Volt.Windows.Crashes;

/// <summary>
/// The PC went off or restarted without shutting down and without a blue screen.
/// </summary>
/// <param name="TimeUtc">When Windows noticed it, a few seconds after the next start.</param>
/// <param name="Kind">
/// "button": switched off with the power button, as people do when nothing responds any more; "transition": it ended while
/// shutting down or going to sleep; "wake": it had gone into hibernation, but Windows could not go on from there and started
/// anew; "restart": no trace, but it was starting again within a minute, which a power failure
/// seldom looks like; "power": no trace at all and dark for longer; "hung": a watchdog reset it because Windows no longer responded;
/// "heat": Windows switched off because it became too hot.
/// </param>
/// <param name="Dark">Time from the last sign of life to the next start, at most; null when unknown.</param>
public sealed record SuddenStop(DateTime TimeUtc, string Kind, TimeSpan? Dark = null)
{
    /// <summary>What Windows wrote down just before or after: "gpu", "hardware", "battery" or "".</summary>
    public string Clue { get; init; } = "";
    /// <summary>The start after it, and the last sign of life before it.</summary>
    public DateTime? BootUtc { get; init; }
    public DateTime? AliveUtc { get; init; }
    /// <summary>It was asleep, or on the way there or back. A shutdown with Fast Startup leaves nearly the same note and is not meant.</summary>
    public bool Asleep { get; init; }
}

/// <summary>Several unexpected ends, blue screens included, each soon after the start before.</summary>
public sealed record StopSeries(DateTime FirstUtc, DateTime LastUtc, int Count);

/// <summary>Starts of Windows and what ended the time before them.</summary>
public sealed record StopHistory(IReadOnlyList<DateTime> BootsUtc, IReadOnlyList<SuddenStop> Stops)
{
    /// <summary>Every unexpected end, blue screens included, by the time Windows noted it.</summary>
    public IReadOnlyList<DateTime> UnexpectedUtc { get; init; } = [];

    /// <summary>Times at which the graphics card stopped responding without a blue screen.</summary>
    public IReadOnlyList<DateTime> Hangs { get; init; } = [];

    /// <summary>Newest first.</summary>
    public IReadOnlyList<StopSeries> Series { get; init; } = [];

    /// <summary>A PC that ends again within this time after an unexpected end is in a series.</summary>
    public static readonly TimeSpan SoonAgain = TimeSpan.FromMinutes(30), AtOnce = TimeSpan.FromMinutes(1);

    /// <param name="ends">Every unexpected end: start of Windows after it, and last sign of life before it.</param>
    internal static List<StopSeries> FindSeries(IEnumerable<(DateTime BootUtc, DateTime? AliveUtc)> ends)
    {
        var list = new List<StopSeries>();
        DateTime? first = null, last = null, boot = null;
        int count = 0;
        void Close() { if (count > 1) list.Add(new(first!.Value, last!.Value, count)); }
        foreach (var e in ends.OrderBy(e => e.BootUtc))
        {
            // It ran only shortly since the start that followed the end before.
            if (e.AliveUtc is { } alive && boot is { } from && alive >= from.AddMinutes(-1) && alive - from <= SoonAgain) { count++; last = alive; }
            else { Close(); (first, last, count) = (e.AliveUtc ?? e.BootUtc, e.AliveUtc ?? e.BootUtc, 1); }
            boot = e.BootUtc;
        }
        Close();
        list.Reverse();
        return list;
    }

    internal static SuddenStop WithDark(SuddenStop stop, DateTime bootUtc, DateTime? aliveUtc)
    {
        if (aliveUtc is not { } alive || alive > bootUtc) return stop;
        var dark = bootUtc - alive;
        return stop with { Dark = dark, Kind = stop.Kind == "power" && dark <= AtOnce ? "restart" : stop.Kind };
    }

    /// <summary>Windows writes down the time every minute; the event "the shutdown was unexpected" (6008) holds the last one, twice: local and UTC.</summary>
    internal static DateTime? Heartbeat(byte[] data)
    {
        if (data.Length < 32) return null;
        int W(int i) => BitConverter.ToUInt16(data, 16 + i * 2);
        try { return new DateTime(W(0), W(1), W(3), W(4), W(5), W(6), DateTimeKind.Utc); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static List<DateTime> Heartbeats(string recent)
    {
        var list = new List<DateTime>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, $"*[System[Provider[@Name='EventLog'] and EventID=6008 and {recent}]]"));
            while (reader.ReadEvent() is { } e)
                using (e)
                    if (XDocument.Parse(e.ToXml()).Descendants().FirstOrDefault(x => x.Name.LocalName == "Binary")?.Value is { Length: >= 64 } hex && Heartbeat(Convert.FromHexString(hex)) is { } at) list.Add(at);
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or FormatException) { }
        return list;
    }

    public static StopHistory Read(int days = 365)
    {
        string recent = $"TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]";
        var boots = Events($"*[System[Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=12 and {recent}]]").Select(e => e.TimeUtc).Order().ToList();
        var ends = Events($"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 and {recent}]]");
        var beats = Heartbeats(recent);
        var stops = new List<SuddenStop>();
        var all = new List<(DateTime, DateTime?)>();
        foreach (var e in ends)
        {
            int at = boots.FindLastIndex(b => b <= e.TimeUtc);
            var stop = Classify(e.TimeUtc, e.Data);
            // The log may not reach back to the start.
            if (at < 0 || e.TimeUtc - boots[at] > TimeSpan.FromHours(1)) { if (stop is not null) stops.Add(stop); continue; }
            DateTime boot = boots[at], before = at > 0 ? boots[at - 1] : DateTime.MinValue;
            var lives = beats.Where(b => b > before && b <= boot).Cast<DateTime?>().Append(LastSignOfLife(boot) is { } s && s > before ? s : null).ToList();
            var alive = lives.Max();
            if (stop?.Kind != "wake") all.Add((boot, alive)); // the PC had not gone down by itself
            if (stop is not null) stops.Add(WithDark(stop, boot, alive) with { BootUtc = boot, AliveUtc = alive });
        }
        var signs = StopSigns.Read(days);
        return new(boots, signs.Explain(stops)) { Hangs = signs.Hangs, UnexpectedUtc = ends.Select(e => e.TimeUtc).ToList(), Series = FindSeries(all) };
    }

    /// <summary>Kernel-Power 41 for one stop; null for a blue screen, which is reported elsewhere.</summary>
    internal static SuddenStop? Classify(DateTime timeUtc, IReadOnlyDictionary<string, string> data)
    {
        bool Set(string name) => data.TryGetValue(name, out var v) && v is not ("" or "0" or "0x0" or "false");
        if (Set("BugcheckCode")) return null;
        // The status of the boot loader is an error only when it was to bring back a hibernated Windows and could not.
        var stop = new SuddenStop(timeUtc, Set("PowerButtonTimestamp") || Set("LongPowerButtonPressDetected") ? "button" : Set("SleepInProgress") && Set("BootAppStatus") ? "wake"
            : Set("SleepInProgress") || Set("ConnectedStandbyInProgress") ? "transition" : "power");
        return stop with { Asleep = stop.Kind is "wake" or "transition" && (Set("ConnectedStandbyInProgress") || data.GetValueOrDefault("SleepInProgress") is "2" or "3" or "4" or "5") };
    }

    private static List<(DateTime TimeUtc, Dictionary<string, string> Data)> Events(string query)
    {
        var list = new List<(DateTime, Dictionary<string, string>)>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query));
            while (reader.ReadEvent() is { } e)
                using (e)
                {
                    if (e.TimeCreated is not { } time) continue;
                    XNamespace ns = "http://schemas.microsoft.com/win/2004/08/events/event";
                    list.Add((time.ToUniversalTime(), XDocument.Parse(e.ToXml()).Descendants(ns + "Data").Where(d => d.Attribute("Name") is not null)
                        .GroupBy(d => d.Attribute("Name")!.Value).ToDictionary(g => g.Key, g => g.First().Value)));
                }
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { /* the log may be unreadable under some policies */ }
        return list;
    }

    /// <summary>The last sign of life before a start: the newest entry of the system log.</summary>
    public static DateTime? LastSignOfLife(DateTime bootUtc)
    {
        try
        {
            string at = bootUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, $"*[System[TimeCreated[@SystemTime<'{at}']]]") { ReverseDirection = true });
            using var e = reader.ReadEvent();
            return e?.TimeCreated?.ToUniversalTime();
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A recording that broke off.</summary>
    public sealed record Broken(long Id, DateTime StartUtc, DateTime EndUtc);

    /// <summary>
    /// The recording that ended with this crash. Windows notes a crash only after the next start, sometimes hours later, so
    /// the times cannot simply be compared: the recording must have broken off in the run before that start, and the PC must
    /// not have lived on after it. Otherwise only Volt had been ended, and its data says nothing about the crash.
    /// </summary>
    public Broken? RecordingBefore(DateTime notedUtc, IEnumerable<Broken> recordings, Func<DateTime, DateTime?> lastSignOfLife)
    {
        int i = BootsUtc.ToList().FindLastIndex(b => b <= notedUtc);
        // Without the start in the log (it reaches back only so far) nothing can be said.
        if (i < 0 || notedUtc - BootsUtc[i] > TimeSpan.FromHours(1)) return null;
        DateTime boot = BootsUtc[i], before = i > 0 ? BootsUtc[i - 1] : DateTime.MinValue;
        var found = recordings.Where(r => r.EndUtc > before && r.EndUtc <= boot).OrderByDescending(r => r.EndUtc).ThenBy(r => r.StartUtc).FirstOrDefault();
        if (found is null) return null;
        return lastSignOfLife(boot) is { } alive && alive - found.EndUtc > TimeSpan.FromMinutes(2) ? null : found;
    }
}
