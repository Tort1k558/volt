namespace Volt.Core.Sampling;

public enum GuardAnswer { GoOn, TooHot, SensorLost }

/// <summary>
/// Watches the temperature during a load. A limit is worth nothing when the sensor falls silent, so a temperature that was
/// known and is gone ends the load as well. Without any sensor from the beginning the user has been told so, and it runs.
/// The same goes for a sensor that answers nonsense or always the same.
/// </summary>
/// <param name="stuck">
/// A load that heats: after this time without any change the sensor is not believed. Null for short loads, which may begin and end
/// at the same temperature.
/// </param>
public sealed class TemperatureGuard(double limit, TimeSpan silence, TimeSpan? stuck = null)
{
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan Stuck = TimeSpan.FromSeconds(60);
    private TimeSpan? _lastKnown, _sameSince;
    private double _value;
    private bool _moved, _fine;

    /// <param name="elapsed">Running time without sleep.</param>
    public GuardAnswer Check(double? celsius, TimeSpan elapsed)
    {
        if (celsius is { } t && double.IsFinite(t))
        {
            if (t >= limit) { _lastKnown = elapsed; return GuardAnswer.TooHot; }
            // No part of a running PC is that cold: the sensor is there and says nothing.
            if (t <= 0) return elapsed - (_lastKnown ??= elapsed) >= silence ? GuardAnswer.SensorLost : GuardAnswer.GoOn;
            _lastKnown = elapsed;
            _fine |= t != Math.Round(t);
            if (_sameSince is null || t != _value)
            {
                _moved |= _sameSince is not null;
                (_value, _sameSince) = (t, elapsed);
            }
            // From rest to full load every temperature moves. Later one that is told in whole degrees may rightly stand still for
            // minutes, one with decimals never does.
            return stuck is { } most && (!_moved || _fine) && elapsed - _sameSince >= most ? GuardAnswer.SensorLost : GuardAnswer.GoOn;
        }
        return _lastKnown is { } last && elapsed - last >= silence ? GuardAnswer.SensorLost : GuardAnswer.GoOn;
    }
}
