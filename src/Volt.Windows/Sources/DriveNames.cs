using System.Globalization;
using System.Management;

namespace Volt.Windows.Sources;

/// <summary>
/// The sensor library (0.9.6) can call several different drives by the name of one of them, so that the temperatures of three drives
/// all seemed to be those of the same model. The numbers of the drives are right, and Windows knows the name of each number.
/// </summary>
internal static class DriveNames
{
    /// <summary>Names to use instead of those of the library. Windows is only asked when a name occurs more than once.</summary>
    public static Dictionary<int, string> Corrected(IReadOnlyList<(int Number, string Name)> drives, Func<IReadOnlyDictionary<int, string>> windows)
    {
        var better = new Dictionary<int, string>();
        var known = drives.Where(d => d.Number >= 0).ToList();
        // The same number twice means that the numbers cannot be trusted either.
        if (known.Select(d => d.Number).Distinct().Count() != known.Count) return better;
        var doubled = known.GroupBy(d => d.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).SelectMany(g => g).ToList();
        if (doubled.Count == 0) return better;
        var names = windows();
        foreach (var (number, name) in doubled)
            if (names.TryGetValue(number, out string? real) && real.Trim().Length > 0 && !real.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) better[number] = real.Trim();
        return better;
    }

    /// <summary>Models by number of the drive, the same names the health of drives goes by.</summary>
    public static Dictionary<int, string> OfWindows()
    {
        var names = new Dictionary<int, string>();
        try
        {
            using var search = new ManagementObjectSearcher(@"\\.\root\Microsoft\Windows\Storage", "SELECT DeviceId, FriendlyName FROM MSFT_PhysicalDisk");
            using var found = search.Get();
            foreach (ManagementBaseObject o in found)
                using (o) if (int.TryParse(o["DeviceId"]?.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && o["FriendlyName"] is string name) names[number] = name;
        }
        catch (Exception) { /* the names of the library stay */ }
        return names;
    }
}
