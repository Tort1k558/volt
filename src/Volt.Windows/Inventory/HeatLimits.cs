using System.Text.RegularExpressions;

namespace Volt.Windows.Inventory;

/// <summary>
/// How hot a processor may get. That differs from 68 to 115 °C, so one number for all calls healthy ones too hot and hot ones fine.
/// Only what its maker or the processor itself tells; there is no general value to fall back on.
/// </summary>
public static class HeatLimits
{
    /// <param name="fromChip">What the processor told the sensor library ("TjMax"); null when it told nothing.</param>
    public static double? Processor(string name, ReferenceCatalog catalog, double? fromChip)
    {
        if (catalog.Find("cpu", name) is { } spec && spec.TryGetValue("limit", out string? told) && int.TryParse(told, out int limit)) return limit;
        // The library assumes 100 for processors it does not know. Those of the 2nd to the 9th generation it does ask, and nearly all say 100.
        bool asked = Regex.IsMatch(name, @"\bi[3579]-[2-9]\d{3}(?!\d)");
        return fromChip is >= 60 and <= 115 and var chip && (chip != 100 || asked) ? chip : null;
    }
}
