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
}

/// <summary>
/// Lists installed device drivers and devices that Device Manager marks as faulty. It only reports what
/// Windows already knows: it does not judge whether a driver is "outdated" and never installs anything.
/// </summary>
public static class DriverInventory
{
    public static List<DriverEntry> Read()
    {
        var problems = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var problemNames = new List<(string Name, string Class, int Code)>();
        using (var searcher = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT Name, PNPClass, ConfigManagerErrorCode, DeviceID FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0"))
        using (var collection = searcher.Get())
        {
            foreach (ManagementBaseObject item in collection)
            {
                using (item)
                {
                    string name = (item["Name"]?.ToString() ?? "").Trim();
                    int code = Convert.ToInt32(item["ConfigManagerErrorCode"] ?? 0, CultureInfo.InvariantCulture);
                    if (name.Length == 0) name = DeviceIdWithoutInstance(item["DeviceID"]?.ToString());
                    problems[name] = code;
                    problemNames.Add((name, (item["PNPClass"]?.ToString() ?? "").Trim(), code));
                }
            }
        }

        var entries = new List<DriverEntry>();
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var searcher = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT DeviceName, DeviceClass, DriverProviderName, DriverVersion, DriverDate, IsSigned FROM Win32_PnPSignedDriver"))
        using (var collection = searcher.Get())
        {
            foreach (ManagementBaseObject item in collection)
            {
                using (item)
                {
                    string name = (item["DeviceName"]?.ToString() ?? "").Trim();
                    string version = (item["DriverVersion"]?.ToString() ?? "").Trim();
                    if (name.Length == 0 || version.Length == 0) continue;
                    string date = "";
                    try
                    {
                        string raw = item["DriverDate"]?.ToString() ?? "";
                        if (raw.Length >= 8) date = ManagementDateTimeConverter.ToDateTime(raw).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    }
                    catch (Exception)
                    {
                        // unknown date
                    }
                    problems.TryGetValue(name, out int code);
                    listed.Add(name);
                    entries.Add(new DriverEntry(name, (item["DeviceClass"]?.ToString() ?? "").Trim(), (item["DriverProviderName"]?.ToString() ?? "").Trim(),
                        version, date, item["IsSigned"] is true, code));
                }
            }
        }

        // Devices without any driver are not in the signed-driver list but matter most.
        foreach (var (name, cls, code) in problemNames)
            if (!listed.Contains(name)) entries.Add(new DriverEntry(name, cls, "", "", "", true, code));

        return entries
            .GroupBy(e => (e.Device, e.Version, e.ProblemCode)).Select(g => g.First())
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
        return parts.Length >= 2 ? $"{parts[0]}\\{parts[1]}" : parts[0];
    }
}
