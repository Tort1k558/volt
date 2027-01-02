namespace Volt.Windows.Inventory;

/// <param name="Key">Text key behind "disk.problem.".</param>
public sealed record DiskReason(string Key, params object[] Args);

/// <summary>
/// The one judgement of a drive for the whole program. "Problem" means the drive may fail at any time; "Warning" means it
/// has already lost or repaired data, or is nearly worn out.
/// </summary>
public sealed record DiskVerdict(HealthLevel Level, IReadOnlyList<DiskReason> Reasons)
{
    /// <summary>What to do, in one word: now, growing, cable, wear, watch, settled or none; "" when nothing is known.</summary>
    public string Act => Level switch
    {
        HealthLevel.Problem => "now",
        HealthLevel.Warning => Growing ? "growing" : Settled ? "settled" : Reasons.All(r => r.Key == "cable") ? "cable" : Reasons.All(r => r.Key == "wear") ? "wear" : "watch",
        HealthLevel.Ok => Looked ? "none" : "",
        _ => Unsure ? "unsure" : "",
    };
    /// <summary>Nothing speaks against the drive, but a counter of lost data holds a number that cannot be one. That is missing data, and missing data is not "healthy".</summary>
    public bool Unsure => Level == HealthLevel.NotChecked && Reasons.Any(r => r.Key == "unreadable");
    /// <summary>The drive loses more than it did.</summary>
    public bool Growing => Reasons.Any(r => r.Key == "grown");
    /// <summary>Old errors that have not become more for a month. Sectors that wait (197, 198) are data that cannot be read now, and stay a warning.</summary>
    public bool Settled { get; private init; }
    /// <summary>Errors were asked for. Behind many USB adapters Windows tells only the hours, and "nothing to do" would be a promise.</summary>
    private bool Looked { get; init; }

    // Temperatures cross their limit on a hot day; that says nothing about the drive's health.
    private static bool AboutHeat(SmartAttribute a) => a.Id is 190 or 194;
    private const int NvmeHeatBit = 0x02, NvmeSpareBit = 0x01;

    /// <summary>
    /// Counter 197 is "sectors waiting for reallocation" on hard disks. SSDs of Crucial and Micron count corrections in progress
    /// there: it goes to 1 and back to 0 several times a week on a healthy drive. Data really lost shows in 5, 187 and 198.
    /// </summary>
    internal static bool CountsCorrections(DiskDetail d) => d.MediaType == "SSD"
        && System.Text.RegularExpressions.Regex.IsMatch(d.Model, @"^(Crucial|Micron|MTFD|CT\d+\w*SSD)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static bool Plain(DiskDetail d) => System.Text.RegularExpressions.Regex.IsMatch(d.Model, @"^(ST\d|WDC )", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// How many errors a counter of lost data stands for; null when the number cannot be a count. Six bytes are there, and makers put more than
    /// one number into them. Learned from 285,000 reports (tools/dev/health), where the drive's own rating and its own log of errors tell which
    /// part is the count:
    /// 5, 187 and 196 on hard disks: the lower 16 bits; Fujitsu keeps the spare sectors above them, Hitachi, Samsung and Toshiba the events.
    /// Seagate and Western Digital count beyond 65535 there. 184: the part above, each error takes one point of the rating.
    /// SSDs do not pack: Crucial and Micron count in whole blocks, and 65536 was taken for "none".
    /// </summary>
    internal static long? Count(DiskDetail d, SmartAttribute a)
    {
        bool hdd = d.MediaType == "HDD";
        // More than the drive has sectors is below zero, packed in an unknown way, or another counter under this number.
        bool possible = a.Raw <= (d.SizeBytes > 0 ? d.SizeBytes / 512 : uint.MaxValue - 0xFFFFL);
        long low = a.Raw & 0xFFFF;
        switch (a.Id)
        {
            case 5 or 187 or 196 when hdd: return a.Raw <= 0xFFFF || a.Raw <= uint.MaxValue && Plain(d) ? a.Raw : low;
            case 5 or 196: return possible ? a.Raw : null;
            case 187: return a.Raw;
            case 184: return !hdd ? 0 : a.Raw > 0xFFFF ? a.Raw >> 16 : a.Raw; // SSDs count something else there: bad blocks from the factory, or corrections
            case 197 or 198:
                if (a.Id == 197 && CountsCorrections(d)) return 0;
                return possible ? a.Raw : hdd && a.Raw > uint.MaxValue && low > 0 ? low : null;
            default: return 0;
        }
    }
    internal static long Errors(DiskDetail d, SmartAttribute a) => Count(d, a) ?? 0;

    /// <summary>Counters of wear. At their limit the drive is used up, which is no failure yet.</summary>
    private static bool AboutWear(SmartAttribute a) => a.Id is 169 or 173 or 177 or 202 or 230 or 231 or 232 or 233;
    /// <summary>
    /// A rating of 0 is mostly "not told", and here it is "nothing left": with these the statistics of the same drives told 100 to 210 % used.
    /// Only for drives without such statistics; 231 of other makers stands at 0 on new drives.
    /// </summary>
    private static bool UsedUp(SmartAttribute a) => a is { Value: 0, Worst: 0, Threshold: > 0 } && (a.Id == 202 && a.Raw >= 100 || a.Id is 173 or 233);

    public static DiskVerdict Of(DiskDetail d)
    {
        var failing = new List<DiskReason>();
        var warning = new List<DiskReason>();
        // A counter that has grown is told with its growth, and not a second time.
        bool Grew(string counter) => d.Trend?.Grown.Any(g => g.Counter == counter) == true;
        if (d.Health == "critical") failing.Add(new("windows"));
        if (d.PredictFailure == true) failing.Add(new("predict"));
        if (d.Nvme is { } n)
        {
            if (n.HasCriticalWarning) ((n.CriticalWarning & ~NvmeHeatBit) != 0 ? failing : warning).Add(new("nvmeWarning", $"0x{n.CriticalWarning:X2}"));
            // Some drives give 100 as the limit, and a new one with all its spare blocks was called failing. Their own word is the warning above.
            // Apple gives 99 and stands at 99. Below its limit is below, however high that is.
            if (n.SpareThreshold > 0 && (n.AvailableSpare < n.SpareThreshold || n.AvailableSpare == n.SpareThreshold && n.SpareThreshold < 90)) ((n.CriticalWarning & NvmeSpareBit) != 0 ? failing : warning).Add(new("spare"));
            if (n.MediaErrors > 0 && !Grew(DriveMemory.Media)) warning.Add(new("mediaErrors", n.MediaErrors));
        }
        foreach (var a in d.Smart.Where(a => a.Failing && !AboutHeat(a)))
            // 184 on SSDs is no count, but a limit that is reached there is the word of the drive.
            if (a.Prefail || Errors(d, a) > 0 || a.Id == 184) failing.Add(new("failing", a.Id, a.Name));
            // Some limits stand at half of the life. What the drive itself tells of its wear goes before them.
            else if (AboutWear(a) && d.WearPercent is (null or >= 90)) warning.Add(new("failing", a.Id, a.Name));
        foreach (var a in d.Smart.Where(a => d.WearPercent is null && UsedUp(a))) warning.Add(new("failing", a.Id, a.Name));
        foreach (var a in d.Smart.Where(a => Errors(d, a) > 0 && !Grew(a.Name))) warning.Add(new("counter", a.Name, Errors(d, a)));
        foreach (var g in d.Trend?.Grown ?? [])
            if (g.Counter != DiskDetails.AttributeName(199)) warning.Insert(0, new("grown", g.Counter, g.From, g.To, g.SinceUtc));
            // The count never goes back, so only new ones say something. A few come from switching off at a bad moment.
            else if (g.To - g.From >= 5) warning.Add(new("cable", g.To - g.From, g.SinceUtc));
        if (d.WearPercent >= 90) warning.Add(new("wear", d.WearPercent.Value));
        if (d.ReadErrorsUncorrected > 0 && !Grew(DriveMemory.Reads)) warning.Add(new("readErrors", d.ReadErrorsUncorrected.Value));
        if (d.Health == "warning") warning.Add(new("windowsWarning"));
        var unreadable = failing.Count + warning.Count > 0 ? [] : d.Smart.Where(a => Count(d, a) is null).Select(a => new DiskReason("unreadable", a.Name)).ToList();
        return new(failing.Count > 0 ? HealthLevel.Problem : warning.Count > 0 ? HealthLevel.Warning : d.Health == "healthy" && unreadable.Count == 0 ? HealthLevel.Ok : HealthLevel.NotChecked, [.. failing, .. warning, .. unreadable])
        {
            // Errors of writing are shown and not judged, but nobody promises anything beside them.
            Looked = (d.Nvme is not null || d.Smart.Count > 0 || d.ReadErrorsUncorrected is not null) && d.WriteErrorsUncorrected is not > 0,
            Settled = failing.Count == 0 && warning.Count > 0 && d.Trend is { Settled: true }
                && warning.All(r => r.Key is "mediaErrors" or "readErrors" || r.Key == "counter" && r.Args[0] is string name && name != DiskDetails.AttributeName(197) && name != DiskDetails.AttributeName(198)),
        };
    }
}
