using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware.Storage;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Sources;

/// <summary>
/// Asks a drive for its temperature and the like without touching its volumes. The library reads the partitions anew at every
/// update and opens every volume for that. exFAT then writes out everything it holds and lets nobody in meanwhile: a program on
/// such a drive stood still for 100 to 200 ms each time, 3 ms otherwise (measured), which is a stutter in a game.
/// </summary>
/// <remarks>The library offers no other way, so its own parts are called one by one. A test tells when a new version has renamed them.</remarks>
internal static class QuietDrive
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly MethodInfo? Smart = typeof(DiskInfoToolkit.Storage).Assembly.GetType("DiskInfoToolkit.Disk.DiskHandler")?.GetMethod("UpdateSmartInfo", Any, [typeof(DiskInfoToolkit.Storage), typeof(IntPtr)]);
    private static readonly MethodInfo? Space = typeof(StorageDevice).GetMethod("UpdateSpaceSensors", Any, []);
    private static readonly FieldInfo? Sensors = typeof(StorageDevice).GetField("_sensors", Any), Attributes = typeof(StorageDevice).GetField("_attributes", Any);
    private static readonly MethodInfo? Sensor = typeof(StorageDevice).Assembly.GetType("LibreHardwareMonitor.Hardware.Storage.StorageDeviceSensor")?.GetMethod("Update", Any, [typeof(DiskInfoToolkit.Storage)]);
    private static readonly MethodInfo? Attribute = typeof(SmartAttribute).GetProperty("Attribute", Any)?.GetSetMethod(true), Free = typeof(DiskInfoToolkit.Partition).GetProperty("AvailableFreeSpace", Any)?.GetSetMethod(true);

    public static bool Possible => Smart is not null && Space is not null && Sensors is not null && Attributes is not null && Sensor is not null && Attribute is not null && Free is not null;

    /// <returns>False when it could not be done this way.</returns>
    public static bool Update(StorageDevice drive)
    {
        if (!Possible) return false;
        var storage = drive.Storage;
        using (var handle = CreateFile(storage.PhysicalPath, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (handle.IsInvalid) return false;
            Smart!.Invoke(null, [storage, handle.DangerousGetHandle()]);
        }
        foreach (var p in storage.Partitions)
            if (p.DriveLetter is { } letter && GetDiskFreeSpaceEx(letter + @":\", IntPtr.Zero, IntPtr.Zero, out ulong free)) Free!.Invoke(p, [(ulong?)free]);
        Space!.Invoke(drive, null);
        var known = ((IEnumerable)Attributes!.GetValue(drive)!).Cast<SmartAttribute>().ToList();
        foreach (var a in storage.Smart.SmartAttributes)
            if (known.Find(k => k.Id == a.Info.ID) is { } found) Attribute!.Invoke(found, [a]);
        foreach (object s in (IEnumerable)Sensors!.GetValue(drive)!) Sensor!.Invoke(s, [storage]);
        return true;
    }

    private static readonly FieldInfo? Listener = typeof(DiskInfoToolkit.StorageManager).GetField("_HiddenWindowHwnd", Any);

    /// <summary>
    /// The library also listens for drives that come and go. When a disc is put into an optical drive it opens the drive, and when
    /// one is taken out it opens it and never closes it again; Windows then does not recognise the next disc. Volt does not use
    /// what it finds: the drives are listed anew whenever the sensors are opened. So its hidden window no longer reacts.
    /// </summary>
    public static bool StopListening()
    {
        IntPtr window = IntPtr.Zero;
        // It is made by a thread of its own soon after the first use.
        if (Listener is null || !SpinWait.SpinUntil(() => (window = (IntPtr)Listener.GetValue(null)!) != IntPtr.Zero, 3000)) return false;
        var usual = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW");
        return SetWindowLongPtr(window, -4, usual) != IntPtr.Zero; // GWLP_WNDPROC
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string folder, IntPtr freeForUser, IntPtr total, out ulong free);
}
