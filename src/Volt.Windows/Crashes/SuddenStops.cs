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
/// shutting down or going to sleep; "power": no trace at all — power failure, reset button or power supply.
/// </param>
public sealed record SuddenStop(DateTime TimeUtc, string Kind);

/// <summary>Starts of Windows and what ended the time before them.</summary>
public sealed record StopHistory(IReadOnlyList<DateTime> BootsUtc, IReadOnlyList<SuddenStop> Stops)
{
    /// <summary>Every unexpected end, blue screens included, by the time Windows noted it.</summary>
    public IReadOnlyList<DateTime> UnexpectedUtc { get; init; } = [];

    public static StopHistory Read(int days = 365)
    {
        string recent = $"TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]";
        var boots = Events($"*[System[Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=12 and {recent}]]").Select(e => e.TimeUtc).Order().ToList();
        var ends = Events($"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 and {recent}]]");
        var stops = ends.Select(e => Classify(e.TimeUtc, e.Data)).OfType<SuddenStop>().OrderByDescending(s => s.TimeUtc).ToList();
        return new(boots, stops) { UnexpectedUtc = ends.Select(e => e.TimeUtc).ToList() };
    }

    /// <summary>Kernel-Power 41 for one stop; null for a blue screen, which is reported elsewhere.</summary>
    internal static SuddenStop? Classify(DateTime timeUtc, IReadOnlyDictionary<string, string> data)
    {
        bool Set(string name) => data.TryGetValue(name, out var v) && v is not ("" or "0" or "0x0" or "false");
        if (Set("BugcheckCode")) return null;
        return new(timeUtc, Set("PowerButtonTimestamp") || Set("LongPowerButtonPressDetected") ? "button" : Set("SleepInProgress") || Set("ConnectedStandbyInProgress") ? "transition" : "power");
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
