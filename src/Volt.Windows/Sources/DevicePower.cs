using System.Runtime.InteropServices;

namespace Volt.Windows.Sources;

/// <summary>Whether Windows has switched a graphics card off. Asks Windows and not the card, so it does not wake it.</summary>
internal static class DevicePower
{
    private const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";

    /// <param name="vendor">PCI number of the maker, for example "10DE".</param>
    /// <returns>Power state 0 (works) to 3 (off); null when there is no such card or Windows does not tell.</returns>
    public static int? OfGraphics(string vendor)
    {
        const uint byClass = 0x200, present = 0x100;
        if (CM_Get_Device_ID_List_Size(out uint length, DisplayClass, byClass | present) != 0 || length < 2) return null;
        var names = new char[length];
        if (CM_Get_Device_ID_List(DisplayClass, names, length, byClass | present) != 0) return null;
        int? best = null;
        foreach (string id in new string(names).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!id.Contains("VEN_" + vendor, StringComparison.OrdinalIgnoreCase) || CM_Locate_DevNode(out uint node, id, 0) != 0) continue;
            var key = new Key { Set = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 32 }; // DEVPKEY_Device_PowerData
            var data = new byte[128];
            uint size = (uint)data.Length;
            if (CM_Get_DevNode_Property(node, ref key, out _, data, ref size, 0) != 0 || size < 8) continue;
            // CM_POWER_DATA: size, then the most recent state (1 = D0 ... 4 = D3). Two cards of one maker: the one that is awake counts.
            if (BitConverter.ToInt32(data, 4) is >= 1 and <= 4 and var state) best = Math.Min(best ?? 3, state - 1);
        }
        return best;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Key { public Guid Set; public uint Id; }
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_List_SizeW", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List_Size(out uint length, string filter, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_ListW", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List(string filter, [Out] char[] buffer, uint length, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNode(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_Property(uint node, ref Key key, out uint type, [Out] byte[] data, ref uint size, uint flags);
}
