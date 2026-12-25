namespace Volt.Windows.Inventory;

internal static class FileDates
{
    /// <summary>
    /// The newest of the times of a file that is not in the future. One file saved while the clock was wrong would otherwise
    /// give its date to every folder above it, and hide that nobody has opened them for years. When all of its times lie in the
    /// future the file counts as used now: nothing is called untouched on such grounds.
    /// </summary>
    /// <returns>0 when no time is known.</returns>
    public static long Newest(long created, long written, long read, long now)
    {
        long limit = now + TimeSpan.TicksPerDay, best = 0;
        bool future = false;
        foreach (long t in new ReadOnlySpan<long>([created, written, read])) if (t > limit) future = true; else if (t > best) best = t;
        return best > 0 ? best : future ? now : 0;
    }
}
