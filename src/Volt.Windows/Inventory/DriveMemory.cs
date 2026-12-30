using System.Text.Json;

namespace Volt.Windows.Inventory;

/// <summary>The error counters of a drive at one moment. Noted only when one of them has changed.</summary>
public sealed record DriveNote(DateTime Utc, long Hours, Dictionary<string, long> Counts);

/// <summary>One drive as Volt remembers it. No serial number: model, size and the hours it has run are enough to know it again.</summary>
public sealed class DriveRecord
{
    public string Model { get; set; } = "";
    public long Size { get; set; }
    public DateTime LastUtc { get; set; }
    public long LastHours { get; set; }
    public List<DriveNote> Notes { get; set; } = [];
}

public sealed record DriveGrowth(string Counter, long From, long To, DateTime SinceUtc);

/// <param name="Grown">Counters that went up in the last 30 days.</param>
/// <param name="Settled">Watched for at least 30 days, the drive has been at work, and none went up.</param>
/// <param name="SinceUtc">Since when the counters have been what they are.</param>
public sealed record DriveTrend(IReadOnlyList<DriveGrowth> Grown, bool Settled, DateTime SinceUtc);

/// <summary>
/// "Do the numbers grow?" is the question that decides about a drive with errors: eight bad sectors since years are a scar, eight new
/// ones in a week are the beginning of the end. Nobody writes the numbers down, so Volt does.
/// </summary>
public static class DriveMemory
{
    /// <summary>Where the counters are kept; null (tests, the command line) means that nothing is kept.</summary>
    public static string? StateFile { get; set; }
    private static readonly Lock Gate = new();
    internal const int Days = 30, MostNotes = 60;

    /// <summary>Notes the counters and tells every drive what has become of them.</summary>
    public static void Note(IReadOnlyList<DiskDetail> disks)
    {
        if (StateFile is not { } file) return;
        lock (Gate)
        {
            List<DriveRecord> known = [];
            try { if (File.Exists(file)) known = JsonSerializer.Deserialize<List<DriveRecord>>(File.ReadAllText(file)) ?? []; }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { /* begins anew */ }
            if (!Note(disks, known, DateTime.UtcNow)) return;
            try
            {
                File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(known));
                File.Move(file + ".tmp", file, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the next reading is noted then */ }
        }
    }

    /// <returns>Whether there is something new to keep.</returns>
    internal static bool Note(IReadOnlyList<DiskDetail> disks, List<DriveRecord> known, DateTime nowUtc)
    {
        bool changed = false;
        foreach (var d in disks)
        {
            if (!d.CountersRead || d.PowerOnHours is not { } hours || d.Model.Length == 0) continue;
            // Two equal drives could be mixed up, and then one would be accused of what the other has done.
            if (disks.Count(o => o.Model == d.Model && o.SizeBytes == d.SizeBytes) > 1) continue;
            var counts = Counts(d);
            var record = known.Where(r => r.Model == d.Model && r.Size == d.SizeBytes && Fits(r, hours, nowUtc)).MaxBy(r => r.LastUtc);
            if (record is null) known.Add(record = new() { Model = d.Model, Size = d.SizeBytes });
            bool news = record.Notes.Count == 0 || !Same(record.Notes[^1].Counts, counts);
            if (news) record.Notes.Add(new(nowUtc, hours, counts));
            if (record.Notes.Count > MostNotes) record.Notes.RemoveAt(1); // the first one says since when the drive is known
            if (news || nowUtc - record.LastUtc > TimeSpan.FromHours(12)) { (record.LastUtc, record.LastHours) = (nowUtc, hours); changed = true; }
            d.Trend = TrendOf(record, hours, nowUtc);
        }
        return changed;
    }

    /// <summary>The hours only go up, and never faster than the clock. Another drive of the same model does not fit, unless by a rare chance.</summary>
    private static bool Fits(DriveRecord r, long hours, DateTime nowUtc) => hours >= r.LastHours && hours - r.LastHours <= (nowUtc - r.LastUtc).TotalHours + 26;

    private static bool Same(Dictionary<string, long> a, Dictionary<string, long> b) => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out long v) && v == p.Value);

    internal const string Media = "disk.mediaErrors", Reads = "disk.readErrors";

    internal static Dictionary<string, long> Counts(DiskDetail d)
    {
        var counts = new Dictionary<string, long>();
        foreach (var a in d.Smart.Where(a => a.Id is 5 or 187 or 196 or 198 or 199 || a.Id == 197 && !DiskVerdict.CountsCorrections(d))) counts[a.Name] = a.Raw;
        if (d.Nvme is { } n) counts[Media] = n.MediaErrors;
        if (d.ReadErrorsUncorrected is { } r) counts[Reads] = r;
        return counts;
    }

    internal static DriveTrend TrendOf(DriveRecord record, long hours, DateTime nowUtc)
    {
        var now = record.Notes[^1];
        var month = nowUtc - TimeSpan.FromDays(Days);
        // What it was a month ago: the last note before that, or the first one there is.
        var then = record.Notes.LastOrDefault(n => n.Utc <= month) ?? record.Notes[0];
        var grown = now.Counts.Where(c => then.Counts.TryGetValue(c.Key, out long old) && c.Value > old).Select(c => new DriveGrowth(c.Key, then.Counts[c.Key], c.Value, then.Utc > month ? then.Utc : month)).ToList();
        return new(grown, grown.Count == 0 && record.Notes[0].Utc <= month && hours - then.Hours >= 20, now.Utc);
    }
}
