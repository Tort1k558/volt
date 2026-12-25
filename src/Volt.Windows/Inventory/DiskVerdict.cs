namespace Volt.Windows.Inventory;

/// <param name="Key">Text key behind "disk.problem.".</param>
public sealed record DiskReason(string Key, params object[] Args);

/// <summary>
/// The one judgement of a drive for the whole program. "Problem" means the drive may fail at any time; "Warning" means it
/// has already lost or repaired data, or is nearly worn out.
/// </summary>
public sealed record DiskVerdict(HealthLevel Level, IReadOnlyList<DiskReason> Reasons)
{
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
        if (d.Health == "critical") failing.Add(new("windows"));
        if (d.PredictFailure == true) failing.Add(new("predict"));
        if (d.Nvme is { } n)
        {
            if (n.HasCriticalWarning) ((n.CriticalWarning & ~NvmeHeatBit) != 0 ? failing : warning).Add(new("nvmeWarning", $"0x{n.CriticalWarning:X2}"));
            if (n.SpareThreshold > 0 && n.AvailableSpare <= n.SpareThreshold) failing.Add(new("spare"));
            if (n.MediaErrors > 0) warning.Add(new("mediaErrors", n.MediaErrors));
        }
        foreach (var a in d.Smart.Where(a => a.Failing && !AboutHeat(a))) failing.Add(new("failing", a.Id, a.Name));
        foreach (var a in d.Smart.Where(a => a.Concerning && !(a.Id == 197 && CountsCorrections(d)))) warning.Add(new("counter", a.Name, a.Raw));
        if (d.WearPercent >= 90) warning.Add(new("wear", d.WearPercent.Value));
        if (d.ReadErrorsUncorrected > 0) warning.Add(new("readErrors", d.ReadErrorsUncorrected.Value));
        if (d.Health == "warning") warning.Add(new("windowsWarning"));
        return new(failing.Count > 0 ? HealthLevel.Problem : warning.Count > 0 ? HealthLevel.Warning : d.Health == "healthy" ? HealthLevel.Ok : HealthLevel.NotChecked, [.. failing, .. warning]);
    }
}
