using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Volt.Windows.Inventory;

/// <summary>An error of a drive in the log of Windows; the number is the one the drive had at that moment.</summary>
public readonly record struct DiskError(DateTime TimeUtc, int Id, int Number);

/// <summary>A drive that was connected: number, model and kind of connection as Windows noted them.</summary>
/// <param name="Id">Windows gives it to the drive itself: it stays when the number changes, and tells equal models apart.</param>
public readonly record struct DiskSeen(DateTime TimeUtc, int Number, string Model, int Bus, Guid Id = default, long Size = 0);

/// <summary>A drive that is connected now.</summary>
public readonly record struct DiskNow(int Number, string Model, long Size = 0)
{
    /// <summary>
    /// Whether the log means this drive. Where the maker is told apart from the model (USB, SAS, RAID), the log has "Virtual Disk" and Windows
    /// shows "Msft Virtual Disk": errors of such drives belonged to nobody, and Volt was silent. The size guards against names like "SSD".
    /// </summary>
    public bool Is(DiskSeen seen) => Model.Trim() is { Length: > 0 } own && seen.Model.Length > 0
        && (own.Equals(seen.Model, StringComparison.OrdinalIgnoreCase) || Size > 0 && Size == seen.Size && own.EndsWith(" " + seen.Model, StringComparison.OrdinalIgnoreCase));
}

/// <summary>What a drive has reported.</summary>
/// <param name="Size">Of the drive in the log, when it is not certain which one it was; 0 = not noted.</param>
/// <param name="Number">Its present number; -1 when it cannot be told which of <paramref name="Alike"/> equal drives it was.</param>
public readonly record struct DiskFault(string Model, int Count, DateTime LastUtc, int Number = -1, int Alike = 1, long Size = 0)
{
    public bool Unsure => Alike > 1 && Number < 0;
}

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

    /// <param name="strict">An error while reading the log is thrown: "nothing read" is not "no errors".</param>
    public static List<DiskError> Read(int days, bool strict = false) => Read(days, "EventID=7 or EventID=154", strict);

    /// <summary>The drive did not answer in time and was asked again.</summary>
    public static List<DiskError> ReadRetries(int days, bool strict = false) => Read(days, "EventID=153", strict);

    private static List<DiskError> Read(int days, string which, bool strict)
    {
        var list = new List<DiskError>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName,
                $"*[System[Provider[@Name='disk'] and ({which}) and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
                using (e) if (e.TimeCreated is { } at) list.Add(new(at.ToUniversalTime(), e.Id, NumberOf(e)));
        }
        catch (Exception ex) when (!strict && ex is (EventLogException or UnauthorizedAccessException)) { /* then nothing is claimed */ }
        return list;
    }

    /// <summary>Drives as they were connected; empty without administrator rights.</summary>
    public static List<DiskSeen> Seen()
    {
        var list = new List<DiskSeen>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("Microsoft-Windows-Partition/Diagnostic", PathType.LogName, "*[System[EventID=1006]]"));
            using var fields = new EventLogPropertySelector(["Event/EventData/Data[@Name='DiskNumber']", "Event/EventData/Data[@Name='Model']", "Event/EventData/Data[@Name='BusType']", "Event/EventData/Data[@Name='Capacity']", "Event/EventData/Data[@Name='DiskId']"]);
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
                using (e)
                {
                    if (e.TimeCreated is not { } at || e is not EventLogRecord record) continue;
                    var v = record.GetPropertyValues(fields);
                    // Without a size the entry tells that a drive was taken out.
                    if (v[0] is null || v[2] is null || v[3] is null || Convert.ToUInt64(v[3], CultureInfo.InvariantCulture) == 0) continue;
                    list.Add(new(at.ToUniversalTime(), Convert.ToInt32(v[0], CultureInfo.InvariantCulture), (v[1]?.ToString() ?? "").Trim(), Convert.ToInt32(v[2], CultureInfo.InvariantCulture), v[4] is Guid id ? id : default, (long)Math.Min(long.MaxValue, Convert.ToUInt64(v[3], CultureInfo.InvariantCulture))));
                }
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or FormatException or OverflowException) { /* the drives stay unknown */ }
        return list;
    }

    /// <summary>The same for the drive Windows runs from. The drives are only asked when there are errors at all.</summary>
    public static DiskFault? OfSystemDrive(int days = 90)
    {
        try
        {
            if (Read(days) is not { Count: > 0 } errors || Seen() is not { Count: > 0 } seen) return null;
            string system = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:").TrimEnd('\\');
            var disks = DiskDetails.Read();
            if (disks.Find(d => d.Volumes.Contains(system, StringComparer.OrdinalIgnoreCase)) is not { } own) return null;
            // It is evidence against this drive, so one of two equal ones is not enough.
            return OfConnected(errors, seen, Now(disks)).Where(f => !f.Unsure && f.Number == own.DiskNumber).Select(f => (DiskFault?)f).FirstOrDefault();
        }
        catch (Exception) { return null; }
    }

    internal const int ManyRetries = 5;

    public static List<DiskNow> Now(IEnumerable<DiskDetail> disks) => disks.Select(d => new DiskNow(d.DiskNumber, d.Model.Trim(), d.SizeBytes)).ToList();

    /// <summary>
    /// The drives that are connected, without asking one of them: those of the log whose device Windows lists as present. Of each model
    /// as many as there are devices, the ones noted last, because a drive keeps its old entries under other numbers.
    /// </summary>
    internal static List<DiskNow> Connected(IReadOnlyList<DiskSeen> seen, IReadOnlyList<string> present) =>
        seen.GroupBy(s => s.Number).Select(g => g.MaxBy(s => s.TimeUtc)).GroupBy(s => s.Model, StringComparer.OrdinalIgnoreCase)
            .SelectMany(g => g.OrderByDescending(s => s.TimeUtc).Take(present.Count(p => DiskDetails.Matches(p, g.Key)))).Select(s => new DiskNow(s.Number, s.Model, s.Size)).ToList();

    /// <summary>The names of the drives Windows has started, from the registry.</summary>
    internal static List<string> Present()
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\disk\Enum");
        return key is null ? [] : key.GetValueNames().Where(n => n.All(char.IsAsciiDigit)).Select(n => key.GetValue(n) as string ?? "").ToList();
    }

    /// <summary>
    /// Which of the connected drives an error belongs to; null when it is none of them. Of equal ones only the identity tells, and copied
    /// drives share even that.
    /// </summary>
    private static DiskNow? Owner(DiskSeen then, IReadOnlyList<DiskSeen> seen, List<DiskNow> alike)
    {
        if (alike.Count == 0) return null;
        if (alike.Count == 1) return alike[0];
        var same = then.Id == default ? [] : alike.Where(d => Which(seen, d.Number, DateTime.MaxValue) is { } s && s.Id == then.Id && d.Is(s)).ToList();
        return same.Count == 1 ? same[0] : new(-1, alike[0].Model, alike.Exists(d => d.Size == then.Size) ? then.Size : 0);
    }

    /// <summary>Of one model there are several sizes ("Virtual Disk", "Samsung SSD 870"), and the log knows the size. Without an equal one all of the model stay.</summary>
    private static List<DiskNow> Alike(DiskSeen then, IReadOnlyList<DiskSeen> seen, IReadOnlyList<DiskNow> connected)
    {
        var all = connected.Where(d => d.Is(then) && !Another(d, then, seen)).ToList();
        return then.Size > 0 && all.Where(d => d.Size == 0 || d.Size == then.Size).ToList() is { Count: > 0 } equal ? equal : all;
    }

    /// <summary>
    /// Windows has noted the connected drive itself, with its whole name and its own size. Then an entry whose name only ends alike, or with
    /// another size, was a drive that is gone: an old one in a case for USB, or the smaller stick of the same maker.
    /// </summary>
    private static bool Another(DiskNow d, DiskSeen then, IReadOnlyList<DiskSeen> seen)
    {
        bool Named(DiskSeen s) => d.Model.Trim().Equals(s.Model, StringComparison.OrdinalIgnoreCase);
        return !Named(then) && seen.Any(s => Named(s) && (d.Size == 0 || s.Size == 0 || s.Size == d.Size))
            || d.Size > 0 && then.Size > 0 && d.Size != then.Size && seen.Any(s => s.Size == d.Size && d.Is(s));
    }

    private static List<DiskFault> ByDrive(IEnumerable<DiskError> errors, IReadOnlyList<DiskSeen> seen, IReadOnlyList<DiskNow> connected, Func<DiskSeen, bool> counts)
    {
        var found = new List<(DateTime At, DiskNow Drive, int Alike)>();
        foreach (var e in errors)
            if (Which(seen, e.Number, e.TimeUtc) is { } then && !Virtual(then.Bus) && counts(then) && Alike(then, seen, connected) is var alike && Owner(then, seen, alike) is { } owner)
                found.Add((e.TimeUtc, owner, alike.Count));
        return found.GroupBy(x => (Model: x.Drive.Model.ToUpperInvariant(), x.Drive.Number, Size: x.Drive.Number < 0 ? x.Drive.Size : 0))
            .Select(g => new DiskFault(g.First().Drive.Model.Trim(), g.Count(), g.Max(x => x.At), g.Key.Number, g.First().Alike, g.Key.Size)).OrderByDescending(f => f.Count).ToList();
    }

    /// <summary>
    /// Built-in drives that had to be asked again and again. Once or twice happens when a PC wakes up, and drives that can be pulled out
    /// do it whenever somebody does so.
    /// </summary>
    public static List<DiskFault> Retried(IReadOnlyList<DiskError> retries, IReadOnlyList<DiskSeen> seen, IReadOnlyList<DiskNow> connected) =>
        ByDrive(retries, seen, connected, d => !Removable(d.Bus)).Where(f => f.Count >= ManyRetries).ToList();

    /// <summary>Errors reported by the hardware of drives that are connected now.</summary>
    public static List<DiskFault> OfConnected(IReadOnlyList<DiskError> errors, IReadOnlyList<DiskSeen> seen, IReadOnlyList<DiskNow> connected) =>
        ByDrive(errors.Where(e => ByHardware(e.Id)), seen, connected, _ => true);

    /// <summary>Errors of hardware of which nobody can tell the drive: the log that knows it is closed without administrator rights, has forgotten it, or has no name for it.</summary>
    public static int Unassigned(IReadOnlyList<DiskError> errors, IReadOnlyList<DiskSeen> seen) => errors.Count(e => ByHardware(e.Id) && (Which(seen, e.Number, e.TimeUtc) is not { } then || then.Model.Length == 0 && !Virtual(then.Bus)));

    /// <summary>Errors of the drive with this number: how many, and whether they may also belong to its equal.</summary>
    public static (int Count, bool Unsure) OfDrive(IReadOnlyList<DiskFault> faults, int number, string model, long size = 0)
    {
        int own = faults.Where(f => !f.Unsure && f.Number == number).Sum(f => f.Count);
        // What is known for certain comes first.
        return own >= 2 ? (own, false) : faults.Where(f => f.Unsure && f.Model.Equals(model.Trim(), StringComparison.OrdinalIgnoreCase) && (size == 0 || f.Size == 0 || f.Size == size)).Sum(f => f.Count) is > 0 and var shared ? (own + shared, true) : (own, false);
    }

    /// <summary>The name in a message about one moment: the number it had then is added when the PC has known several of this model.</summary>
    internal static string NameOf(DiskSeen drive, IEnumerable<DiskSeen> seen) =>
        seen.Where(s => s.Id != default && s.Model.Equals(drive.Model, StringComparison.OrdinalIgnoreCase)).Select(s => s.Id).Distinct().Count() > 1 ? $"{drive.Model} (#{drive.Number})" : drive.Model;
}
