using System.Management;
using System.Text.RegularExpressions;
using Volt.Core.Model;

namespace Volt.Windows.Drivers;

/// <summary>A device and the driver it has now.</summary>
/// <param name="Ids">Hardware and compatible IDs.</param>
public sealed record InstalledDriver(string Device, IReadOnlyList<string> Ids, string Version, string Date, int ProblemCode);

/// <param name="Key">missing, broken, newer, windows, mixed, unknown, firmware or older; text key behind "drvupd.is.".</param>
public sealed record OfferVerdict(string Key, InstalledDriver? Now)
{
    private static readonly string[] Order = ["missing", "broken", "newer", "windows", "mixed", "unknown", "firmware", "older"];
    public int Place => Array.IndexOf(Order, Key);
    public string Kind => Key switch { "missing" or "broken" => "ok", "older" or "firmware" => "warn", "newer" => "info", _ => "none" };
}

/// <summary>
/// What Windows offers is what fits the device best in its eyes, and that may be older than what is there. So every offer is compared
/// with the driver it would replace. Newer alone is no reason to install it; a device that does not work is one.
/// </summary>
public static partial class OfferJudge
{
    [GeneratedRegex(@"\d+(?:\.\d+){1,3}(?=\D*$)")] private static partial Regex LastVersion();

    /// <summary>"Intel - net - 12.19.1.37" → 12.19.1.37. Windows tells the version only there.</summary>
    internal static Version? VersionOf(string text) => LastVersion().Match(text) is { Success: true } m && Version.TryParse(m.Value, out var v) ? Full(v) : null;
    /// <summary>2.1.3 and 2.1.3.0 are the same; .NET calls the first one smaller.</summary>
    private static Version Full(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    [GeneratedRegex(@"\bfirmware\b|\bBIOS\b", RegexOptions.IgnoreCase)] private static partial Regex Firmware();

    public static OfferVerdict Of(DriverOffer offer, IReadOnlyList<InstalledDriver> installed)
    {
        // Windows gives firmware devices of their own, whatever language or words the maker uses.
        if (offer.DriverClass.Contains("firmware", StringComparison.OrdinalIgnoreCase) || offer.HardwareId.StartsWith(@"UEFI\", StringComparison.OrdinalIgnoreCase) || Firmware().IsMatch(offer.Title)) return new("firmware", null);
        // It only adds settings to a driver and counts its versions by itself.
        if (offer.DriverClass.Equals("Extension", StringComparison.OrdinalIgnoreCase) || offer.Title.Contains("- Extension -", StringComparison.OrdinalIgnoreCase)) return new("unknown", null);
        var mine = offer.HardwareId.Length == 0 ? [] : installed.Where(d => d.Ids.Contains(offer.HardwareId, StringComparer.OrdinalIgnoreCase)).Select(d => Against(offer, d)).ToList();
        if (mine.Count == 0) return new("unknown", null);
        // Several equal devices: the one that does not work needs it most. Where the others disagree, nobody may be told "newer".
        return mine.Find(v => v.Key == "missing") ?? mine.Find(v => v.Key == "broken") ?? (mine.Select(v => v.Key).Distinct().Count() == 1 ? mine[0] : mine[0] with { Key = "mixed" });
    }

    private static OfferVerdict Against(DriverOffer offer, InstalledDriver now)
    {
        if (now.ProblemCode == 28 || now.Version.Length == 0) return new("missing", now);
        if (now.ProblemCode is not 0 and not 22) return new("broken", now);
        if (DriverDates.OfWindows(now.Date)) return new("windows", now);
        int date = offer.Date is { } d && DateTime.TryParse(now.Date, System.Globalization.CultureInfo.InvariantCulture, out var have) ? d.Date.CompareTo(have.Date) : 0;
        int version = VersionOf(offer.Title) is { } v && Version.TryParse(now.Version, out var old) ? v.CompareTo(Full(old)) : 0;
        return new((Math.Sign(date), Math.Sign(version)) switch { (0, 0) => "unknown", ( >= 0, >= 0) => "newer", ( <= 0, <= 0) => "older", _ => "mixed" }, now);
    }

    public static List<InstalledDriver> ReadInstalled()
    {
        var drivers = new Dictionary<string, (string Version, string Date)>(StringComparer.OrdinalIgnoreCase);
        using (var s = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT DeviceID, DriverVersion, DriverDate FROM Win32_PnPSignedDriver"))
        using (var all = s.Get())
            foreach (var o in all)
                using (o) if (o["DeviceID"]?.ToString() is { Length: > 0 } id) drivers[id] = (o["DriverVersion"]?.ToString()?.Trim() ?? "", DriverDates.Day(o["DriverDate"]?.ToString() ?? ""));
        var list = new List<InstalledDriver>();
        using (var s = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT Name, DeviceID, HardwareID, CompatibleID, ConfigManagerErrorCode FROM Win32_PnPEntity"))
        using (var all = s.Get())
            foreach (var o in all)
                using (o)
                {
                    string[] ids = [.. o["HardwareID"] as string[] ?? [], .. o["CompatibleID"] as string[] ?? []];
                    var (version, date) = drivers.GetValueOrDefault(o["DeviceID"]?.ToString() ?? "", ("", ""));
                    if (ids.Length > 0) list.Add(new((o["Name"]?.ToString() ?? "").Trim(), ids, version, date, Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0, System.Globalization.CultureInfo.InvariantCulture)));
                }
        return list;
    }
}
