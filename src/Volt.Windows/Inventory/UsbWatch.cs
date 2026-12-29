using System.Runtime.InteropServices;

namespace Volt.Windows.Inventory;

/// <param name="Name">What the device calls itself.</param>
/// <param name="Times">How often it went and came back within a short time.</param>
public sealed record FlappingDevice(string Name, int Times, DateTime LastUtc);

/// <summary>
/// "Windows keeps making the device disconnect sound", and nothing tells which device it is. Windows reports every coming and going to
/// whoever asks for it; nothing is polled. Kept in memory only.
/// </summary>
public sealed unsafe class UsbWatch : IDisposable
{
    internal readonly record struct Move(DateTime TimeUtc, bool Came, string Device);

    private static readonly Guid UsbDevices = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");
    /// <summary>Longer pauses are somebody who pulled the device out and needed it again.</summary>
    internal static readonly TimeSpan Short = TimeSpan.FromMinutes(1);
    /// <summary>After sleep everything comes anew.</summary>
    private static readonly TimeSpan Settling = TimeSpan.FromSeconds(60);
    internal const int Often = 3, Most = 2000;

    /// <summary>The one that runs with Volt; null when Windows refused.</summary>
    public static UsbWatch? Current { get; private set; }
    public DateTime SinceUtc { get; } = DateTime.UtcNow;

    private readonly Queue<Move> _moves = new();
    private readonly GCHandle _self;
    private readonly IntPtr _devices, _power;
    private DateTime _quietUntil;
    private bool _asleep;

    public static void Start() => Current ??= Create(UsbDevices);
    internal static UsbWatch? Create(Guid kind) { var w = new UsbWatch(kind); if (w._devices != IntPtr.Zero) return w; w.Dispose(); return null; }

    private UsbWatch(Guid kind)
    {
        _self = GCHandle.Alloc(this);
        var filter = new Filter { Size = (uint)sizeof(Filter), Class = kind };
        if (CM_Register_Notification(&filter, GCHandle.ToIntPtr(_self), &OnDevice, out _devices) != 0) _devices = IntPtr.Zero;
        var subscribe = new Subscription { Callback = (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, uint>)&OnPower, Context = GCHandle.ToIntPtr(_self) };
        const uint callback = 2;
        if (PowerRegisterSuspendResumeNotification(callback, &subscribe, out _power) != 0) _power = IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_devices != IntPtr.Zero) CM_Unregister_Notification(_devices);
        if (_power != IntPtr.Zero) PowerUnregisterSuspendResumeNotification(_power);
        _self.Free();
    }

    private void Note(bool came, string device)
    {
        var now = DateTime.UtcNow;
        lock (_moves)
        {
            if (_asleep || now < _quietUntil) return;
            _moves.Enqueue(new(now, came, device));
            while (_moves.Count > Most) _moves.Dequeue();
        }
    }

    internal List<Move> Moves() { lock (_moves) return [.. _moves]; }

    /// <summary>Devices that went and came back again and again during the last day, the worst first.</summary>
    public List<FlappingDevice> Flapping() => Judge(Moves(), DateTime.UtcNow, NameOf);

    internal static List<FlappingDevice> Judge(IEnumerable<Move> moves, DateTime now, Func<string, string> name)
    {
        var found = new List<FlappingDevice>();
        foreach (var g in moves.Where(m => now - m.TimeUtc < TimeSpan.FromDays(1)).GroupBy(m => m.Device, StringComparer.OrdinalIgnoreCase))
        {
            int times = 0;
            DateTime? gone = null, last = null;
            foreach (var m in g)
            {
                if (!m.Came) gone = m.TimeUtc;
                else if (gone is { } g0) { if (m.TimeUtc - g0 <= Short) { times++; last = m.TimeUtc; } gone = null; }
            }
            if (times >= Often) found.Add(new(name(g.Key), times, last!.Value));
        }
        return [.. found.OrderByDescending(f => f.Times)];
    }

    /// <summary>
    /// The device that has come last, within half an hour: Windows notes the time for each, also when Volt did not run yet. Null when
    /// they all came together, with the start of the PC or after sleep.
    /// </summary>
    public static (string Name, DateTime TimeUtc)? Latest() => Newest(Present().Select(d => (d, Arrived(d))).Where(d => d.Item2 is not null).Select(d => (d.d, d.Item2!.Value)).ToList(), DateTime.UtcNow) is { } n ? (NameOf(n.Device), n.TimeUtc) : null;

    internal static (string Device, DateTime TimeUtc)? Newest(IReadOnlyList<(string Device, DateTime TimeUtc)> devices, DateTime now)
    {
        if (devices.Count == 0) return null;
        var last = devices.MaxBy(d => d.TimeUtc);
        if (now - last.TimeUtc > TimeSpan.FromMinutes(30) || last.TimeUtc > now.AddMinutes(1)) return null;
        // One device may consist of a hub and what is on it; more than that at once is the whole PC.
        return devices.Count(d => last.TimeUtc - d.TimeUtc < TimeSpan.FromSeconds(20)) > 2 ? null : last;
    }

    private static List<string> Present()
    {
        const uint enumerator = 1, present = 0x100;
        if (CM_Get_Device_ID_List_SizeW(out uint size, "USB", enumerator | present) != 0 || size < 2) return [];
        var text = new char[size];
        if (CM_Get_Device_ID_ListW("USB", text, size, enumerator | present) != 0) return [];
        // "&MI_" are the parts of one device.
        return [.. new string(text).Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(d => !d.Contains("ROOT_HUB", StringComparison.OrdinalIgnoreCase) && !d.Contains("&MI_", StringComparison.OrdinalIgnoreCase))];
    }

    private static readonly Guid Dates = new("83da6326-97a6-4088-9453-a1923f573b29"), Bus = new("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), Device = new("a45c254e-df1c-4efd-8020-67d146a850e0");

    private static DateTime? Arrived(string device) => Property(device, Dates, 102) is { Length: 8 } b && BitConverter.ToInt64(b) is > 0 and var t ? DateTime.FromFileTimeUtc(t) : null;

    /// <summary>What the device says of itself comes first: Windows calls most of them "USB Composite Device". Works for devices that are gone, too.</summary>
    internal static string NameOf(string device)
    {
        foreach (var (kind, number) in new[] { (Bus, 4u), (Device, 14u), (Device, 2u) }) // reported by the bus, friendly name, description
            if (Property(device, kind, number) is { Length: > 4 } b && System.Text.Encoding.Unicode.GetString(b).Split('\0')[0].Trim() is { Length: > 1 } name) return name;
        return device.Split('\\') is { Length: > 1 } p ? p[1] : device;
    }

    private static byte[]? Property(string device, Guid kind, uint number)
    {
        const uint alsoGone = 1;
        if (CM_Locate_DevNodeW(out uint node, device, alsoGone) != 0) return null;
        var key = new Key { Kind = kind, Number = number };
        var value = new byte[1024];
        uint size = (uint)value.Length;
        return CM_Get_DevNode_PropertyW(node, &key, out _, value, ref size, 0) == 0 ? value[..(int)size] : null;
    }

    /// <summary>"\\?\USB#VID_1&amp;PID_2#serial#{class}" is the device "USB\VID_1&amp;PID_2\serial".</summary>
    internal static string DeviceOf(string link)
    {
        int from = link.StartsWith(@"\\?\", StringComparison.Ordinal) ? 4 : 0, to = link.LastIndexOf("#{", StringComparison.Ordinal);
        return (to > from ? link[from..to] : link[from..]).Replace('#', '\\');
    }

    [UnmanagedCallersOnly]
    private static uint OnDevice(IntPtr notification, IntPtr context, int action, byte* data, uint size)
    {
        // A failure in here would end the whole program.
        try
        {
            if (action is 0 or 1 && size > 24 && GCHandle.FromIntPtr(context).Target is UsbWatch w) w.Note(action == 0, DeviceOf(new string((char*)(data + 24))));
        }
        catch (Exception) { /* one event less */ }
        return 0;
    }

    [UnmanagedCallersOnly]
    private static uint OnPower(IntPtr context, uint kind, IntPtr setting)
    {
        try
        {
            if (GCHandle.FromIntPtr(context).Target is UsbWatch w)
                lock (w._moves)
                {
                    const uint suspend = 4, resumed = 7, resumedByItself = 18;
                    if (kind == suspend) w._asleep = true;
                    else if (kind is resumed or resumedByItself) { w._asleep = false; w._quietUntil = DateTime.UtcNow + Settling; }
                }
        }
        catch (Exception) { /* then a wake-up counts once */ }
        return 0;
    }

    /// <summary>CM_NOTIFY_FILTER; the union behind it is as large as the name of a device.</summary>
    [StructLayout(LayoutKind.Sequential)] private struct Filter { public uint Size, Flags, Type, Reserved; public Guid Class; private fixed byte _rest[400 - 16]; }
    [StructLayout(LayoutKind.Sequential)] private struct Subscription { public IntPtr Callback, Context; }
    [StructLayout(LayoutKind.Sequential)] private struct Key { public Guid Kind; public uint Number; }
    [DllImport("cfgmgr32.dll")] private static extern int CM_Register_Notification(Filter* filter, IntPtr context, delegate* unmanaged<IntPtr, IntPtr, int, byte*, uint, uint> callback, out IntPtr notification);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Unregister_Notification(IntPtr notification);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List_SizeW(out uint size, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] list, uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out uint node, string device, uint flags);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_DevNode_PropertyW(uint node, Key* key, out uint type, [Out] byte[] value, ref uint size, uint flags);
    [DllImport("powrprof.dll")] private static extern uint PowerRegisterSuspendResumeNotification(uint flags, Subscription* recipient, out IntPtr registration);
    [DllImport("powrprof.dll")] private static extern uint PowerUnregisterSuspendResumeNotification(IntPtr registration);
}
