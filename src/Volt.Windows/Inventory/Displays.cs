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
            monitorIndex++;
            list.Add(new DisplayInfo(name.Length > 0 ? name : adapter.DeviceName, adapter.DeviceString.Trim(), (adapter.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0,
                cur, sameRes.DefaultIfEmpty(cur.RefreshHz).Max(), maxRes, sameRes));
        }
        return list;
    }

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
