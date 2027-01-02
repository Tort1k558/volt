using System.Diagnostics.Eventing.Reader;

namespace Volt.Windows.Crashes;

/// <summary>
/// "Quiet for three weeks" means nothing when the PC was off for two of them. Windows notes every start and every waking, and at noon how
/// long it has been running; a day without any of these is a day on which nothing could crash.
/// </summary>
public static class RunDays
{
    /// <summary>Days since a moment on which the PC ran; null when the log does not reach back that far or cannot be read.</summary>
    public static Func<DateTime, int?> Read()
    {
        const int days = 130; // Volt judges after 120 days at the latest
        var signs = new List<DateTime>();
        var begins = CrashAnalyzer.LogBegins();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, "*[System[((Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=12) or (Provider[@Name='EventLog'] and (EventID=6005 or EventID=6013))"
                + " or (Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=107 or EventID=507)) or (Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1)"
                + $" or (Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27)) and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
            while (reader.ReadEvent() is { } e) using (e) if (e.TimeCreated is { } at) signs.Add(at.ToUniversalTime());
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { return _ => null; }
        return from => Since(signs, begins, from);
    }

    /// <param name="begins">Oldest entry of the log; null = not known.</param>
    internal static int? Since(IReadOnlyCollection<DateTime> signs, DateTime? begins, DateTime fromUtc) =>
        signs.Count == 0 || begins is null || begins > fromUtc ? null : signs.Where(s => s > fromUtc).Select(s => s.ToLocalTime().Date).Distinct().Count();
}
