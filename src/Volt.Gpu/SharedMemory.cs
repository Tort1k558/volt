using System.Runtime.InteropServices;

namespace Volt.Gpu;

/// <summary>
/// Integrated graphics have no memory of their own: what a test of video memory takes there is missing for every program. The
/// graphics driver promises about half of the memory of the PC, no matter how much of it is free.
/// </summary>
internal static class SharedMemory
{
    /// <param name="promised">What the driver would give.</param>
    /// <param name="free">Free memory of the PC, or what Windows can still promise to programs, whichever is less.</param>
    /// <returns>How much a test may take, so that a tenth of the memory, but at least 1.5 GB, stays free.</returns>
    public static long Target(long promised, double share, bool shared, long free, long total)
    {
        long wanted = (long)(promised * Math.Clamp(share, 0.1, 0.9));
        return shared && total > 0 ? Math.Max(0, Math.Min(wanted, free - Math.Max(1536L << 20, total / 10))) : wanted;
    }

    public static (long Free, long Total) Now()
    {
        var s = new Status { Length = (uint)Marshal.SizeOf<Status>() };
        return GlobalMemoryStatusEx(ref s) ? ((long)Math.Min(s.FreePhysical, s.FreeCommit), (long)s.TotalPhysical) : (0, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Status { public uint Length, Load; public ulong TotalPhysical, FreePhysical, TotalCommit, FreeCommit, TotalVirtual, FreeVirtual, FreeExtended; }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref Status status);
}
