using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Volt.Windows.Inventory;

/// <summary>
/// The driver of the controller a drive is connected to. Drivers of others (Intel Rapid Storage, AMD, Samsung) instead of the one in
/// Windows are a known reason for an SSD that is always busy and hardly moves any data.
/// </summary>
public static class ControllerDriver
{
    private const int ServiceProperty = 5;

    /// <summary>Name and version, for example "iaStorAC.sys 17.9.6.1019"; null for a driver of Microsoft and when Windows does not tell.</summary>
    public static string? Foreign(int disk) => Of(disk) is { } d && !d.Microsoft ? d.Name : null;

    public static (string Name, bool Microsoft)? Of(int disk)
    {
        try
        {
            string? id = null;
            using (var search = new ManagementObjectSearcher($"SELECT PNPDeviceID FROM Win32_DiskDrive WHERE Index={disk}"))
            using (var found = search.Get())
                foreach (ManagementBaseObject o in found) using (o) id = o["PNPDeviceID"] as string;
            if (id is null || CM_Locate_DevNode(out uint node, id, 0) != 0 || CM_Get_Parent(out uint parent, node, 0) != 0) return null;
            var name = new StringBuilder(256);
            int size = name.Capacity * 2;
            if (CM_Get_DevNode_Registry_Property(parent, ServiceProperty, out _, name, ref size, 0) != 0 || name.Length == 0) return null;
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}");
            string path = key?.GetValue("ImagePath") as string ?? $@"System32\drivers\{name}.sys";
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            path = path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase) ? Path.Combine(windows, path[12..]) : path.StartsWith("System32", StringComparison.OrdinalIgnoreCase) ? Path.Combine(windows, path) : path.Replace(@"\??\", "");
            var file = FileVersionInfo.GetVersionInfo(path);
            return ($"{Path.GetFileName(path)} {file.FileMajorPart}.{file.FileMinorPart}.{file.FileBuildPart}.{file.FilePrivatePart}", file.CompanyName?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) == true);
        }
        catch (Exception ex) when (ex is ManagementException or COMException or IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { return null; }
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")] private static extern int CM_Locate_DevNode(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_Registry_PropertyW")] private static extern int CM_Get_DevNode_Registry_Property(uint node, int property, out int type, StringBuilder value, ref int size, uint flags);
}
