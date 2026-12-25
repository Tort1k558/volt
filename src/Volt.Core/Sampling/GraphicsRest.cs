namespace Volt.Core.Sampling;

/// <summary>
/// Laptops switch their second, powerful graphics card off to save the battery. Asking it for its temperature wakes it or
/// keeps it awake, which costs 10 to 20 W. On battery it is therefore asked only while it works.
/// </summary>
public sealed class GraphicsRest
{
    /// <summary>So long without work, and the card is left alone for as long, so that it can fall asleep.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromSeconds(30), Pause = TimeSpan.FromSeconds(30);
    private TimeSpan? _workedAt, _pausedAt;
    private bool _slept;

    /// <param name="asleep">Windows has switched the card off.</param>
    /// <param name="load">Its last known load in percent; NaN when unknown.</param>
    /// <param name="needed">Something watches over its temperature, for example a load test.</param>
    /// <returns>True when the card may be asked now.</returns>
    public bool MayAsk(bool onBattery, bool asleep, double load, bool needed, TimeSpan now)
    {
        if (!onBattery || needed) { (_workedAt, _pausedAt, _slept) = (now, null, false); return true; }
        if (asleep) { (_pausedAt, _slept) = (null, true); return false; }
        // It has just been woken by somebody else.
        if (_slept) { (_slept, _workedAt) = (false, now); return true; }
        if (_pausedAt is { } since)
        {
            if (now - since < Pause) return false;
            // One question: does it work by now? The answer is seen the next time.
            (_pausedAt, _workedAt) = (null, now - Idle + TimeSpan.FromSeconds(3));
            return true;
        }
        if (load > 1) _workedAt = now;
        if (now - (_workedAt ??= now) < Idle) return true;
        _pausedAt = now;
        return false;
    }
}
