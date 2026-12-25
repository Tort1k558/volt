using System.Runtime.InteropServices;

namespace Volt.Windows.Sources;

/// <summary>
/// Notices that a device has been started anew behind the back of the library for sensors, which goes on with what it got from the
/// old one. Inside the library of NVIDIA that ends the whole program after a driver update, and no "catch" helps; a battery whose
/// tag has changed shows its old charge for ever. So the device is left alone until it has been back for a while, and is then opened anew.
/// </summary>
/// <param name="started">Something that is different after every start; empty while it is gone.</param>
internal sealed class RestartWatch(Func<string> started)
{
    internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(5), Longest = TimeSpan.FromMinutes(1);

    public enum Advice { Ask, Leave, OpenAnew }

    private string? _known, _back;
    private bool _away;
    private TimeSpan _since, _wait = Settle;

    public Advice Look(TimeSpan now)
    {
        string s = started();
        _known ??= s;
        if (_known.Length == 0) return Advice.Ask; // it cannot be told here
        if (!_away && s == _known) return Advice.Ask;
        _away = true;
        if (s.Length == 0) _back = null;
        else if (s != _back) (_back, _since) = (s, now);
        else if (now - _since >= _wait) { (_known, _back, _away) = (s, null, false); return Advice.OpenAnew; }
        return Advice.Leave;
    }

    /// <summary>What was found after opening. Nothing: the new driver is not ready, so there is another attempt later.</summary>
    public void Opened(bool found)
    {
        _away = !found;
        _wait = found ? Settle : TimeSpan.FromTicks(Math.Min(Longest.Ticks, _wait.Ticks * 2));
    }

    // ---- the number Windows gives an adapter ----
    /// <summary>The LUIDs of the display adapters whose device path contains this. Windows gives a new one at every start of the driver.</summary>
    public static string Luids(string device)
    {
        var found = new List<string>();
        foreach (string path in Devices(new("1CA05180-A699-450A-9A0C-DE4FBE3DDD89"))) // GUID_DISPLAY_DEVICE_ARRIVAL
        {
            if (!path.Contains(device, StringComparison.OrdinalIgnoreCase)) continue;
            var open = new OpenAdapter { Name = path };
            if (D3DKMTOpenAdapterFromDeviceName(ref open) != 0) continue;
            found.Add($"{open.High:X}:{open.Low:X}");
            uint handle = open.Handle;
            D3DKMTCloseAdapter(ref handle);
        }
        return string.Join(' ', found.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The tags of the batteries. Windows gives a battery a new one whenever something about it has changed, not only when it was
    /// exchanged, and answers no question with the old one.
    /// </summary>
    public static string BatteryTags()
    {
        var found = new List<string>();
        foreach (string path in Devices(new("72631E54-78A4-11D0-BCF7-00AA00B7B32A"))) // GUID_DEVICE_BATTERY
        {
            using var battery = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            uint wait = 0;
            if (!battery.IsInvalid && DeviceIoControl(battery, 0x294040, ref wait, 4, out uint tag, 4, out _, IntPtr.Zero) && tag != 0) found.Add(tag.ToString("X")); // IOCTL_BATTERY_QUERY_TAG
        }
        return string.Join(' ', found);
    }

    private static string[] Devices(Guid kind)
    {
        if (CM_Get_Device_Interface_List_Size(out uint length, ref kind, null, 0) != 0 || length < 2) return [];
        var buffer = new char[length];
        return CM_Get_Device_Interface_List(ref kind, null, buffer, length, 0) != 0 ? [] : new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle device, uint code, ref uint input, uint inputSize, out uint output, uint outputSize, out uint returned, IntPtr overlapped);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenAdapter { [MarshalAs(UnmanagedType.LPWStr)] public string Name; public uint Handle; public uint Low; public int High; }

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List_Size(out uint length, ref Guid kind, string? device, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List(ref Guid kind, string? device, [Out] char[] buffer, uint length, uint flags);
    [DllImport("gdi32.dll")]
    private static extern int D3DKMTOpenAdapterFromDeviceName(ref OpenAdapter open);
    [DllImport("gdi32.dll")]
    private static extern int D3DKMTCloseAdapter(ref uint handle);
}
