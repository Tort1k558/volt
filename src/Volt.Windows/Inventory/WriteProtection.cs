using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Inventory;

/// <param name="Letter">"E:".</param>
/// <param name="Kind">device, disk, volume or policy.</param>
public sealed record ProtectedDrive(string Letter, int Disk, string Kind);

/// <summary>
/// "The disk is write-protected": everybody is told to try the registry, diskpart and tools of the maker one after the other. Windows
/// knows which of them it is, and one of them, a worn out stick that has locked itself, wants its data copied instead of a repair.
/// Needs no administrator rights and writes nothing.
/// </summary>
public static class WriteProtection
{
    /// <param name="alsoVirtual">Trials only. Whoever attaches a virtual drive for reading has wanted it so.</param>
    public static List<ProtectedDrive> Read(bool alsoVirtual = false)
    {
        var found = new List<ProtectedDrive>();
        bool policy = Policy();
        foreach (var drive in DriveInfo.GetDrives())
        {
            // A DVD and a share of the network are read only by nature.
            if (drive.DriveType is not (DriveType.Removable or DriveType.Fixed)) continue;
            string letter = drive.Name.TrimEnd('\\');
            if (!GetVolumeInformationW(drive.Name, IntPtr.Zero, 0, out _, out _, out uint flags, IntPtr.Zero, 0) || (flags & ReadOnlyVolume) == 0) continue;
            using var volume = Open(@"\\.\" + letter);
            var number = new byte[12];
            if (volume.IsInvalid || !DeviceIoControl(volume, DeviceNumber, null, 0, number, number.Length, out _, IntPtr.Zero)) continue;
            int disk = BitConverter.ToInt32(number, 4);
            using var device = Open(@"\\.\PhysicalDrive" + disk);
            if (device.IsInvalid) continue;
            int bus = Bus(device);
            if (!alsoVirtual && bus is VirtualBus or FileBackedBus) continue;
            bool writable = DeviceIoControl(device, IsWritable, null, 0, null, 0, out _, IntPtr.Zero);
            if (!writable && Marshal.GetLastWin32Error() != WriteProtected) continue; // another reason: no guess
            var attributes = new byte[16];
            bool marked = DeviceIoControl(device, DiskAttributes, null, 0, attributes, attributes.Length, out _, IntPtr.Zero) && (BitConverter.ToUInt64(attributes, 8) & ReadOnlyDisk) != 0;
            found.Add(new(letter, disk, Judge(writable, marked, policy && bus == UsbBus)));
        }
        return found;
    }

    internal static string Judge(bool diskWritable, bool marked, bool policy) => diskWritable ? "volume" : marked ? "disk" : policy ? "policy" : "device";

    private static bool Policy()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\StorageDevicePolicies");
            return key?.GetValue("WriteProtect") is int and not 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    private static int Bus(SafeFileHandle device)
    {
        var descriptor = new byte[1024];
        return DeviceIoControl(device, QueryProperty, new byte[12], 12, descriptor, descriptor.Length, out int got, IntPtr.Zero) && got >= 32 ? BitConverter.ToInt32(descriptor, 28) : -1;
    }

    private const uint ReadOnlyVolume = 0x00080000, IsWritable = 0x00070024, DiskAttributes = 0x000700F0, DeviceNumber = 0x002D1080, QueryProperty = 0x002D1400;
    private const ulong ReadOnlyDisk = 2;
    private const int WriteProtected = 19, UsbBus = 7, VirtualBus = 14, FileBackedBus = 15;

    private static SafeFileHandle Open(string name) => CreateFileW(name, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[]? output, int outputSize, out int returned, IntPtr overlapped);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetVolumeInformationW(string root, IntPtr name, int nameSize, out uint serial, out uint longest, out uint flags, IntPtr system, int systemSize);
}
