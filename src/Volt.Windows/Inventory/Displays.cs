using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace Volt.Windows.Inventory;

public sealed record DisplayMode(int Width, int Height, int RefreshHz, int BitsPerPixel);

/// <summary>A monitor attached to the desktop: current mode and the best refresh rate the driver offers at that resolution.</summary>
public sealed record DisplayInfo(string Name, string Adapter, bool Primary, DisplayMode Current, int MaxRefreshAtCurrent, DisplayMode MaxResolution, IReadOnlyList<int> RefreshRates)
{
    /// <summary>The monitor runs noticeably below the highest refresh rate available at its current resolution.</summary>
    public bool BelowMaxRefresh => MaxRefreshAtCurrent > Current.RefreshHz + 5;
    /// <summary>How the colors travel to the monitor: "RGB", "YCbCr 4:4:4", "YCbCr 4:2:2", "YCbCr 4:2:0", or "" when Windows does not tell.</summary>
    public string Color { get; init; } = "";
    public int BitsPerChannel { get; init; }
    /// <summary>Neighbouring dots share their color, which gives letters colored edges.</summary>
    public bool ReducedColor => Color is "YCbCr 4:2:2" or "YCbCr 4:2:0";
}

/// <summary>
/// Display modes through EnumDisplayDevices / EnumDisplaySettings (no rights needed) and monitor model names from
/// WmiMonitorID (EDID). Serial numbers are never read.
/// </summary>
public static class Displays
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    private const int ENUM_CURRENT_SETTINGS = -1;
    private const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x1, DISPLAY_DEVICE_PRIMARY_DEVICE = 0x4;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint index, ref DISPLAY_DEVICE info, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE devMode);

    public static List<DisplayInfo> Read()
    {
        var list = new List<DisplayInfo>();
        var names = MonitorNames();
        var links = Links();
        int monitorIndex = 0;
        for (uint i = 0; ; i++)
        {
            var adapter = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (!EnumDisplayDevices(null, i, ref adapter, 0)) break;
            if ((adapter.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;
            var current = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            if (!EnumDisplaySettings(adapter.DeviceName, ENUM_CURRENT_SETTINGS, ref current)) continue;
            var modes = new List<DisplayMode>();
            for (int m = 0; ; m++)
            {
                var mode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
                if (!EnumDisplaySettings(adapter.DeviceName, m, ref mode)) break;
                modes.Add(new DisplayMode(mode.dmPelsWidth, mode.dmPelsHeight, mode.dmDisplayFrequency, mode.dmBitsPerPel));
            }
            var cur = new DisplayMode(current.dmPelsWidth, current.dmPelsHeight, current.dmDisplayFrequency, current.dmBitsPerPel);
            var sameRes = modes.Where(m => m.Width == cur.Width && m.Height == cur.Height).Select(m => m.RefreshHz).Where(r => r > 1).Distinct().Order().ToList();
            var maxRes = modes.OrderByDescending(m => (long)m.Width * m.Height).ThenByDescending(m => m.RefreshHz).FirstOrDefault() ?? cur;

            var monitor = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            string name = EnumDisplayDevices(adapter.DeviceName, 0, ref monitor, 0) ? monitor.DeviceString : "";
            if (monitorIndex < names.Count && (name.Length == 0 || name.StartsWith("Generic", StringComparison.OrdinalIgnoreCase) || name.Contains("PnP", StringComparison.OrdinalIgnoreCase)))
                name = names[monitorIndex];
            else if (names.Count == 1) name = names[0];
            // The order of the two lists need not be the same; this one says itself which monitor it means.
            var link = links.GetValueOrDefault(adapter.DeviceName);
            if (link?.Name is { Length: > 0 } own) name = own;
            monitorIndex++;
            list.Add(new DisplayInfo(name.Length > 0 ? name : adapter.DeviceName, adapter.DeviceString.Trim(), (adapter.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0,
                cur, sameRes.DefaultIfEmpty(cur.RefreshHz).Max(), maxRes, sameRes) { Color = link?.Color ?? "", BitsPerChannel = link?.Bits ?? 0 });
        }
        return list;
    }

    private sealed record Link(string Name, string Color, int Bits);

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out int paths, out int modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref int paths, [Out] byte[] pathArray, ref int modes, [Out] byte[] modeArray, IntPtr topology);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo([In, Out] byte[] packet);

    /// <summary>What Windows knows of each connection, by the name of the desktop it shows ("\\\\.\\DISPLAY1").</summary>
    private static Dictionary<string, Link> Links()
    {
        const int pathSize = 72, modeSize = 64, target = 20;
        var found = new Dictionary<string, Link>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GetDisplayConfigBufferSizes(2, out int paths, out int modes) != 0 || paths == 0) return found;
            byte[] all = new byte[paths * pathSize], rest = new byte[Math.Max(1, modes) * modeSize];
            if (QueryDisplayConfig(2, ref paths, all, ref modes, rest, IntPtr.Zero) != 0) return found;
            for (int i = 0; i < paths; i++)
            {
                // Every question begins with its number, its size, the graphics card and the number of the source or the monitor.
                byte[]? Ask(int kind, int size, int at)
                {
                    var packet = new byte[size];
                    BitConverter.TryWriteBytes(packet.AsSpan(0), kind);
                    BitConverter.TryWriteBytes(packet.AsSpan(4), size);
                    all.AsSpan(i * pathSize + at, 12).CopyTo(packet.AsSpan(8));
                    return DisplayConfigGetDeviceInfo(packet) == 0 ? packet : null;
                }
                static string Text(byte[]? p, int at) => p is null ? "" : Encoding.Unicode.GetString(p, at, p.Length - at).Split('\0')[0].Trim();
                string desktop = Text(Ask(1, 84, 0), 20);
                if (desktop.Length == 0 || found.ContainsKey(desktop)) continue;
                var name = Ask(2, 420, target);
                var color = Ask(9, 32, target);
                found[desktop] = new(name is null ? "" : Text(name[..164], 36), color is null ? "" : ColorOf(BitConverter.ToInt32(color, 24)), color is null ? 0 : BitConverter.ToInt32(color, 28));
            }
        }
        catch (EntryPointNotFoundException) { /* before Windows 7 */ }
        return found;
    }

    internal static string ColorOf(int encoding) => encoding switch { 0 => "RGB", 1 => "YCbCr 4:4:4", 2 => "YCbCr 4:2:2", 3 => "YCbCr 4:2:0", _ => "" };

    /// <summary>Manufacturer code and model name from EDID (WmiMonitorID); the serial number field is not read.</summary>
    private static List<string> MonitorNames()
    {
        var list = new List<string>();
        try
        {
            using var s = new ManagementObjectSearcher(@"\\.\root\wmi", "SELECT ManufacturerName, UserFriendlyName FROM WmiMonitorID WHERE Active = TRUE");
            using var c = s.Get();
            foreach (ManagementBaseObject o in c)
            {
                using (o)
                {
                    string Decode(object? v) => v is ushort[] a ? new string(a.TakeWhile(x => x != 0).Select(x => (char)x).ToArray()).Trim() : "";
                    string maker = Decode(o["ManufacturerName"]), model = Decode(o["UserFriendlyName"]);
                    list.Add($"{maker} {model}".Trim());
                }
            }
        }
        catch (Exception) { /* WMI monitor classes are missing on some systems */ }
        return list;
    }
}
