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
        _ => "",
    };
    /// <summary>The drive loses more than it did.</summary>
    public bool Growing => Reasons.Any(r => r.Key == "grown");
    /// <summary>Old errors that have not become more for a month. Sectors that wait (197, 198) are data that cannot be read now, and stay a warning.</summary>
    public bool Settled { get; private init; }
    /// <summary>Errors were asked for. Behind many USB adapters Windows tells only the hours, and "nothing to do" would be a promise.</summary>
    private bool Looked { get; init; }

    // Temperatures cross their limit on a hot day; that says nothing about the drive's health.
    private static bool AboutHeat(SmartAttribute a) => a.Id is 190 or 194;
    private const int NvmeHeatBit = 0x02;

    /// <summary>
    /// Counter 197 is "sectors waiting for reallocation" on hard disks. SSDs of Crucial and Micron count corrections in progress
    /// there: it goes to 1 and back to 0 several times a week on a healthy drive. Data really lost shows in 5, 187 and 198.
    /// </summary>
    internal static bool CountsCorrections(DiskDetail d) => d.MediaType == "SSD"
        && System.Text.RegularExpressions.Regex.IsMatch(d.Model, @"^(Crucial|Micron|MTFD|CT\d+\w*SSD)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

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
            if (n.SpareThreshold > 0 && n.AvailableSpare <= n.SpareThreshold) failing.Add(new("spare"));
            if (n.MediaErrors > 0 && !Grew(DriveMemory.Media)) warning.Add(new("mediaErrors", n.MediaErrors));
        }
        foreach (var a in d.Smart.Where(a => a.Failing && !AboutHeat(a))) failing.Add(new("failing", a.Id, a.Name));
        foreach (var a in d.Smart.Where(a => a.Concerning && !(a.Id == 197 && CountsCorrections(d)) && !Grew(a.Name))) warning.Add(new("counter", a.Name, a.Raw));
        foreach (var g in d.Trend?.Grown ?? [])
            if (g.Counter != DiskDetails.AttributeName(199)) warning.Insert(0, new("grown", g.Counter, g.From, g.To, g.SinceUtc));
            // The count never goes back, so only new ones say something. A few come from switching off at a bad moment.
            else if (g.To - g.From >= 5) warning.Add(new("cable", g.To - g.From, g.SinceUtc));
        if (d.WearPercent >= 90) warning.Add(new("wear", d.WearPercent.Value));
        if (d.ReadErrorsUncorrected > 0 && !Grew(DriveMemory.Reads)) warning.Add(new("readErrors", d.ReadErrorsUncorrected.Value));
        if (d.Health == "warning") warning.Add(new("windowsWarning"));
        return new(failing.Count > 0 ? HealthLevel.Problem : warning.Count > 0 ? HealthLevel.Warning : d.Health == "healthy" ? HealthLevel.Ok : HealthLevel.NotChecked, [.. failing, .. warning])
        {
            // Errors of writing are shown and not judged, but nobody promises anything beside them.
            Looked = (d.Nvme is not null || d.Smart.Count > 0 || d.ReadErrorsUncorrected is not null) && d.WriteErrorsUncorrected is not > 0,
            Settled = failing.Count == 0 && warning.Count > 0 && d.Trend is { Settled: true }
                && warning.All(r => r.Key is "mediaErrors" or "readErrors" || r.Key == "counter" && r.Args[0] is string name && name != DiskDetails.AttributeName(197) && name != DiskDetails.AttributeName(198)),
        };
    }
}
