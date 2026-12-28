using System.Globalization;
using Volt.Core.Model;

namespace Volt.Core.Analysis;

/// <summary>One difference between two configuration snapshots. Category: cpu, board, bios, memory, gpu, gpudriver, disk, os, driver.</summary>
public sealed record ConfigChange(string Category, string Item, string Before, string After);

/// <summary>Finds hardware, firmware, Windows and driver changes between two snapshots taken at different times.</summary>
public static class ConfigHistory
{
    /// <summary>Stable text form of the parts that matter for "what changed"; equal fingerprints mean nothing changed.</summary>
    public static string Fingerprint(ConfigSnapshot s) => string.Join("\n", Lines(s).Select(l => $"{l.Category}|{l.Item}|{l.Value}").Order(StringComparer.Ordinal));

    private static IEnumerable<(string Category, string Item, string Value)> Lines(ConfigSnapshot s)
    {
        var inv = CultureInfo.InvariantCulture;
        if (s.Cpu.Name.Length > 0) yield return ("cpu", "CPU", s.Cpu.Name);
        if (s.Board.Product.Length > 0) yield return ("board", "Board", $"{s.Board.Manufacturer} {s.Board.Product}".Trim());
        if (s.Board.BiosVersion.Length > 0) yield return ("bios", "BIOS", $"{s.Board.BiosVersion} ({s.Board.BiosDate})");
        if (s.RamModules.Count > 0 || s.RamTotalBytes > 0)
        {
            yield return ("memory", "RAM", $"{Math.Round(s.RamTotalBytes / (double)(1L << 30))} GB");
            foreach (var m in s.RamModules)
                yield return ("memory", $"RAM {m.Slot}", $"{m.CapacityBytes >> 30} GB {m.Manufacturer} {m.PartNumber} {m.ConfiguredSpeed.ToString(inv)} MT/s".Trim());
        }
        foreach (var g in s.Gpus)
        {
            yield return ("gpu", g.Name, $"{g.DedicatedMemoryBytes >> 20} MB");
            if (g.DriverVersion.Length > 0) yield return ("gpudriver", g.Name, $"{g.DriverVersion} ({g.DriverDate})");
        }
        foreach (var d in s.Disks) yield return ("disk", d.Model, $"{d.SizeBytes / 1_000_000_000} GB {d.Interface} {d.MediaType}".Trim());
        if (s.Os.Build.Length > 0) yield return ("os", "Windows", $"{s.Os.Name} {s.Os.DisplayVersion} ({s.Os.Build})".Trim());
        foreach (var entry in s.Drivers)
        {
            var parts = entry.Split('|');
            if (parts.Length >= 3) yield return ("driver", parts[0], parts[2]);
        }
    }

    /// <summary>
    /// Every PC has a processor, a board, a drive, a graphics card and Windows. When one of them is missing altogether, Windows did not
    /// answer this time; that is no change. The modules count apart from the total size, which is known in another way.
    /// </summary>
    private static string Part(string category, string item) => category == "memory" && item != "RAM" ? "modules" : category;

    /// <summary>Whether parts that the earlier fingerprint tells of are missing in this one altogether: it is incomplete then.</summary>
    public static bool Misses(string earlier, string fingerprint)
    {
        static HashSet<string> Parts(string f) => f.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('|')).Where(p => p.Length > 1).Select(p => Part(p[0], p[1])).ToHashSet();
        return !Parts(fingerprint).IsSupersetOf(Parts(earlier));
    }

    public static List<ConfigChange> Compare(ConfigSnapshot before, ConfigSnapshot after)
    {
        var changes = new List<ConfigChange>();
        var known = Lines(before).Select(l => Part(l.Category, l.Item)).ToHashSet();
        known.IntersectWith(Lines(after).Select(l => Part(l.Category, l.Item)));
        var a = Lines(before).Where(l => known.Contains(Part(l.Category, l.Item))).GroupBy(l => (l.Category, l.Item)).ToDictionary(g => g.Key, g => g.First().Value);
        var b = Lines(after).Where(l => known.Contains(Part(l.Category, l.Item))).GroupBy(l => (l.Category, l.Item)).ToDictionary(g => g.Key, g => g.First().Value);
        foreach (var (key, value) in b)
        {
            if (!a.TryGetValue(key, out var old)) changes.Add(new ConfigChange(key.Category, key.Item, "", value));
            else if (old != value) changes.Add(new ConfigChange(key.Category, key.Item, old, value));
        }
        foreach (var (key, value) in a.Where(kv => !b.ContainsKey(kv.Key))) changes.Add(new ConfigChange(key.Category, key.Item, value, ""));
        // Hardware first, then Windows, then drivers.
        string[] order = ["cpu", "board", "bios", "memory", "gpu", "gpudriver", "disk", "os", "driver"];
        return changes.OrderBy(c => Array.IndexOf(order, c.Category)).ThenBy(c => c.Item, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
