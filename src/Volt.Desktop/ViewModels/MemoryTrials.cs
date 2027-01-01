namespace Volt.Desktop.ViewModels;

/// <summary>A finished memory test and what was installed then. No serial numbers: slots, sizes and the speed.</summary>
/// <param name="Rounds">How often all of the tested memory was written and read.</param>
/// <param name="Speed">MT/s; 0 = not known, as in tests of older versions.</param>
/// <param name="Slots">Slots with a module, for example "DIMM_A2".</param>
/// <param name="Share">Part of the installed memory that was tested to the end.</param>
public sealed record MemoryTrial(DateTime Utc, long Errors, double Rounds, int Speed, IReadOnlyList<string> Slots, long Bytes, bool Cut = false, double Share = 1)
{
    /// <summary>Part numbers of the modules; empty where the board does not tell them.</summary>
    public IReadOnlyList<string> Parts { get; init; } = [];
}

/// <summary>
/// One test says "errors" or "no errors". Which of the possible causes it is shows only the comparison of two: the same modules slower,
/// or fewer of them.
/// </summary>
public static class MemoryTrials
{
    /// <summary>What the newest test says together with an earlier one that found errors.</summary>
    /// <returns>"speed", "fewer" or "" and the earlier test.</returns>
    public static (string Key, MemoryTrial? Before) Conclude(IReadOnlyList<MemoryTrial> all)
    {
        var newest = all.OrderByDescending(t => t.Utc).ToList();
        if (newest is not [{ Errors: 0, Cut: false, Speed: > 0 } now, ..] || now.Slots.Count == 0) return ("", null);
        // Only the last one with errors: what was long ago may have been another PC.
        if (newest.Skip(1).FirstOrDefault(t => t.Errors > 0) is not { Speed: > 0 } bad || bad.Slots.Count == 0 || bad.Utc < now.Utc.AddDays(-30)) return ("", null);
        // A shorter test without errors is no comparison.
        if (now.Rounds < bad.Rounds * 0.95) return ("", null);
        // Modules that have been bought meanwhile say nothing about the former ones.
        var left = bad.Parts.ToList();
        if (left.Count > 0 && !now.Parts.All(left.Remove)) return ("", null);
        bool same = now.Bytes == bad.Bytes && now.Slots.Order(StringComparer.Ordinal).SequenceEqual(bad.Slots.Order(StringComparer.Ordinal));
        // The bad place may lie in the part that was in use this time.
        if (same && now.Share >= bad.Share * 0.8 && now.Speed < bad.Speed - 50) return ("speed", bad);
        // With another speed as well, two things have changed at once.
        // Windows itself takes a larger part of one module than of two.
        if (now.Slots.Count < bad.Slots.Count && now.Share >= bad.Share * 0.5 && Math.Abs(now.Speed - bad.Speed) <= 50) return ("fewer", bad);
        return ("", null);
    }

    /// <summary>Text keys of the steps after errors.</summary>
    public static IReadOnlyList<string> Steps(int modules, bool aboveRating) =>
        [aboveRating ? "mem.step.speed" : "mem.step.xmp", .. modules == 1 ? (string[])["mem.step.only"] : ["mem.step.single", "mem.step.slot"], modules == 1 ? "mem.step.replace.only" : "mem.step.replace"];
}
