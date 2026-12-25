using System.Runtime.InteropServices;

namespace Volt.Windows.Sources;

/// <summary>
/// Notices that the driver of a graphics card has been restarted, as every driver update does. The library for sensors goes on with
/// what it got from the old one, and inside the library of NVIDIA that ends the whole program; no "catch" helps. So the card is
/// left alone from the moment its driver goes until it has been back for a while, and is then opened anew.
/// </summary>
/// <param name="started">Something that is different after every start of the driver; empty while it is gone.</param>
internal sealed class CardWatch(Func<string> started)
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
        var arrival = new Guid("1CA05180-A699-450A-9A0C-DE4FBE3DDD89"); // GUID_DISPLAY_DEVICE_ARRIVAL
        if (CM_Get_Device_Interface_List_Size(out uint length, ref arrival, null, 0) != 0 || length < 2) return "";
        var buffer = new char[length];
        if (CM_Get_Device_Interface_List(ref arrival, null, buffer, length, 0) != 0) return "";
        var found = new List<string>();
        foreach (string path in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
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
