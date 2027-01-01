namespace Volt.Core.Analysis;

/// <summary>What Windows knows for certain about the sleep of this PC.</summary>
public sealed record SleepState
{
    /// <summary>S1 to S3 or modern standby. Hibernation alone is no sleep.</summary>
    public bool CanSleep { get; init; } = true;
    /// <summary>The PC can save everything to the drive and switch off.</summary>
    public bool CanHibernate { get; init; }
    public bool HibernateOn { get; init; }
    /// <summary>The graphics card runs with the emergency driver of Windows, which allows no sleep.</summary>
    public bool NoGraphicsDriver { get; init; }
    /// <summary>After so many minutes without use, for mains or battery as it is now; 0 = never, null = unknown.</summary>
    public int? AfterMinutes { get; init; }
    /// <summary>Who keeps the PC awake at this moment; null without administrator rights.</summary>
    public IReadOnlyList<string>? KeptBy { get; init; }
    /// <summary>timer, network or device; "" when nobody wakes it often.</summary>
    public string WakerKind { get; init; } = "";
    public string WakerName { get; init; } = "";
    public int WakerTimes { get; init; }
    public DateTime WakerLastUtc { get; init; }
    /// <summary>Went off while asleep or on the way there or back, in 30 days.</summary>
    public int Died { get; init; }
    /// <summary>Switched off with the button shortly after waking up, in 30 days: what people do in front of a black screen.</summary>
    public int Blind { get; init; }
    /// <summary>Percent of the battery lost per hour of sleep, where that is too much; null otherwise.</summary>
    public double? LossPerHour { get; init; }
    public DateTime? LastWakeUtc { get; init; }
    /// <summary>"" when Windows has noted no cause.</summary>
    public string LastWakeBy { get; init; } = "";
}

/// <summary>
/// "It does not sleep, it wakes up, it is empty in the morning." Names everything that is known, what has happened before what is only set.
/// </summary>
public static class SleepReport
{
    /// <returns>driver, hibernate, hibernateOff, unable, died, blind, drain, wake, never, kept: the most important first; empty when nothing speaks against a quiet sleep.</returns>
    public static List<string> Judge(SleepState s)
    {
        if (!s.CanSleep) return [s.NoGraphicsDriver ? "driver" : s.HibernateOn ? "hibernate" : s.CanHibernate ? "hibernateOff" : "unable"];
        var found = new List<string>();
        // Once may have been a power failure.
        if (s.Died >= 2) found.Add("died");
        if (s.Blind >= 2) found.Add("blind");
        if (s.LossPerHour is not null) found.Add("drain");
        if (s.WakerKind.Length > 0) found.Add("wake");
        if (s.AfterMinutes == 0) found.Add("never");
        if (s.KeptBy is { Count: > 0 }) found.Add("kept");
        return found;
    }
}
