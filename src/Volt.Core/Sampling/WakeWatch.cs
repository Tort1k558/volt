namespace Volt.Core.Sampling;

/// <summary>
/// After sleep some sensors of the processor and the board stay silent until the program is started again. Decides when it
/// is time to open them anew: only after a sleep, only when something is missing, and not again and again.
/// </summary>
public sealed class WakeWatch
{
    /// <summary>Waiting time before each attempt. Right after waking up much answers late.</summary>
    internal static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(5)];
    private static readonly TimeSpan LeastSleep = TimeSpan.FromSeconds(5);
    private TimeSpan? _asleep, _since;
    private int _tries;

    /// <param name="clock">Time that goes on during sleep.</param>
    /// <param name="awake">Time that stands still during sleep.</param>
    /// <returns>True when the PC has slept since the last call.</returns>
    public bool Woke(TimeSpan clock, TimeSpan awake)
    {
        var asleep = clock - awake;
        bool woke = _asleep is { } before && asleep - before >= LeastSleep;
        _asleep = asleep;
        if (woke) (_since, _tries) = (awake, 0);
        return woke;
    }

    /// <param name="missing">Sensors that worked before the sleep and do not now.</param>
    public bool OpenAnew(bool missing, TimeSpan awake)
    {
        if (_since is not { } since || awake - since < Waits[_tries]) return false;
        if (!missing) { _since = null; return false; } // all is well again
        _since = ++_tries < Waits.Length ? awake : null;
        return true;
    }
}
