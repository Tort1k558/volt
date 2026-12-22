namespace Volt.Desktop.Services;

/// <summary>A value of the overlay. Level: 0 normal, 1 high, 2 too high.</summary>
public readonly record struct OverlayValue(string Text, int Level = 0);

public sealed record OverlayLine(string Group, string Label, IReadOnlyList<OverlayValue> Values);

/// <summary>What the overlay can show, the ready-made sets and how chosen items become lines.</summary>
public static class OverlayLayout
{
    /// <summary>Prefix of an item that shows any sensor; the metric's key follows.</summary>
    public const string Sensor = "sensor:";
    public const int MaxSensors = 8;

    public static readonly IReadOnlyList<(string Group, string[] Items)> Groups =
    [
        ("frames", ["fps", "frametime", "framemax", "low1", "latency", "game", "graph"]),
        ("cpu", ["cpu.load", "cpu.temp", "cpu.clock", "cpu.power"]),
        ("gpu", ["gpu.load", "gpu.temp", "gpu.hotspot", "gpu.clock", "gpu.power", "gpu.fan"]),
        ("memory", ["ram", "vram"]),
        ("sensors", []),
        ("other", ["time", "rec"]),
    ];

    public static readonly string[] Minimal = ["fps"];
    public static readonly string[] Standard = ["fps", "frametime", "framemax", "game", "graph", "cpu.load", "cpu.temp", "cpu.clock", "gpu.load", "gpu.temp", "gpu.power", "ram", "vram", "rec"];
    public static readonly string[] Full = Groups.SelectMany(g => g.Items).ToArray();

    /// <summary>The user's order, completed with groups it does not know (added by newer versions) and without unknown ones.</summary>
    public static List<string> Order(IEnumerable<string>? order)
    {
        var known = Groups.Select(g => g.Group).ToList();
        var list = (order ?? []).Where(known.Contains).Distinct().ToList();
        list.AddRange(known.Where(k => !list.Contains(k)));
        return list;
    }

    /// <summary>Items of one group form one line, sensors get a line each. Items without a value are left out, empty lines too.</summary>
    public static List<OverlayLine> Build(IReadOnlyCollection<string> items, IEnumerable<string>? order, Func<string, OverlayValue?> value, Func<string, string> label)
    {
        var lines = new List<OverlayLine>();
        foreach (string group in Order(order))
        {
            if (group == "sensors")
            {
                foreach (string item in items.Where(i => i.StartsWith(Sensor, StringComparison.Ordinal)))
                    if (value(item) is { } v) lines.Add(new(group, label(item), [v]));
                continue;
            }
            // The order inside a line is fixed: values that jump around are hard to read.
            var values = Groups.First(g => g.Group == group).Items.Where(i => i is not ("graph" or "game") && items.Contains(i)).Select(value).Where(v => v is not null).Select(v => v!.Value).ToList();
            if (values.Count > 0) lines.Add(new(group, label(group), values));
            if (group == "frames" && items.Contains("game") && value("game") is { } game) lines.Add(new("game", "", [game]));
        }
        return lines;
    }
}
