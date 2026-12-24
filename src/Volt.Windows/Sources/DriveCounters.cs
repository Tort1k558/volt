using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Sources;

/// <summary>What Windows has counted for one drive since it started. Times in units of 100 ns.</summary>
internal readonly record struct DriveCount(long BytesRead, long BytesWritten, long ReadTime, long WriteTime, long IdleTime, uint Reads, uint Writes, long At);

/// <summary>Speed and load of a drive between two looks at the counters.</summary>
/// <param name="ReadPercent">Share of the time with reads on their way; can exceed 100 when many wait, and is cut there.</param>
internal readonly record struct DriveSpeed(double ReadPercent, double WritePercent, double BusyPercent, double ReadBytes, double WriteBytes)
{
    public static DriveSpeed? Between(DriveCount a, DriveCount b)
    {
        double span = b.At - a.At;
        if (span <= 0 || b.BytesRead < a.BytesRead || b.BytesWritten < a.BytesWritten) return null; // counted anew, for example after sleep
        double Share(long from, long to) => Math.Clamp(100 * (to - from) / span, 0, 100);
        return new(Share(a.ReadTime, b.ReadTime), Share(a.WriteTime, b.WriteTime), 100 - Share(a.IdleTime, b.IdleTime), (b.BytesRead - a.BytesRead) / span * 1e7, (b.BytesWritten - a.BytesWritten) / span * 1e7);
    }
}

/// <summary>Reads the counters Windows keeps for a drive. That asks Windows and not the drive, needs no rights and wakes nothing.</summary>
internal sealed class DriveCounters(int number) : IDisposable
{
    private SafeFileHandle? _handle;

    public unsafe DriveCount? Read()
    {
        _handle ??= CreateFile($@"\\.\PhysicalDrive{number}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (_handle.IsInvalid) return null;
        byte* b = stackalloc byte[128];
        if (!DeviceIoControl(_handle, 0x00070020, null, 0, b, 128, out uint size, IntPtr.Zero) || size < 72) return null;
        long* l = (long*)b;
        uint* u = (uint*)(b + 40);
        return new(l[0], l[1], l[2], l[3], l[4], u[0], u[1], l[7]);
    }

    public void Dispose() => _handle?.Dispose();

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool DeviceIoControl(SafeFileHandle device, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint returned, IntPtr overlapped);
}

/// <summary>
/// When a drive may be asked for its temperature and the like. Every question costs about 80 requests, 35 ms on a hard disk
/// (measured), and one that is asked all the time never goes to sleep. A hard disk nobody uses is therefore left alone.
/// </summary>
internal sealed class DriveRhythm(bool rotating)
{
    public static readonly TimeSpan Flash = TimeSpan.FromSeconds(10), Disk = TimeSpan.FromSeconds(60);
    /// <summary>An idle drive cools down: after this long its last temperature says nothing any more.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);

    private TimeSpan? _asked;
    private (uint, uint) _used;

    /// <param name="now">Any steady time.</param>
    /// <param name="count">Null when Windows does not count for this drive; then only the time decides.</param>
    public bool Due(TimeSpan now, DriveCount? count)
    {
        var used = count is { } c ? (c.Reads, c.Writes) : _used;
        if (_asked is { } before && (now - before < (rotating ? Disk : Flash) || rotating && count is not null && used == _used)) return false;
        (_asked, _used) = (now, used);
        return true;
    }

    public bool Outdated(TimeSpan now) => _asked is not { } before || now - before > Fresh;
}
