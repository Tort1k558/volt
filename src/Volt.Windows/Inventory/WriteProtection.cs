using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Inventory;

/// <param name="Letter">"E:".</param>
/// <param name="Kind">device, disk, volume or policy; none for a stick, a card or a USB drive that can be written to.</param>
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
            using var volume = Open(@"\\.\" + letter);
            var number = new byte[12];
            // The flag "read only" of the file system is noted when the drive is mounted and can stay wrong afterwards; this answer is fresh.
            if (volume.IsInvalid || Writable(volume) is not { } open || !DeviceIoControl(volume, DeviceNumber, null, 0, number, number.Length, out _, IntPtr.Zero)) continue;
            int disk = BitConverter.ToInt32(number, 4);
            using var device = Open(@"\\.\PhysicalDrive" + disk);
            if (device.IsInvalid) continue;
            int bus = Bus(device);
            if (!alsoVirtual && bus is VirtualBus or FileBackedBus) continue;
            if (open)
            {
                // Said only of what people carry around: nobody wonders whether the system drive can be written to.
                if (bus is UsbBus or SdBus or MmcBus) found.Add(new(letter, disk, "none"));
                continue;
            }
            if (Writable(device) is not { } writable) continue;
            var attributes = new byte[16];
            bool marked = DeviceIoControl(device, DiskAttributes, null, 0, attributes, attributes.Length, out _, IntPtr.Zero) && (BitConverter.ToUInt64(attributes, 8) & ReadOnlyDisk) != 0;
            found.Add(new(letter, disk, Judge(writable, marked, policy && bus == UsbBus)));
        }
        return found;
    }

    /// <summary>Null when there is another reason, for example no card in the reader: no guess.</summary>
    private static bool? Writable(SafeFileHandle device) =>
        DeviceIoControl(device, IsWritable, null, 0, null, 0, out _, IntPtr.Zero) ? true : Marshal.GetLastWin32Error() == WriteProtected ? false : null;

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

    private const uint IsWritable = 0x00070024, DiskAttributes = 0x000700F0, DeviceNumber = 0x002D1080, QueryProperty = 0x002D1400;
    private const ulong ReadOnlyDisk = 2;
    private const int WriteProtected = 19, UsbBus = 7, SdBus = 12, MmcBus = 13, VirtualBus = 14, FileBackedBus = 15;

    private static SafeFileHandle Open(string name) => CreateFileW(name, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[]? output, int outputSize, out int returned, IntPtr overlapped);
}
