using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Inventory;

/// <summary>How fast a USB device is connected, as its hub tells.</summary>
public static class UsbLink
{
    private const uint ConnectionInfo = (0x22u << 16) | (274u << 2);
    private const uint ConnectionInfoV2 = (0x22u << 16) | (279u << 2);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_ListW(ref Guid type, string device, [Out] char[] paths, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize,
        [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);

    public static string? Read(string parent, string device) => Ask(parent, device) is { } a ? Describe(a.Info, a.Flags) : null;

    /// <summary>
    /// Drives that can do USB 3 and are connected through USB 2.0: a port, a hub or a cable of the old kind. Windows knows both
    /// and mentions it only for a moment when the drive is plugged in.
    /// </summary>
    public static List<(int Number, string Model)> SlowDrives() => Drives().Where(d => d.Pace == "held").Select(d => (d.Number, d.Model)).ToList();

    /// <summary>"held": can do USB 3 and runs over USB 2.0. "old": made for USB 2.0, about 40 MB/s is all it can do. "fast": runs over USB 3. "": not known.</summary>
    internal static string PaceOf(ReadOnlySpan<byte> info, int flags, bool known) => !known || info.Length < 24 ? "" : Held(info, flags) ? "held" : (flags & 1) != 0 ? "fast"
        // A drive that names USB 2.1 or later may know more and only not show it over this cable.
        : info[23] == 2 && (flags & 2) == 0 && info[7] == 2 && info[6] == 0 ? "old" : "";

    /// <summary>All USB drives with how they are connected.</summary>
    public static List<(int Number, string Model, string Pace)> Drives()
    {
        var slow = new List<(int, string, string)>();
        try
        {
            using var search = new System.Management.ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT Index, Model, PNPDeviceID FROM Win32_DiskDrive");
            using var found = search.Get();
            foreach (var disk in found)
                using (disk)
                {
                    // The drive hangs on an interface of the device, the device on a port of a hub, and only the hub knows the speed.
                    string id = disk["PNPDeviceID"]?.ToString() ?? "";
                    for (int i = 0; i < 5 && id.Length > 0; i++)
                    {
                        string parent = PciLink.ParentDeviceId(id);
                        if (id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) && Ask(parent, id) is { } a)
                        {
                            slow.Add((Convert.ToInt32(disk["Index"], System.Globalization.CultureInfo.InvariantCulture), (disk["Model"]?.ToString() ?? "USB").Replace(" USB Device", "").Trim(), PaceOf(a.Info, a.Flags, a.Known)));
                            break;
                        }
                        id = parent;
                    }
                }
        }
        catch (System.Management.ManagementException) { /* nothing to say then */ }
        return slow;
    }

    /// <summary>Works at High Speed (USB 2.0) and says of itself that it can do SuperSpeed.</summary>
    internal static bool Held(ReadOnlySpan<byte> info, int flags) => info.Length > 23 && info[23] == 2 && (flags & 2) != 0 && (flags & 1) == 0;

    private static (byte[] Info, int Flags, bool Known)? Ask(string parent, string device)
    {
        if (!parent.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) || PciLink.Address(device) is not uint port ||
            port is 0 or > 255) return null;
        Guid hub = new("f18a0e88-c30c-11d0-8815-00a0c906bed8");
        var paths = new char[2048];
        if (CM_Get_Device_Interface_ListW(ref hub, parent, paths, (uint)paths.Length, 0) != 0) return null;
        int n = Array.IndexOf(paths, '\0');
        if (n < 1) return null;
        using var handle = CreateFile(new string(paths, 0, n), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;

        var request = new byte[35];
        BitConverter.GetBytes(port).CopyTo(request, 0);
        var response = new byte[1024];
        if (!DeviceIoControl(handle, ConnectionInfo, request, request.Length, response, response.Length, out int count, IntPtr.Zero)
            || count < 35 || BitConverter.ToUInt32(response, 31) != 1) return null;
        var v2 = new byte[16];
        BitConverter.GetBytes(port).CopyTo(v2, 0);
        v2[4] = 16;
        v2[8] = 4; // USB 3.x protocol; the flags distinguish SuperSpeed from High Speed.
        var flags = new byte[16];
        bool hasFlags = DeviceIoControl(handle, ConnectionInfoV2, v2, v2.Length, flags, flags.Length,
            out int size, IntPtr.Zero) && size >= 16;
        return (response, hasFlags ? flags[12] : 0, hasFlags);
    }

    internal static string? Describe(ReadOnlySpan<byte> info, int flags)
    {
        // Packed USB_NODE_CONNECTION_INFORMATION_EX, with the descriptor following ConnectionIndex.
        if (info.Length < 35 || info[4] != 18 || info[5] != 1) return null;
        string? speed = (flags & 4) != 0 ? "SuperSpeed+" : (flags & 1) != 0 ? "SuperSpeed" :
            info[23] switch { 0 => "Low Speed", 1 => "Full Speed", 2 => "High Speed", 3 => "SuperSpeed", _ => null };
        if (speed == null) return null;
        return $"USB {info[7]:X}.{info[6]:X2} · {speed}";
    }
}
