using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Inventory;

internal static class UsbLink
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

    public static string? Read(string parent, string device)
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
        return Describe(response, hasFlags ? flags[12] : 0);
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
