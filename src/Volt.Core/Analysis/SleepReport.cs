namespace Volt.Core.Analysis;

/// <summary>What Windows knows for certain about the sleep of this PC.</summary>
public sealed record SleepState
{
    /// <summary>S1 to S3 or modern standby. Hibernation alone is no sleep.</summary>
    public bool CanSleep { get; init; } = true;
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
    /// <summary>Modern standby on battery.</summary>
    public StandbyLoss? Loss { get; init; }
    public DateTime? LastWakeUtc { get; init; }
    /// <summary>"" when Windows has noted no cause.</summary>
    public string LastWakeBy { get; init; } = "";
}

/// <summary>One time in modern standby.</summary>
/// <param name="Percent">Charge lost, in percent of a full battery.</param>
/// <param name="Rest">Share of the time in which the PC was really at rest, 0..1; NaN when unknown.</param>
public readonly record struct Standby(TimeSpan Length, double Percent, double Rest, bool OnMains);

/// <param name="PerHour">Percent of a full battery.</param>
public sealed record StandbyLoss(double PerHour, double Hours, double Rest)
{
    /// <summary>A healthy laptop loses about half a percent to one percent. At two a night costs a fifth of the battery.</summary>
    public const double Much = 2;

    /// <summary>Null when there is too little to judge by. Short times say nothing: waking up alone costs more than an hour of sleep.</summary>
    public static StandbyLoss? Of(IEnumerable<Standby> all)
    {
        var used = all.Where(s => !s.OnMains && s.Length >= TimeSpan.FromHours(1) && s.Percent >= 0).ToList();
        double hours = used.Sum(s => s.Length.TotalHours);
        if (hours < 2) return null;
        var known = used.Where(s => double.IsFinite(s.Rest)).ToList();
        return new(used.Sum(s => s.Percent) / hours, hours, known.Count == 0 ? double.NaN : known.Sum(s => s.Rest * s.Length.TotalHours) / known.Sum(s => s.Length.TotalHours));
    }
}

/// <summary>
/// "It does not sleep, it wakes up, it is empty in the morning." Names everything that is known, what has happened before what is only set.
/// </summary>
public static class SleepReport
{
    /// <returns>driver, unable, died, blind, drain, wake, never, kept: the most important first; empty when nothing speaks against a quiet sleep.</returns>
    public static List<string> Judge(SleepState s)
    {
        if (!s.CanSleep) return [s.NoGraphicsDriver ? "driver" : "unable"];
        var found = new List<string>();
        // Once may have been a power failure.
        if (s.Died >= 2) found.Add("died");
        if (s.Blind >= 2) found.Add("blind");
        if (s.Loss is { PerHour: >= StandbyLoss.Much }) found.Add("drain");
        if (s.WakerKind.Length > 0) found.Add("wake");
        if (s.AfterMinutes == 0) found.Add("never");
        if (s.KeptBy is { Count: > 0 }) found.Add("kept");
        return found;
    }
}
