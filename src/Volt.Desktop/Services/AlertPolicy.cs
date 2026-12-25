namespace Volt.Desktop.Services;

/// <summary>
/// Decides whether something is worth a notification. Whoever is told the same every few minutes switches notifications off
/// and misses the one that matters.
/// </summary>
internal sealed class AlertPolicy
{
    /// <summary>Processors jump over a limit for a moment all the time; only what lasts is heat.</summary>
    public static readonly TimeSpan Lasting = TimeSpan.FromSeconds(10);
    /// <summary>So long it must have been quiet before the next time counts as a new one.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(1);
    /// <summary>Not more often than this, even when it begins anew.</summary>
    public static readonly TimeSpan Apart = TimeSpan.FromMinutes(10);
    /// <summary>What simply stays as it is, for example a processor made to run at its limit.</summary>
    public static readonly TimeSpan Reminder = TimeSpan.FromHours(2);

    private sealed class State { public DateTime? Since, LastHit, Told; public bool Known; }
    private readonly Dictionary<string, State> _states = [];
    private State Of(string key) => _states.TryGetValue(key, out var s) ? s : _states[key] = new();

    /// <summary>A value above its limit, asked again and again. True when the user should be told now.</summary>
    public bool Lasts(string key, bool hit, DateTime now)
    {
        var s = Of(key);
        if (!hit)
        {
            s.Since = null;
            if (s.LastHit is { } last && now - last >= Quiet) s.Known = false;
            return false;
        }
        s.LastHit = now;
        s.Since ??= now;
        if (now - s.Since < Lasting || now - s.Told < (s.Known ? Reminder : Apart)) return false;
        (s.Known, s.Told) = (true, now);
        return true;
    }

    /// <summary>A single event or a lasting state. True the first time and then after <paramref name="again"/>.</summary>
    public bool Now(string key, TimeSpan again, DateTime now)
    {
        var s = Of(key);
        if (now - s.Told < again) return false;
        s.Told = now;
        return true;
    }

    /// <summary>Corrected errors can come by the thousand and all say the same; a reset of the graphics driver is news each time.</summary>
    public static TimeSpan EventsApart(string rule) => rule switch
    {
        "winlog.whea-corrected" => TimeSpan.FromHours(6),
        "winlog.disk-error" => TimeSpan.FromHours(1),
        _ => Apart,
    };
}
