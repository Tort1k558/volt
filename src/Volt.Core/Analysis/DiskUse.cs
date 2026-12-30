namespace Volt.Core.Analysis;

/// <summary>One request to a drive; it was on its way from Start to End (ms).</summary>
public readonly record struct DiskRequest(int Disk, string Process, int ProcessId, string File, int Size, bool Write, long Offset, double Start, double End);

/// <param name="Share">Share of the busy time of the drive, 0..1.</param>
/// <param name="Folder">Where most of it happens, or the single file; "" when Windows did not tell.</param>
/// <param name="Processes">So many processes of that name took part.</param>
public sealed record DiskUser(string Name, double Share, string Folder, int Processes)
{
    /// <summary>The one of them that kept the drive busy most; 0 when it is not known.</summary>
    public int Pid { get; init; }
}

/// <param name="Busy">Share of the time with at least one request on its way, 0..1.</param>
/// <param name="Jumps">Share of requests far away from the one before: poison for a hard disk.</param>
public sealed record DiskLoad(int Disk, double Busy, double BytesPerSecond, double Jumps, IReadOnlyList<DiskUser> Users)
{
    public bool IsBusy => Busy >= 0.5;
    public int Requests { get; init; }
    /// <summary>Busy time for each request (ms). Waiting side by side is not counted twice, so a long queue alone does not make a drive slow.</summary>
    public double EachMs { get; init; }
    /// <summary>
    /// For an SSD: the drive itself is the brake. A sound one needs 0.1 ms and the time for the data; here it is at least five times as
    /// much and more than 1.5 ms. Writes that a program wants confirmed at once take 1 to 3 ms on simple but sound ones, so they get
    /// more time. Health data say nothing about this: a driver, the firmware or a full drive can be behind it.
    /// </summary>
    public bool AnswersSlowly => IsBusy && Requests >= 100 && EachMs >= Math.Max(MostlyWrites ? 4 : 1.5, 5 * (0.1 + BytesEach / 300e3));
    public bool MostlyWrites { get; init; }
    public double BytesEach { get; init; }
    /// <summary>Hardly any data although the drive is fully busy: it is occupied with searching, not with reading.</summary>
    public bool Scattered => Jumps >= 0.5 && BytesPerSecond < 20e6;
    /// <summary>The page file is behind it: the PC has too little memory, not a slow drive.</summary>
    public bool Paging => Users.Count > 0 && Users[0].Folder.EndsWith("pagefile.sys", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Who keeps the drives busy. Several requests wait at the same time, so their durations cannot simply be added: every
/// moment is divided among the requests on their way.
/// </summary>
public static class DiskUse
{
    public static List<DiskLoad> Analyze(IReadOnlyList<DiskRequest> requests, double spanMs) =>
        requests.GroupBy(r => r.Disk).OrderBy(g => g.Key).Select(g => One(g.Key, [.. g], spanMs)).ToList();

    private static DiskLoad One(int disk, List<DiskRequest> list, double span)
    {
        var shares = new double[list.Count];
        var points = new List<(double At, int Index, bool Begin)>(list.Count * 2);
        for (int i = 0; i < list.Count; i++) { points.Add((list[i].Start, i, true)); points.Add((Math.Max(list[i].Start, list[i].End), i, false)); }
        points.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : b.Begin.CompareTo(a.Begin));
        // "Paid" grows by the time each request on its way is due; the difference between end and beginning is its share.
        double busy = 0, paid = 0, last = 0;
        int open = 0;
        foreach (var (at, index, begin) in points)
        {
            if (open > 0) { busy += at - last; paid += (at - last) / open; }
            last = at;
            if (begin) { open++; shares[index] = -paid; } else { open--; shares[index] += paid; }
        }
        long before = -1;
        int jumps = 0;
        foreach (var r in list.OrderBy(r => r.End)) { if (before >= 0 && Math.Abs(r.Offset - before) > 1 << 20) jumps++; before = r.Offset + r.Size; }
        var users = list.Select((r, i) => (Request: r, Share: shares[i])).GroupBy(x => x.Request.Process, StringComparer.OrdinalIgnoreCase)
            .Select(g => new DiskUser(g.Key, busy > 0 ? g.Sum(x => x.Share) / busy : 0, Place(g.Select(x => (x.Request.File, x.Share)).ToList()), g.Select(x => x.Request.ProcessId).Distinct().Count())
                { Pid = g.GroupBy(x => x.Request.ProcessId).MaxBy(p => p.Sum(x => x.Share))!.Key })
            .OrderByDescending(u => u.Share).ToList();
        return new(disk, span > 0 ? Math.Min(1, busy / span) : 0, span > 0 ? list.Sum(r => (double)r.Size) / span * 1000 : 0, list.Count > 1 ? jumps / (list.Count - 1.0) : 0, users) { Requests = list.Count, EachMs = busy / list.Count, BytesEach = list.Average(r => (double)r.Size), MostlyWrites = list.Count(r => r.Write) * 2 > list.Count };
    }

    /// <summary>The deepest folder, or the file, that most of the time went to.</summary>
    internal static string Place(IReadOnlyList<(string File, double Share)> files)
    {
        var named = files.Where(f => f.File.Length > 3).ToList();
        double all = named.Sum(f => f.Share), needed = all * 0.6;
        if (all <= 0 || all < files.Sum(f => f.Share) * 0.3) return "";
        var sums = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, share) in named)
            for (int at = file.IndexOf('\\'); ; at = file.IndexOf('\\', at + 1))
            {
                string part = at < 0 ? file : file[..at];
                sums[part] = sums.GetValueOrDefault(part) + share;
                if (at < 0) break;
            }
        return sums.Where(s => s.Value >= needed).Select(s => s.Key).MaxBy(k => k.Length) ?? "";
    }
}
