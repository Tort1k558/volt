using System.Runtime.InteropServices;

namespace Volt.Windows.Inventory;

/// <summary>Whether BitLocker protects a drive, as the Explorer shows it; needs no administrator rights and changes nothing.</summary>
public static class DriveEncryption
{
    /// <param name="root">"C:\\"</param>
    /// <returns>True = protected (also while it is being encrypted), false = not, null = Windows does not tell.</returns>
    public static bool? Protected(string root)
    {
        IShellItem2? item = null;
        try
        {
            var id = typeof(IShellItem2).GUID;
            if (SHCreateItemFromParsingName(root, IntPtr.Zero, ref id, out item) != 0 || item is null) return null;
            if (PSGetPropertyKeyFromName(Property, out var key) != 0) return null;
            return item.GetInt32(ref key, out int state) != 0 ? null : state switch { 1 or 3 => true, 2 or 4 or 5 => false, _ => null };
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException) { return null; }
        finally { if (item is not null) Marshal.ReleaseComObject(item); }
    }

    private static readonly Lazy<bool> SystemDrive = new(() => Protected(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\") == true);
    /// <summary>After changes in the BIOS Windows may then ask for the recovery key at the next start.</summary>
    public static bool AsksForKey => Assumed ?? SystemDrive.Value;
    /// <summary>Instead of the real answer, for tests.</summary>
    [ThreadStatic] internal static bool? Assumed;

    internal const string Property = "System.Volume.BitLockerProtection";
    [StructLayout(LayoutKind.Sequential)] internal struct Key { public Guid Set; public uint Id; }

    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        // Only the last one is called; the others keep its place in the table.
        void BindToHandler(); void GetParent(); void GetDisplayName(); void GetAttributes(); void Compare();
        void GetPropertyStore(); void GetPropertyStoreWithCreateObject(); void GetPropertyStoreForKeys(); void GetPropertyDescriptionList(); void Update(); void GetProperty(); void GetClsid(); void GetFileTime();
        [PreserveSig] int GetInt32(ref Key key, out int value);
    }

    [DllImport("propsys.dll", CharSet = CharSet.Unicode)]
    internal static extern int PSGetPropertyKeyFromName(string name, out Key key);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItem2? item);
}
