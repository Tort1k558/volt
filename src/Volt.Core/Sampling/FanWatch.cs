namespace Volt.Core.Sampling;

/// <param name="Device">Fans of one device are read by one chip.</param>
/// <param name="Heat">Temperature of what the fan cools: the processor for fans of the board, the graphics card for its own.</param>
/// <param name="Card">A fan of a graphics card.</param>
/// <param name="Limit">The highest temperature allowed there; null when it is not known.</param>
public readonly record struct FanReading(string Key, string Device, double? Rpm, double? Heat, bool Card = false, double? Limit = null);

/// <summary>
/// Notices a fan that has stopped although it is needed: a cable in its blades, a worn bearing, a pump that has died. Many fans stand
/// still on purpose, and a wrong alarm is worse than a late one: the processor and the card protect themselves by slowing down. So the
/// fan has to stand still in more heat than it has ever done of its own will, and for longer.
/// </summary>
public sealed class FanWatch
{
    /// <summary>So long it must have turned before anything is known about it.</summary>
    public static readonly TimeSpan Known = TimeSpan.FromMinutes(5);
    /// <summary>So long it must stand still in the heat. Some fans of a case follow another sensor and rest for a moment while the processor is hot.</summary>
    public static readonly TimeSpan Still = TimeSpan.FromMinutes(3);
    /// <summary>After sleep the chip of the board may tell zeros for a while (LibreHardwareMonitor is then opened anew).</summary>
    public static readonly TimeSpan AfterSleep = TimeSpan.FromMinutes(5);
    /// <summary>
    /// Cards with a "zero fan" mode start their fans at 60 to 65 °C; at 75 a working one turns. For a board it is the same: a processor
    /// is under load there, and a stop mode is meant for silence without work.
    /// </summary>
    public const double Hot = 75;
    /// <summary>So much above everything at which it has turned or rested before.</summary>
    public const double Margin = 10;
    /// <summary>Without another fan that shows the chip still answers: this hot, or this near the limit.</summary>
    public const double VeryHot = 90, NearLimit = 5;
    /// <summary>What a card without its fan gains at least.</summary>
    public const double Rise = 5;
    private static readonly TimeSpan Gap = TimeSpan.FromSeconds(20), Rest = TimeSpan.FromSeconds(10);

    private sealed class Fan
    {
        public TimeSpan Turned;
        /// <summary>Lowest heat at which it turned; highest at which it stood still and then started by itself.</summary>
        public double Coolest = double.PositiveInfinity, Rested = double.NegativeInfinity;
        // Of the present stop.
        public DateTime? Stopped, HotSince;
        public double AtStop, Hottest;
        public bool Told;
        public void Turns() => (Stopped, HotSince, Told) = (null, null, false);
        public double Border => Math.Max(Hot, Math.Max(double.IsFinite(Coolest) ? Coolest : 0, double.IsFinite(Rested) ? Rested : 0) + Margin);
    }

    private readonly Dictionary<string, Fan> _fans = [];
    private DateTime? _last, _quietUntil;

    /// <summary>Told and still standing.</summary>
    public IReadOnlyList<string> Standing => [.. _fans.Where(f => f.Value.Told).Select(f => f.Key)];

    /// <summary>Asked about once a second with all fans.</summary>
    /// <returns>Keys of the fans that have stopped, each once until it turns again.</returns>
    public List<string> Look(IReadOnlyList<FanReading> all, DateTime now)
    {
        var passed = _last is { } last ? now - last : TimeSpan.Zero;
        _last = now;
        if (passed > Gap || passed < TimeSpan.Zero)
        {
            // Asleep, or the clock was set: nobody knows what happened in between.
            _quietUntil = now + AfterSleep;
            foreach (var fan in _fans.Values) { fan.Turns(); }
            passed = TimeSpan.Zero;
        }
        if (now < _quietUntil) return [];

        var stopped = new List<string>();
        foreach (var device in all.GroupBy(f => f.Device))
        {
            foreach (var f in device) Learn(f, now, passed);
            var known = device.Where(f => _fans[f.Key].Turned >= Known).ToList();
            foreach (var f in known)
            {
                var fan = _fans[f.Key];
                if (fan.Told || fan.HotSince is not { } since || now - since < Still) continue;
                if (!Proven(f, fan, known)) continue;
                fan.Told = true;
                stopped.Add(f.Key);
            }
        }
        return stopped;
    }

    private void Learn(FanReading f, DateTime now, TimeSpan passed)
    {
        if (!_fans.TryGetValue(f.Key, out var fan)) _fans[f.Key] = fan = new();
        if (f.Rpm is not { } rpm || f.Heat is not { } heat) { fan.Turns(); return; }
        if (rpm > 0)
        {
            // It has started by itself: up to that heat it rests on purpose. After a warning somebody has helped it, which teaches nothing.
            if (fan is { Stopped: { } at, Told: false } && now - at >= Rest) fan.Rested = Math.Max(fan.Rested, fan.Hottest);
            fan.Turns();
            fan.Turned += passed;
            fan.Coolest = Math.Min(fan.Coolest, heat);
            return;
        }
        if (fan.Stopped is null) (fan.Stopped, fan.AtStop, fan.Hottest) = (now, heat, heat);
        fan.Hottest = Math.Max(fan.Hottest, heat);
        if (heat >= fan.Border) fan.HotSince ??= now; else fan.HotSince = null;
    }

    /// <summary>A zero may also come from a sensor that has fallen silent. Another fan of the same chip that turns speaks against that.</summary>
    private static bool Proven(FanReading f, Fan fan, List<FanReading> known)
    {
        bool answers = known.Any(o => o.Key != f.Key && o.Rpm > 0);
        // The driver of a card tells the truth about its fans, but they rest together: without air the heat has to rise.
        if (f.Card) return answers || f.Heat >= fan.AtStop + Rise;
        // All fans of a board at once: the chip does not answer.
        if (!answers && known.Count > 1) return false;
        // A fan that rests may follow the graphics card, and then the heat of the processor says nothing about it. Such a one, and a
        // single one, are only told when the processor is as hot as without a cooler.
        return answers && !double.IsFinite(fan.Rested) || f.Heat >= (f.Limit is { } limit ? limit - NearLimit : VeryHot);
    }
}
