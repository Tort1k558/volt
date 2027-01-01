using System.Runtime.InteropServices;

namespace Volt.Windows.Inventory;

/// <summary>PCI Express link of a device: generation and lane count, current and maximum.</summary>
/// <param name="BehindInternalSwitch">
/// The device sits behind a PCIe switch of the same vendor inside the card (AMD Navi and others). Its own link is
/// then the internal one and says nothing about the slot; the slot link is not exposed by Windows.
/// </param>
public sealed record PciLinkInfo(int CurrentSpeed, int MaxSpeed, int CurrentWidth, int MaxWidth, bool BehindInternalSwitch = false)
{
    public static string Generation(int speed) => speed switch { 1 => "PCIe 1.x", 2 => "PCIe 2.0", 3 => "PCIe 3.0", 4 => "PCIe 4.0", 5 => "PCIe 5.0", 6 => "PCIe 6.0", _ => "?" };
}

/// <summary>Reads PCIe link properties through the configuration manager (no administrator rights needed).</summary>
public static class PciLink
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    // DEVPKEY_PciDevice_* from devpkey.h
    private static readonly Guid PciDeviceGuid = new("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62");
    private const uint CurrentLinkSpeed = 9, CurrentLinkWidth = 10, MaxLinkSpeed = 11, MaxLinkWidth = 12;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint devInst, char[] buffer, int length, uint flags);

    internal static uint? Address(string id)
    {
        if (CM_Locate_DevNodeW(out uint node, id, 0) != 0) return null;
        var key = new DEVPROPKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 30 };
        uint size = 4;
        return CM_Get_DevNode_PropertyW(node, ref key, out _, out uint address, ref size, 0) == 0 ? address : null;
    }

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW", CharSet = CharSet.Unicode)]
    private static extern int ReadText(uint devInst, ref DEVPROPKEY key, out uint type, [Out] char[] buffer, ref uint size, uint flags);

    /// <summary>What a device calls itself on its bus (DEVPKEY_Device_BusReportedDeviceDesc): known even without a driver.</summary>
    internal static string OwnName(string id)
    {
        if (CM_Locate_DevNodeW(out uint node, id, 0) != 0) return "";
        var key = new DEVPROPKEY { fmtid = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), pid = 4 };
        var text = new char[256];
        uint size = 512;
        return ReadText(node, ref key, out _, text, ref size, 0) == 0 ? new string(text, 0, (int)Math.Min(size / 2, 256)).TrimEnd('\0').Trim() : "";
    }

    internal static string ParentDeviceId(string id) =>
        CM_Locate_DevNodeW(out uint node, id, 0) == 0 && CM_Get_Parent(out uint parent, node, 0) == 0
            ? DeviceId(parent) : "";

    private static string DeviceId(uint devInst)
    {
        var buffer = new char[512];
        return CM_Get_Device_IDW(devInst, buffer, buffer.Length, 0) == 0 ? new string(buffer).TrimEnd('\0') : "";
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DEVPROPKEY key, out uint type, out uint buffer, ref uint size, uint flags);

    /// <summary>
    /// Returns the effective link of a device by its PnP instance id (for example Win32_VideoController.PNPDeviceID).
    /// Some GPUs (AMD Navi, for example) contain an internal PCIe switch whose links always report the maximum,
    /// so the parent bridges are walked up to the root port and the narrowest/slowest link on the path is returned.
    /// </summary>
    public static PciLinkInfo? Read(string pnpDeviceId)
    {
        if (string.IsNullOrWhiteSpace(pnpDeviceId) || !pnpDeviceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) return null;
        if (CM_Locate_DevNodeW(out uint dev, pnpDeviceId, 0) != 0) return null;
        string vendor = pnpDeviceId.Length >= 12 ? pnpDeviceId[..12] : pnpDeviceId; // "PCI\VEN_1002"
        bool internalSwitch = CM_Get_Parent(out uint firstParent, dev, 0) == 0
            && DeviceId(firstParent).StartsWith(vendor, StringComparison.OrdinalIgnoreCase);
        PciLinkInfo? result = null;
        for (int depth = 0; depth < 6; depth++)
        {
            var link = ReadNode(dev);
            if (link is null) break;
            result = result is null ? link : new PciLinkInfo(
                Math.Min(result.CurrentSpeed, link.CurrentSpeed), Math.Min(result.MaxSpeed, link.MaxSpeed),
                Math.Min(result.CurrentWidth, link.CurrentWidth), Math.Min(result.MaxWidth, link.MaxWidth));
            if (CM_Get_Parent(out uint parent, dev, 0) != 0) break;
            dev = parent;
        }
        return result is null ? null : result with { BehindInternalSwitch = internalSwitch };
    }

    /// <summary>
    /// The link of an NVMe drive itself: what it could do and what it does. The slower end decides, so the maximum of the slot
    /// is not taken into account here.
    /// </summary>
    /// <param name="diskId">Win32_DiskDrive.PNPDeviceID; the drive hangs on its own controller.</param>
    public static PciLinkInfo? OfDrive(string diskId)
    {
        string id = diskId;
        for (int i = 0; i < 4 && id.Length > 0 && !id.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase); i++) id = ParentDeviceId(id);
        return id.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) && CM_Locate_DevNodeW(out uint dev, id, 0) == 0 ? ReadNode(dev) : null;
    }

    private static PciLinkInfo? ReadNode(uint dev)
    {
        int? Get(uint pid)
        {
            var key = new DEVPROPKEY { fmtid = PciDeviceGuid, pid = pid };
            uint size = 4;
            return CM_Get_DevNode_PropertyW(dev, ref key, out _, out uint value, ref size, 0) == 0 ? (int)value : null;
        }
        int? cs = Get(CurrentLinkSpeed), ms = Get(MaxLinkSpeed), cw = Get(CurrentLinkWidth), mw = Get(MaxLinkWidth);
        if (cs is null || ms is null || cw is null || mw is null || cw == 0) return null;
        return new PciLinkInfo(cs.Value, ms.Value, cw.Value, mw.Value);
    }
}
