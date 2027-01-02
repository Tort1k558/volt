using System.Globalization;
using System.Management;
using System.Text.RegularExpressions;

namespace Volt.Windows.Inventory;

/// <summary>One installed memory module with the speed it is rated for (decoded from the part number when possible).</summary>
public sealed record MemoryModule(string Slot, string Manufacturer, string PartNumber, long CapacityBytes, int ConfiguredMts, int? RatedMts, string RatedSource, int DdrGeneration)
{
    /// <summary>Runs faster than the module is rated for (an overclock beyond its own XMP/EXPO profile).</summary>
    public bool AboveRating => RatedMts is { } r && ConfiguredMts > r + 50;
    /// <summary>Runs well below its rating (XMP/EXPO off or held back by another module).</summary>
    public bool BelowRating => RatedMts is { } r && ConfiguredMts < r - 150;
}

/// <summary>
/// Memory modules from SMBIOS (Win32_PhysicalMemory) and their rated speed decoded from well-known part number
/// schemes (Crucial, Micron, Samsung, SK hynix, Kingston/HyperX/Fury, Corsair, G.Skill, ADATA/XPG, TeamGroup, Patriot).
/// The memory chips themselves (die type) need the SPD over SMBus and are not read.
/// </summary>
public static class MemoryModules
{
    /// <summary>Ordinary modules without an XMP or EXPO profile, by part number: those of Crucial's plain line, Kingston ValueRAM and the makers of the chips.</summary>
    public static bool Plain(string part) => RatedSpeed(part).Rule is "crucial" or "crucial-ddr5" or "micron" or "samsung" or "hynix" || part.Trim().StartsWith("KVR", StringComparison.OrdinalIgnoreCase);

    public static List<MemoryModule> Read()
    {
        var list = new List<MemoryModule>();
        try
        {
            using var s = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT DeviceLocator, Manufacturer, PartNumber, Capacity, ConfiguredClockSpeed, Speed, SMBIOSMemoryType FROM Win32_PhysicalMemory");
            using var c = s.Get();
            foreach (ManagementBaseObject o in c)
            {
                using (o)
                {
                    string part = PcMaker.Told(o["PartNumber"]?.ToString() ?? "");
                    int configured = Convert.ToInt32(o["ConfiguredClockSpeed"] ?? o["Speed"] ?? 0, CultureInfo.InvariantCulture);
                    int type = Convert.ToInt32(o["SMBIOSMemoryType"] ?? 0, CultureInfo.InvariantCulture);
                    var (rated, source) = RatedSpeed(part);
                    list.Add(new MemoryModule((o["DeviceLocator"]?.ToString() ?? "").Trim(), PcMaker.Told(o["Manufacturer"]?.ToString() ?? ""), part,
                        Convert.ToInt64(o["Capacity"] ?? 0L, CultureInfo.InvariantCulture), configured, rated, source, type switch { 26 => 4, 34 => 5, 24 => 3, _ => 0 }));
                }
            }
        }
        catch (Exception) { }
        return list;
    }

    /// <summary>
    /// Which channel a module sits in, as far as the names tell; null when they do not. "Controller0-ChannelA" and "Controller1-ChannelA"
    /// are two channels (Intel since the 12th generation), and so are the A of two processors.
    /// </summary>
    public static string? Channel(string slot, string bank)
    {
        foreach (string name in new[] { slot, bank })
        {
            var m = Regex.Match(name, @"CHANNEL[-_ ]?([A-L]|\d{1,2})(?![A-Z0-9])|CH[-_ ]?([A-L])(?![A-Z])|DIMM[-_ ]?([A-L])\d?(?![A-Z0-9])|^([A-L])\d[-_ ]?DIMM", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            string letter = m.Groups.Values.Skip(1).First(g => g.Success).Value.ToUpperInvariant();
            return string.Concat(Regex.Matches(name, @"(?<![A-Z])(?:CONTROLLER|MC|CPU|PROC|NODE|P)[-_ ]?(\d)", RegexOptions.IgnoreCase).Select(x => x.Groups[1].Value + "/")) + letter;
        }
        return null;
    }

    /// <summary>Rated data rate in MT/s from the part number, with the rule that matched (for transparency).</summary>
    public static (int? Mts, string Rule) RatedSpeed(string part)
    {
        string p = part.Trim().ToUpperInvariant();
        Match m;
        // Crucial: CT8G4DFRA266, CT16G4DFD832A, CT16G4DFRA32A, CT32G5C... (DDR5: CT16G48C40U5 = 4800)
        if ((m = Regex.Match(p, @"^CT\d+G4[A-Z]+?(\d{2,3})")).Success) return (Three(m.Groups[1].Value), "crucial");
        if ((m = Regex.Match(p, @"^CT\d+G5\d?C?(\d{2})")).Success && int.TryParse(m.Groups[1].Value, out int c5)) return (c5 * 100, "crucial-ddr5");
        if ((m = Regex.Match(p, @"^CT\d+G48C(\d{2})")).Success) return (4800, "crucial-ddr5");
        // Micron: MTA8ATF1G64AZ-2G6E1, -3G2, -2G4
        if ((m = Regex.Match(p, @"^MTA.*-(\d)G(\d)")).Success) return (MicronSpeed(m.Groups[1].Value + m.Groups[2].Value), "micron");
        // Samsung: M378A1K43DB2-CVF (2933), -CTD (2666), -CWE (3200), -CRC (2400), M323R... DDR5 -CQK (4800), -CRC
        if ((m = Regex.Match(p, @"^M(378|471|393|391|323|425)\w+-C(\w{2})")).Success) return (SamsungSpeed(m.Groups[2].Value, p.StartsWith("M323") || p.StartsWith("M425")), "samsung");
        // SK hynix: HMA81GU6CJR8N-VK (2666), -XN (3200), -WM (2933), -UH (2400); DDR5 HMCG78AEBUA081N-BA (4800)
        if ((m = Regex.Match(p, @"^HMA\w+-(\w{2})")).Success) return (HynixSpeed(m.Groups[1].Value), "hynix");
        // Kingston Fury / HyperX / ValueRAM: KF432C16BB/16, HX432C16PB3K2/16, KVR32N22S8/8, KF560C36BBE-16
        // "4"/"5" before the speed is the DDR generation: KF432 = DDR4-3200, KF560 = DDR5-6000; KVR26N = 2666.
        if ((m = Regex.Match(p, @"^(?:KF|HX|KHX)[45](\d{2})")).Success) return (KingstonSpeed(m.Groups[1].Value), "kingston");
        if ((m = Regex.Match(p, @"^KVR(\d{2})")).Success) return (KingstonSpeed(m.Groups[1].Value), "kingston");
        // Corsair: CMK16GX4M2B3200C16, CMW32GX4M2E3600C18, CMH32GX5M2B5600C36
        if ((m = Regex.Match(p, @"^CM\w+X[45]M\d[A-Z](\d{4})C\d+")).Success) return (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), "corsair");
        // G.Skill: F4-3200C16D-16GVKB, F5-6000J3038F16GX2-TZ5RK
        if ((m = Regex.Match(p, @"^F[45]-(\d{4})[CJ]\d")).Success) return (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), "gskill");
        // ADATA / XPG: AX4U320016G16A-CBK20, AD4U26668G19-SGN, AX5U6000C3016G-...
        if ((m = Regex.Match(p, @"^A[DX][45][US](\d{4})")).Success) return (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), "adata");
        // TeamGroup: TF3D416G3200HC16F, TLZGD416G3200HC16CDC01, TED416G3200C2201
        if ((m = Regex.Match(p, @"^T\w*D[45]\d+G(\d{4})")).Success) return (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), "teamgroup");
        // Patriot: PVS416G320C6K, PSD416G320081, PVB416G360C8K
        if ((m = Regex.Match(p, @"^P\w*[45]\d{2}G(\d{3})")).Success) return (Three(m.Groups[1].Value), "patriot");
        return (null, "");
    }

    /// <summary>"266" → 2666, "320"/"32" → 3200, "360" → 3600, "832" → 3200 (Crucial "8" prefix = 2Rx8 module).</summary>
    private static int? Three(string digits)
    {
        if (digits.Length == 3 && digits[0] == '8') digits = digits[1..] + "0";
        return digits switch
        {
            "213" => 2133, "240" => 2400, "266" => 2666, "293" => 2933, "300" => 3000, "320" => 3200, "333" => 3333,
            "346" => 3466, "360" => 3600, "373" => 3733, "380" => 3800, "400" => 4000, "413" => 4133, "440" => 4400,
            "32" or "320" => 3200, "26" => 2666, "24" => 2400, "36" => 3600,
            _ => null,
        };
    }

    private static int? MicronSpeed(string code) => code switch { "21" => 2133, "24" => 2400, "26" => 2666, "29" => 2933, "32" => 3200, "48" => 4800, "56" => 5600, _ => null };
    private static int? SamsungSpeed(string code, bool ddr5) => (code, ddr5) switch
    {
        ("PB", _) => 2133, ("RC", false) => 2400, ("TD", _) => 2666, ("VF", _) => 2933, ("WE", _) => 3200,
        ("QK", true) => 4800, ("RC", true) => 5600, ("SC", true) => 6400, _ => null,
    };
    private static int? HynixSpeed(string code) => code switch { "TF" => 2133, "UH" => 2400, "VK" => 2666, "WM" => 2933, "XN" => 3200, _ => null };
    private static int? KingstonSpeed(string digits) => digits switch
    {
        "21" => 2133, "24" => 2400, "26" => 2666, "29" => 2933, "30" => 3000, "32" => 3200, "33" => 3333, "36" => 3600, "40" => 4000,
        "48" => 4800, "52" => 5200, "56" => 5600, "60" => 6000, "64" => 6400, "68" => 6800, "72" => 7200, _ => null,
    };
}
