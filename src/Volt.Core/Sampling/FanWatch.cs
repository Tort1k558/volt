namespace Volt.Core.Sampling;

/// <param name="Device">Fans of one device are read by one chip.</param>
/// <param name="Heat">Temperature of what the fan cools: the processor for fans of the board, the graphics card for its own.</param>
public readonly record struct FanReading(string Key, string Device, double? Rpm, double? Heat);

/// <summary>
/// Notices a fan that has stopped although it is needed: a cable in its blades, a worn bearing, a pump that has died. Many fans stand
/// still on purpose while it is cool, so what counts is the heat at which this very fan has been turning before.
/// </summary>
public sealed class FanWatch
{
    /// <summary>So long it must have turned before anything is known about it.</summary>
    public static readonly TimeSpan Known = TimeSpan.FromMinutes(5);
    /// <summary>So long it must stand still in the heat.</summary>
    public static readonly TimeSpan Still = TimeSpan.FromSeconds(30);
    /// <summary>A fan starts and stops at different temperatures, a few degrees apart.</summary>
    public const double Margin = 10, Warm = 60;
    /// <summary>After sleep or a hang nobody knows what happened between two looks.</summary>
    private static readonly TimeSpan Gap = TimeSpan.FromSeconds(20);

    private sealed class Fan { public TimeSpan Turned; public DateTime? Last, Since; public double Coolest = double.PositiveInfinity; public bool Told; }
    private readonly Dictionary<string, Fan> _fans = [];

    /// <summary>Asked about once a second with all fans.</summary>
    /// <returns>Keys of the fans that have stopped, each once until it turns again.</returns>
    public List<string> Look(IReadOnlyList<FanReading> all, DateTime now)
    {
        var stopped = new List<string>();
        foreach (var device in all.GroupBy(f => f.Device))
        {
            foreach (var f in device)
            {
                if (!_fans.TryGetValue(f.Key, out var fan)) _fans[f.Key] = fan = new();
                var passed = fan.Last is { } last ? now - last : TimeSpan.Zero;
                fan.Last = now;
                if (passed > Gap || f.Rpm is null || f.Heat is null) { fan.Since = null; continue; }
                if (f.Rpm > 0)
                {
                    (fan.Since, fan.Told) = (null, false);
                    fan.Turned += passed;
                    fan.Coolest = Math.Min(fan.Coolest, f.Heat.Value);
                }
                else if (fan.Turned >= Known && f.Heat >= Math.Max(Warm, fan.Coolest + Margin)) fan.Since ??= now;
                else fan.Since = null;
            }
            // All of them at once: the chip has stopped answering, as it does after sleep, and not every fan of the PC.
            var known = device.Where(f => _fans[f.Key].Turned >= Known).ToList();
            if (known.Count > 1 && known.All(f => f.Rpm is not > 0)) { foreach (var f in known) _fans[f.Key].Since = null; continue; }
            foreach (var f in known)
                if (_fans[f.Key] is { Told: false, Since: { } since } fan && now - since >= Still) { fan.Told = true; stopped.Add(f.Key); }
        }
        return stopped;
    }
}
