using System.Runtime.InteropServices;

namespace Volt.Windows.Space;

/// <summary>
/// Room Windows keeps for its updates. It counts as used, but no file lies there, so a sum of all files never reaches what
/// Windows calls used. Needs no administrator rights.
/// </summary>
public static class ReservedSpace
{
    /// <returns>Bytes; 0 when nothing is reserved or Windows does not tell (before 1903, network drives).</returns>
    public static long Of(string root)
    {
        try { return GetDiskSpaceInformation(root, out var s) >= 0 ? (long)(s.StorageReserve * s.SectorsPerUnit * s.BytesPerSector) : 0; }
        catch (EntryPointNotFoundException) { return 0; }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Information
    {
        public ulong Total, Available, PoolUnavailable, CallerTotal, CallerAvailable, CallerPoolUnavailable, Used, Reserved, StorageReserve, AvailableCommitted, PoolAvailable;
        public uint SectorsPerUnit, BytesPerSector;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetDiskSpaceInformationW", CharSet = CharSet.Unicode)]
    internal static extern int GetDiskSpaceInformation(string root, out Information information);
}
