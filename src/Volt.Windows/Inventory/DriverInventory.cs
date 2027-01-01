using System.Globalization;
using System.Management;

namespace Volt.Windows.Inventory;

/// <param name="ProblemCode">Device Manager problem code; 0 = the device works.</param>
public sealed record DriverEntry(string Device, string Class, string Provider, string Version, string Date, bool Signed, int ProblemCode)
{
    /// <summary>Code 22 = switched off by the user, which is not a fault.</summary>
    public bool Disabled => ProblemCode == 22;
    public bool HasProblem => ProblemCode != 0 && !Disabled;
    public bool NeedsAttention => HasProblem || !Signed;
    /// <summary>Hardware and compatible IDs of a device that does not work, the most exact first.</summary>
    public IReadOnlyList<string> Ids { get; init; } = [];
    public DeviceIdentity Identity { get; init; } = DeviceIdentity.None;
    /// <summary>Only to open the device in the Device Manager. It may end with a serial number, so it is never shown, copied or stored.</summary>
    public string InstanceId { get; init; } = "";
}

/// <summary>
/// Lists installed device drivers and devices that Device Manager marks as faulty. It only reports what
/// Windows already knows: it does not judge whether a driver is "outdated" and never installs anything.
/// </summary>
public static partial class DriverInventory
{
    /// <summary>"BTHENUM\Dev_A1B2C3D4E5F6": the address of a Bluetooth device, by which it can be recognised anywhere.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<=DEV_)[0-9A-F]{12}(?![0-9A-F])", System.Text.RegularExpressions.RegexOptions.IgnoreCase)] private static partial System.Text.RegularExpressions.Regex Address();
    public static string WithoutAddress(string id) => Address().Replace(id, "…");

    public static List<DriverEntry> Read()
    {
        // By the device and not by its name: of two equal devices only one may be broken.
        var problems = new Dictionary<string, DriverEntry>(StringComparer.OrdinalIgnoreCase);
        using (var searcher = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT Name, PNPClass, ConfigManagerErrorCode, DeviceID, HardwareID, CompatibleID FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0"))
        using (var collection = searcher.Get())
        {
            foreach (ManagementBaseObject item in collection)
            {
                using (item)
                {
                    string name = (item["Name"]?.ToString() ?? "").Trim();
                    int code = Convert.ToInt32(item["ConfigManagerErrorCode"] ?? 0, CultureInfo.InvariantCulture);
                    string id = item["DeviceID"]?.ToString() ?? "";
                    if (name.Length == 0) name = DeviceIdWithoutInstance(id);
                    string[] ids = [.. item["HardwareID"] as string[] ?? [], .. item["CompatibleID"] as string[] ?? []];
                    problems[id] = new(name, (item["PNPClass"]?.ToString() ?? "").Trim(), "", "", "", true, code)
                    {
                        Ids = ids, InstanceId = id, Identity = DeviceNames.Default.Value.Of(ids, id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) ? PciLink.OwnName(id) : ""),
                    };
                }
            }
        }

        var entries = new List<DriverEntry>();
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var searcher = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT DeviceID, DeviceName, DeviceClass, DriverProviderName, DriverVersion, DriverDate, IsSigned FROM Win32_PnPSignedDriver"))
        using (var collection = searcher.Get())
        {
            foreach (ManagementBaseObject item in collection)
            {
                using (item)
                {
                    string name = (item["DeviceName"]?.ToString() ?? "").Trim();
                    string version = (item["DriverVersion"]?.ToString() ?? "").Trim();
                    if (name.Length == 0 || version.Length == 0) continue;
                    string date = Volt.Core.Model.DriverDates.Day(item["DriverDate"]?.ToString() ?? "");
                    string id = item["DeviceID"]?.ToString() ?? "";
                    problems.TryGetValue(id, out var broken);
                    listed.Add(id);
                    entries.Add(new DriverEntry(name, (item["DeviceClass"]?.ToString() ?? "").Trim(), (item["DriverProviderName"]?.ToString() ?? "").Trim(),
                        version, date, item["IsSigned"] is true, broken?.ProblemCode ?? 0) { InstanceId = id, Ids = broken?.Ids ?? [], Identity = broken?.Identity ?? DeviceIdentity.None });
                }
            }
        }

        // Devices without any driver are not in the signed-driver list but matter most.
        entries.AddRange(problems.Where(p => !listed.Contains(p.Key)).Select(p => p.Value));

        return entries
            // Two unknown devices are two, even when Windows calls both the same.
            .GroupBy(e => (e.Device, e.Version, e.ProblemCode, e.ProblemCode == 0 ? "" : e.Ids.FirstOrDefault() ?? "")).Select(g => g.First())
            .OrderByDescending(e => e.HasProblem).ThenByDescending(e => !e.Signed).ThenBy(e => e.Class, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Device, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// "ROOT\\AMDTOOLS64\\0000" → "ROOT\\AMDTOOLS64": enumerator and hardware part only. The last part is an instance
    /// id that for USB devices is often the serial number, so it is never shown.
    /// </summary>
    public static string DeviceIdWithoutInstance(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return "?";
        var parts = deviceId.Split('\\');
        return WithoutAddress(parts.Length >= 2 ? $"{parts[0]}\\{parts[1]}" : parts[0]);
    }
}
