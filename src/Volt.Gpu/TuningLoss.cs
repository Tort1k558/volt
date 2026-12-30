namespace Volt.Gpu;

/// <summary>What was set on the graphics card through Volt, to notice when it is gone.</summary>
public sealed class GpuTuned
{
    public string Card { get; set; } = "";
    public int? PowerLimit { get; set; }
    public int? MaxClock { get; set; }
    public int? Voltage { get; set; }
    public int? VramClock { get; set; }
    public string Driver { get; set; } = "";
    public DateTime AppliedUtc { get; set; }
    /// <summary>When they were last found on the card. A crash before that has not taken them away.</summary>
    public DateTime SeenUtc { get; set; }

    public static GpuTuned Of(AmdTuningState s, string driver, DateTime now) =>
        new() { Card = s.GpuName, PowerLimit = s.PowerLimit, MaxClock = s.MaxClock, Voltage = s.Voltage, VramClock = s.VramClock, Driver = driver, AppliedUtc = now };
}

/// <summary>
/// Adrenalin puts a card back to factory settings after a crash and often with a new driver, and says so only for a moment. Whoever has
/// lowered the voltage for silence wonders weeks later why the card is loud again.
/// </summary>
public static class TuningLoss
{
    /// <param name="crashUtc">Last time the graphics driver or the PC went down; null when it did not.</param>
    /// <returns>"crash", "update", "unknown", or null when nothing is lost.</returns>
    public static string? Judge(GpuTuned? saved, AmdTuningState now, string driver, DateTime? crashUtc)
    {
        if (saved is null || !now.AtFactory || !saved.Card.Equals(now.GpuName, StringComparison.OrdinalIgnoreCase)) return null;
        if (!Differs(saved, now)) return null;
        // A crash comes first, whatever else has happened: these values may have been the reason.
        return crashUtc > (saved.SeenUtc > saved.AppliedUtc ? saved.SeenUtc : saved.AppliedUtc) ? "crash" : driver.Length > 0 && saved.Driver.Length > 0 && driver != saved.Driver ? "update" : "unknown";
    }

    /// <summary>What the driver does not tell at this moment, for example of a card that sleeps, is no difference.</summary>
    private static bool Differs(GpuTuned saved, AmdTuningState now)
    {
        static bool Other(int? was, int? value) => was is { } a && value is { } b && a != b;
        return Other(saved.PowerLimit, now.PowerLimit) || Other(saved.MaxClock, now.MaxClock) || Other(saved.Voltage, now.Voltage) || Other(saved.VramClock, now.VramClock);
    }

    /// <summary>
    /// What to remember after a look at the card. Still there: noted with the time and the driver, so that an old crash or update is not
    /// blamed later. Set to something else in Adrenalin: they were not lost, the user has changed his mind, and nothing is to be missed.
    /// </summary>
    public static GpuTuned? After(GpuTuned? saved, AmdTuningState now, string driver, DateTime utc)
    {
        if (saved is null || now.AtFactory || !saved.Card.Equals(now.GpuName, StringComparison.OrdinalIgnoreCase)) return saved;
        if (Differs(saved, now)) return null;
        return new() { Card = saved.Card, PowerLimit = saved.PowerLimit, MaxClock = saved.MaxClock, Voltage = saved.Voltage, VramClock = saved.VramClock, AppliedUtc = saved.AppliedUtc, Driver = driver.Length > 0 ? driver : saved.Driver, SeenUtc = utc };
    }

    /// <summary>So much voltage is given back after a crash.</summary>
    public const int BackAfterCrash = 25;

    /// <summary>The values to propose again, inside of what the driver allows today. After a crash they are not the same as before.</summary>
    public static (int? Power, int? Clock, int? Voltage, int? Vram) Again(GpuTuned saved, AmdTuningState now, string reason)
    {
        static int? In(TuningRange? range, int? value) => range is { } r && value is { } v ? Math.Clamp(v, r.Min, r.Max) : null;
        int? voltage = In(now.VoltageRange, saved.Voltage);
        if (reason == "crash" && voltage is { } v)
            // At factory settings the present voltage is that of the factory; more than that was never asked for.
            voltage = Math.Max(v, Math.Min(v + BackAfterCrash, now.Voltage ?? v));
        int? clock = In(now.MaxClockRange, saved.MaxClock), vram = In(now.VramRange, saved.VramClock);
        if (reason == "crash")
            // Raised clocks are left out: they are the other usual reason.
            (clock, vram) = (Lower(clock, now.MaxClock), Lower(vram, now.VramClock));
        return (In(now.PowerRange, saved.PowerLimit), clock, voltage, vram);
        static int? Lower(int? a, int? b) => a is { } x && b is { } y ? Math.Min(x, y) : a;
    }
}
