namespace Volt.Windows.Space;

/// <summary>
/// Notices when the system drive is running full while the PC is in use. Only the way down counts: who lives with a nearly
/// full drive knows it, and Home says so anyway.
/// </summary>
public sealed class SpaceWatch
{
    /// <summary>Below this Windows and programs begin to fail at saving, updating and enlarging the page file.</summary>
    public static long Least(long total) => Math.Min(8L << 30, total / 10);

    /// <summary>Null before the first look.</summary>
    private bool? _above;

    /// <summary>One look; true when the free space has just fallen below the limit. Ready again after half as much more is free.</summary>
    public bool Look(long free, long total)
    {
        long least = Least(total);
        _above ??= free >= least;
        if (free >= least + least / 2) { _above = true; return false; }
        if (free >= least || _above == false) return false;
        _above = false;
        return true;
    }

    /// <summary>
    /// A page file larger than the memory itself has grown because programs asked for more than the PC has. It lies on the
    /// system drive by default and becomes smaller again when they are closed.
    /// </summary>
    public static bool PageFileHasGrown(double pageFileMB, double ramMB) => ramMB > 0 && pageFileMB >= ramMB;
}
