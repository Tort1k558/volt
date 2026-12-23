using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Bench;

/// <summary>What Windows has counted on a drive since the start: bytes and requests of all programs together.</summary>
public readonly record struct DriveCount(long Bytes, uint Requests);

/// <summary>Reads the counters of the physical drive behind a folder. Needs no rights; a drive without counters gives null.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class DriveCounters : IDisposable
{
    private const uint GetDeviceNumber = 0x002D1080, DiskPerformance = 0x00070020;
    private readonly SafeFileHandle _drive;
    private DriveCounters(SafeFileHandle drive) => _drive = drive;

    public static DriveCounters? For(string folder)
    {
        try
        {
            string letter = Path.GetPathRoot(Path.GetFullPath(folder))!.TrimEnd('\\');
            using var volume = CreateFile($@"\\.\{letter}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            var number = new byte[12];
            if (volume.IsInvalid || !DeviceIoControl(volume, GetDeviceNumber, IntPtr.Zero, 0, number, number.Length, out _, IntPtr.Zero)) return null;
            var drive = CreateFile($@"\\.\PhysicalDrive{BitConverter.ToInt32(number, 4)}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (!drive.IsInvalid) { var c = new DriveCounters(drive); if (c.Read() is not null) return c; }
            drive.Dispose();
        }
        catch (Exception) { /* a network folder or something else without a drive of its own */ }
        return null;
    }

    public DriveCount? Read()
    {
        // DISK_PERFORMANCE: bytes read, bytes written, three times, then the numbers of reads and writes.
        var data = new byte[88];
        return DeviceIoControl(_drive, DiskPerformance, IntPtr.Zero, 0, data, data.Length, out int got, IntPtr.Zero) && got >= 48
            ? new(BitConverter.ToInt64(data, 0) + BitConverter.ToInt64(data, 8), unchecked(BitConverter.ToUInt32(data, 40) + BitConverter.ToUInt32(data, 44))) : null;
    }

    public void Dispose() => _drive.Dispose();

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);
}
