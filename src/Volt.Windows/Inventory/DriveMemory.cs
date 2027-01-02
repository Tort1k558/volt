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
    internal const int Days = 30, MostNotes = 60, MostDrives = 60;

    /// <summary>Notes the counters and tells every drive what has become of them.</summary>
    public static void Note(IReadOnlyList<DiskDetail> disks)
    {
        if (StateFile is not { } file) return;
        lock (Gate)
        {
            List<DriveRecord> known = [];
            try { if (File.Exists(file)) known = Whole(JsonSerializer.Deserialize<List<DriveRecord?>>(File.ReadAllText(file))); }
            catch (JsonException) { /* begins anew */ }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // held by somebody: what stands in it must not be written over
            if (!Note(disks, known, DateTime.UtcNow)) return;
            try
            {
                // On the drive before it takes the place of the old file: otherwise a power cut leaves an empty one.
                using (var to = new FileStream(file + ".tmp", FileMode.Create, FileAccess.Write)) { to.Write(JsonSerializer.SerializeToUtf8Bytes(known)); to.Flush(flushToDisk: true); }
                File.Move(file + ".tmp", file, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the next reading is noted then */ }
        }
    }

    /// <summary>Without what is missing in a damaged file.</summary>
    private static List<DriveRecord> Whole(List<DriveRecord?>? read)
    {
        var records = (read ?? []).OfType<DriveRecord>().Where(r => r is { Model: not null, Notes: not null }).ToList();
        foreach (var r in records) r.Notes.RemoveAll(n => n?.Counts is null);
        return records;
    }

    /// <returns>Whether there is something new to keep.</returns>
    internal static bool Note(IReadOnlyList<DiskDetail> disks, List<DriveRecord> known, DateTime nowUtc)
    {
        bool changed = false;
        foreach (var d in disks)
        {
            if (d.ToldAt is not null) continue; // numbers of an earlier look
            if (!d.CountersRead || (d.PowerOnHours ?? d.CounterHours) is not { } hours || d.Model.Length == 0) continue;
            // Two equal drives could be mixed up, and then one would be accused of what the other has done.
            if (disks.Count(o => o.Model == d.Model && o.SizeBytes == d.SizeBytes) > 1) continue;
            var counts = Counts(d);
            var record = known.Where(r => r.Model == d.Model && r.Size == d.SizeBytes && (d.PowerOnHours is null ? hours >= r.LastHours : Fits(r, hours, nowUtc)) && !Fell(r, counts, Meaning(d))).MaxBy(r => r.LastUtc);
            if (record is null) known.Add(record = new() { Model = d.Model, Size = d.SizeBytes });
            bool news = record.Notes.Count == 0 || !Same(record.Notes[^1].Counts, counts);
            if (news) record.Notes.Add(new(nowUtc, hours, counts));
            if (record.Notes.Count > MostNotes) record.Notes.RemoveAt(1); // the first one says since when the drive is known
            if (news || nowUtc - record.LastUtc > TimeSpan.FromHours(12)) { (record.LastUtc, record.LastHours) = (nowUtc, hours); changed = true; }
            // Work of unknown unit: seconds at worst, so that nothing is called settled too early.
            d.Trend = TrendOf(record, hours, nowUtc, Meaning(d), d.PowerOnHours is null ? 20 * 3600 : 20);
        }
        while (known.Count > MostDrives) known.Remove(known.MinBy(r => r.LastUtc)!);
        return changed;
    }

    /// <summary>
    /// The notes hold what the drive has told, as beta.39 and older wrote it, so both understand them: one that is installed again finds no
    /// "growth" in numbers it reads in another way. What a number means is asked when it is compared; null = it cannot be a count.
    /// </summary>
    private static Func<string, long, long?> Meaning(DiskDetail d) => (name, raw) => d.Smart.FirstOrDefault(a => a.Name == name) is { } a && a.Id != 199 ? DiskVerdict.Count(d, a with { Raw = raw }) : raw;

    /// <summary>
    /// The hours only go up, and never faster than the clock. Another drive of the same model does not fit, unless by a rare chance. Where they
    /// are minutes or seconds only the first holds: such a drive got a new record at every look, and sixty of them drove out all other drives.
    /// </summary>
    private static bool Fits(DriveRecord r, long hours, DateTime nowUtc) => hours >= r.LastHours && hours - r.LastHours <= (nowUtc - r.LastUtc).TotalHours + 26;

    /// <summary>
    /// These only go up. When one of them is lower, it is another drive or the count has begun anew, and then even a small number is
    /// news. Waiting sectors (197, 198) are left out: they go down when they are written again.
    /// </summary>
    private static readonly string[] Lasting = [.. new[] { 5, 187, 196, 199 }.Select(DiskDetails.AttributeName), Media, Reads];
    private static bool Fell(DriveRecord r, Dictionary<string, long> counts, Func<string, long, long?> meaning) =>
        Lasting.Any(name => counts.TryGetValue(name, out long now) && r.Notes.FindLast(n => n.Counts.ContainsKey(name)) is { } last && meaning(name, last.Counts[name]) > meaning(name, now));

    private static bool Same(Dictionary<string, long> a, Dictionary<string, long> b) => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out long v) && v == p.Value);

    internal const string Media = "disk.mediaErrors", Reads = "disk.readErrors";

    internal static Dictionary<string, long> Counts(DiskDetail d)
    {
        var counts = new Dictionary<string, long>();
        foreach (var a in d.Smart.Where(a => a.Id is 5 or 187 or 196 or 198 or 199 || a.Id == 197 && !DiskVerdict.CountsCorrections(d))) counts[a.Name] = a.Raw;
        // Only once there are some: a counter that is new in the notes would make Volt wait another month before it calls old errors settled.
        foreach (var a in d.Smart.Where(a => a.Id == 184 && DiskVerdict.Errors(d, a) > 0)) counts[a.Name] = a.Raw;
        if (d.Nvme is { } n) counts[Media] = n.MediaErrors;
        if (d.ReadErrorsUncorrected is { } r) counts[Reads] = r;
        return counts;
    }

    internal static DriveTrend TrendOf(DriveRecord record, long hours, DateTime nowUtc, Func<string, long, long?>? meaning = null, long work = 20)
    {
        meaning ??= (_, raw) => raw;
        var now = record.Notes[^1];
        var month = nowUtc - TimeSpan.FromDays(Days);
        var grown = new List<DriveGrowth>();
        bool watched = now.Counts.Count > 0;
        foreach (var (name, raw) in now.Counts)
        {
            if (meaning(name, raw) is not { } value) continue; // cannot be read, so it says nothing about growing
            long Of(DriveNote n) => meaning(name, n.Counts[name]) ?? long.MaxValue;
            // Each counter for itself: a reading may bring only some of them.
            var told = record.Notes.Where(n => n.Counts.ContainsKey(name)).ToList();
            // What it was a month ago: the last note before that, or the first one there is.
            int from = Math.Max(0, told.FindLastIndex(n => n.Utc <= month));
            if (told[from].Utc > month) watched = false;
            // The lowest since then: what went down and came back has grown.
            var least = told.Skip(from).MinBy(Of)!;
            if (value > Of(least)) grown.Add(new(name, Of(least), value, least.Utc > month ? least.Utc : month));
        }
        var then = record.Notes.LastOrDefault(n => n.Utc <= month) ?? record.Notes[0];
        // An incomplete reading changes nothing about since when the others are what they are.
        int same = record.Notes.Count - 1;
        while (same > 0 && record.Notes[same - 1].Counts.All(c => !now.Counts.TryGetValue(c.Key, out long v) || meaning(c.Key, v) == meaning(c.Key, c.Value))) same--;
        return new(grown, grown.Count == 0 && watched && hours - then.Hours >= work, record.Notes[same].Utc);
    }
}
