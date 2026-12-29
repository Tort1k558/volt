using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Volt.Windows.Inventory;

/// <summary>An error of a drive in the log of Windows; the number is the one the drive had at that moment.</summary>
public readonly record struct DiskError(DateTime TimeUtc, int Id, int Number);

/// <summary>A drive that was connected: number, model and kind of connection as Windows noted them.</summary>
public readonly record struct DiskSeen(DateTime TimeUtc, int Number, string Model, int Bus);

/// <summary>
/// Errors of drives with the drive they belong to. Numbers of drives are given anew all the time, so a number alone would blame the
/// wrong one: disk 2 was an old hard disk in summer and is the system drive now. Which drive had it then is in another log of
/// Windows, readable with administrator rights only.
/// </summary>
public static partial class DiskErrors
{
    /// <summary>The drive itself reported that it could not do it: a bad block, or an error of the hardware.</summary>
    public static bool ByHardware(int id) => id is 7 or 154;
    /// <summary>An image file that was mounted. It "fails" whenever it is taken out, which says nothing about the PC.</summary>
    public static bool Virtual(int bus) => bus is 14 or 15;
    /// <summary>USB, SD and MMC: taken out while something is written, they log errors as well.</summary>
    public static bool Removable(int bus) => bus is 7 or 12 or 13;

    [GeneratedRegex(@"Harddisk(\d+)", RegexOptions.IgnoreCase)] private static partial Regex Numbered();

    /// <summary>Only the number of the drive is taken from the entry.</summary>
    internal static int NumberOf(EventRecord e)
    {
        try { return e.Properties.Count > 0 && Numbered().Match(e.Properties[0].Value?.ToString() ?? "") is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1; }
        catch (Exception ex) when (ex is EventLogException or OverflowException) { return -1; }
    }

    /// <summary>The drive that had this number last before the moment; null when that is not known.</summary>
    public static DiskSeen? Which(IReadOnlyList<DiskSeen> seen, int number, DateTime timeUtc)
    {
        DiskSeen? best = null;
        foreach (var s in seen) if (s.Number == number && s.TimeUtc <= timeUtc && (best is not { } b || s.TimeUtc > b.TimeUtc)) best = s;
        return best;
    }

    public static List<DiskError> Read(int days) => Read(days, "EventID=7 or EventID=154");

    /// <summary>The drive did not answer in time and was asked again.</summary>
    public static List<DiskError> ReadRetries(int days) => Read(days, "EventID=153");

    private static List<DiskError> Read(int days, string which)
    {
        var list = new List<DiskError>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName,
                $"*[System[Provider[@Name='disk'] and ({which}) and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
                using (e) if (e.TimeCreated is { } at) list.Add(new(at.ToUniversalTime(), e.Id, NumberOf(e)));
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { /* then nothing is claimed */ }
        return list;
    }

    /// <summary>Drives as they were connected; empty without administrator rights.</summary>
    public static List<DiskSeen> Seen()
    {
        var list = new List<DiskSeen>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("Microsoft-Windows-Partition/Diagnostic", PathType.LogName, "*[System[EventID=1006]]"));
            using var fields = new EventLogPropertySelector(["Event/EventData/Data[@Name='DiskNumber']", "Event/EventData/Data[@Name='Model']", "Event/EventData/Data[@Name='BusType']", "Event/EventData/Data[@Name='Capacity']"]);
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
                using (e)
                {
                    if (e.TimeCreated is not { } at || e is not EventLogRecord record) continue;
                    var v = record.GetPropertyValues(fields);
                    // Without a size the entry tells that a drive was taken out.
                    if (v[0] is null || v[2] is null || v[3] is null || Convert.ToUInt64(v[3], CultureInfo.InvariantCulture) == 0) continue;
                    list.Add(new(at.ToUniversalTime(), Convert.ToInt32(v[0], CultureInfo.InvariantCulture), (v[1]?.ToString() ?? "").Trim(), Convert.ToInt32(v[2], CultureInfo.InvariantCulture)));
                }
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or FormatException or OverflowException) { /* the drives stay unknown */ }
        return list;
    }

    /// <summary>The same for the drive Windows runs from. The drives are only asked when there are errors at all.</summary>
    public static (string Model, int Count, DateTime LastUtc)? OfSystemDrive(int days = 90)
    {
        try
        {
            if (Read(days) is not { Count: > 0 } errors || Seen() is not { Count: > 0 } seen) return null;
            string system = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:").TrimEnd('\\');
            var own = DiskDetails.Read().Where(d => d.Volumes.Contains(system, StringComparer.OrdinalIgnoreCase)).Select(d => d.Model);
            return OfConnected(errors, seen, own) is [var first, ..] ? first : null;
        }
        catch (Exception) { return null; }
    }

    internal const int ManyRetries = 5;

    /// <summary>
    /// Built-in drives that had to be asked again and again. Once or twice happens when a PC wakes up, and drives that can be pulled out
    /// do it whenever somebody does so.
    /// </summary>
    public static List<(string Model, int Count, DateTime LastUtc)> Retried(IReadOnlyList<DiskError> retries, IReadOnlyList<DiskSeen> seen, IEnumerable<string> connected)
    {
        var models = connected.Select(m => m.Trim()).Where(m => m.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return retries.Select(e => (Error: e, Disk: Which(seen, e.Number, e.TimeUtc)))
            .Where(x => x.Disk is { } d && !Virtual(d.Bus) && !Removable(d.Bus) && models.Contains(d.Model)).GroupBy(x => x.Disk!.Value.Model, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, Count: g.Count(), g.Max(x => x.Error.TimeUtc))).Where(x => x.Count >= ManyRetries).OrderByDescending(x => x.Count).ToList();
    }

    /// <summary>Errors reported by the hardware of drives that are connected now, by model.</summary>
    public static List<(string Model, int Count, DateTime LastUtc)> OfConnected(IReadOnlyList<DiskError> errors, IReadOnlyList<DiskSeen> seen, IEnumerable<string> connected)
    {
        var models = connected.Select(m => m.Trim()).Where(m => m.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return errors.Where(e => ByHardware(e.Id)).Select(e => (Error: e, Disk: Which(seen, e.Number, e.TimeUtc)))
            .Where(x => x.Disk is { } d && !Virtual(d.Bus) && models.Contains(d.Model)).GroupBy(x => x.Disk!.Value.Model, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Count(), g.Max(x => x.Error.TimeUtc))).OrderByDescending(x => x.Item2).ToList();
    }
}
