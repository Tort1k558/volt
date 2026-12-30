using System.Runtime.InteropServices;
using System.Text;
using Volt.Windows.Crashes;

namespace Volt.Windows.Inventory;

/// <summary>Finds what people know a PCI Express connection by. "Root Port #13" tells nobody that the Wi-Fi card hangs on it.</summary>
public static class PciDevices
{
    /// <summary>Names of the devices at the end of this connection; empty when it cannot be told for sure which one is meant.</summary>
    public static IReadOnlyList<string> Behind(PciPlace place)
    {
        try
        {
            string number = $"VEN_{place.Vendor:X4}&DEV_{place.Device:X4}";
            var same = new List<uint>();
            foreach (string id in Present())
                if (id.Contains(number, StringComparison.OrdinalIgnoreCase) && CM_Locate_DevNode(out uint node, id, 0) == 0) same.Add(node);
            // Several ports of one chipset may bear the same number; then the place on the bus decides.
            if (same.Count > 1) same = [.. same.Where(n => Number(n, BusNumber) == (uint)place.Bus && Number(n, Address) == ((uint)place.Slot << 16 | (uint)place.Function))];
            if (same.Count != 1) return [];
            var ends = new List<uint>();
            Ends(same[0], ends, 0);
            // Empty ports, and the sound of a graphics card, only distract from the device that is meant.
            var real = ends.Where(n => Property(n, ClassGuid) is { Length: 16 } b && new Guid(b) != SystemDevices).ToList();
            if (real.Count > 0) ends = real;
            return [.. ends.Select(NameOf).Where(n => n.Length > 0).Distinct().Take(3)];
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return []; }
    }

    private static string[] Present()
    {
        const uint enumerator = 1, present = 0x100;
        if (CM_Get_Device_ID_List_Size(out uint length, "PCI", enumerator | present) != 0 || length < 2) return [];
        var names = new char[length];
        return CM_Get_Device_ID_List("PCI", names, length, enumerator | present) != 0 ? [] : new string(names).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Graphics cards contain a switch of their own, so the end may be several steps away.</summary>
    private static void Ends(uint node, List<uint> ends, int depth)
    {
        int before = ends.Count;
        if (depth < 8 && CM_Get_Child(out uint child, node, 0) == 0)
            do
            {
                var id = new char[512];
                if (CM_Get_Device_ID(child, id, id.Length, 0) == 0 && new string(id).StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)) Ends(child, ends, depth + 1);
            }
            while (CM_Get_Sibling(out child, child, 0) == 0);
        if (ends.Count == before) ends.Add(node);
    }

    /// <summary>Bridges, ports and other parts of the board.</summary>
    private static readonly Guid SystemDevices = new("4d36e97d-e325-11ce-bfc1-08002be10318");
    private const uint Description = 2, ClassGuid = 10, FriendlyName = 14, BusNumber = 23, Address = 30;

    private static string NameOf(uint node)
    {
        foreach (uint property in new[] { FriendlyName, Description })
            if (Property(node, property) is { Length: > 2 } b && Encoding.Unicode.GetString(b).Split('\0')[0].Trim() is { Length: > 1 } name) return name;
        return "";
    }

    private static uint? Number(uint node, uint property) => Property(node, property) is { Length: 4 } b ? BitConverter.ToUInt32(b) : null;

    private static byte[]? Property(uint node, uint number)
    {
        var key = new Key { Set = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = number };
        var value = new byte[1024];
        uint size = (uint)value.Length;
        return CM_Get_DevNode_Property(node, ref key, out _, value, ref size, 0) == 0 ? value[..(int)size] : null;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Key { public Guid Set; public uint Id; }
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_List_SizeW", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List_Size(out uint length, string filter, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_ListW", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List(string filter, [Out] char[] buffer, uint length, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNode(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID(uint node, [Out] char[] buffer, int length, uint flags);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Child(out uint child, uint node, uint flags);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Sibling(out uint sibling, uint node, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_Property(uint node, ref Key key, out uint type, [Out] byte[] data, ref uint size, uint flags);
}
