using System.IO;
using System.Text.RegularExpressions;

namespace Volt.Desktop.Services;

/// <summary>
/// Cuts out of a text for others what names a person or a PC. Windows is never asked for such names, but devices, printers and
/// programs carry them: "Ivan's headphones", "HP on \\\\IVAN-PC", "C:\\Users\\ivan\\...".
/// </summary>
internal static partial class PrivateData
{
    /// <summary>Names of accounts and PCs that are ordinary words of a report. Cutting them out would only spoil it.</summary>
    private static readonly HashSet<string> Harmless = new(StringComparer.OrdinalIgnoreCase)
    {
        "user", "admin", "administrator", "home", "game", "gamer", "gaming", "windows", "desktop", "laptop", "intel", "nvidia", "asus", "acer", "dell", "lenovo", "msi", "gigabyte", "samsung", "microsoft",
        "пользователь", "админ", "администратор", "компьютер", "дом",
    };
    private const string Cut = "•••";

    public static string Clean(string text) => Clean(text, Environment.UserName, Environment.MachineName, Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));

    /// <summary>
    /// Names of Bluetooth devices. Phones and headphones name themselves after their owner, and sound devices carry that name on.
    /// </summary>
    public static string[] BluetoothNames()
    {
        var names = new List<string>();
        try
        {
            using var search = new System.Management.ManagementObjectSearcher(@"\\.\root\cimv2", @"SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'BTH%'");
            using var found = search.Get();
            foreach (System.Management.ManagementBaseObject o in found)
                using (o) if (IsPaired(o["PNPDeviceID"] as string) && o["Name"] is string { Length: >= 3 } name) names.Add(name.Trim());
        }
        catch (Exception) { /* then the other rules must do */ }
        return Longest(names);
    }

    /// <summary>A device of somebody ("BTHENUM\DEV_…"), not the radio or a service of Windows.</summary>
    internal static bool IsPaired(string? id) => id is not null && (id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase) || id.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase));

    /// <summary>"AirPods Pro of Ann" before "AirPods Pro", or the rest of the longer name would stay.</summary>
    internal static string[] Longest(IEnumerable<string> names) => [.. names.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length)];

    internal static string Clean(string text, params string[] names)
    {
        if (text.Length == 0) return text;
        text = Profile().Replace(text, m => m.Groups[1].Value + Cut);
        text = Share().Replace(text, @"\\" + Cut);
        text = Account().Replace(text, Cut);
        // The longest first: "ANNA" cut out of "ANNA-PC" would leave a piece of the name of the PC.
        foreach (string name in Longest(names.Where(n => n.Length >= 3 && !Harmless.Contains(n))))
            // Only as a word of its own: "Max" must not turn "Maximum" into something unreadable.
            text = Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])", Cut, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return text;
    }

    [GeneratedRegex(@"([A-Za-z]:\\Users\\)[^\\/:*?""<>|]+", RegexOptions.IgnoreCase)] private static partial Regex Profile();
    /// <summary>Windows puts the number of the account into names of tasks: "OneDrive Reporting Task-S-1-5-21-...".</summary>
    [GeneratedRegex(@"S-1-5-21(-\d+)+", RegexOptions.IgnoreCase)] private static partial Regex Account();
    [GeneratedRegex(@"(?<![\\\w])\\\\[^\\\s.?][^\\\s]*")] private static partial Regex Share();
}
