namespace Volt.Core.Sampling;

public enum GuardAnswer { GoOn, TooHot, SensorLost }

/// <summary>
/// Watches the temperature during a load. A limit is worth nothing when the sensor falls silent, so a temperature that was
/// known and is gone ends the load as well. Without any sensor from the beginning the user has been told so, and it runs.
/// </summary>
public sealed class TemperatureGuard(double limit, TimeSpan silence)
{
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(10);
    private TimeSpan? _lastKnown;

    /// <param name="elapsed">Running time without sleep.</param>
    public GuardAnswer Check(double? celsius, TimeSpan elapsed)
    {
        if (celsius is { } t && double.IsFinite(t))
        {
            _lastKnown = elapsed;
            return t >= limit ? GuardAnswer.TooHot : GuardAnswer.GoOn;
        }
        return _lastKnown is { } last && elapsed - last >= silence ? GuardAnswer.SensorLost : GuardAnswer.GoOn;
    }
}
