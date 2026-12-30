namespace Volt.Windows.Frames;

/// <summary>
/// On some systems (reported for Windows 11 26H2) PresentMon starts and never tells of a single frame as long as it follows them to
/// the screen. Without that it works, but knows neither the time of the graphics card nor the delay to the screen. Nobody can say
/// beforehand where this happens, so it is tried when there is silence, and taken back when that does not help: perhaps nothing moves.
/// </summary>
internal sealed class SilenceWatch
{
    internal const double First = 15, Trial = 15, Again = 120;
    private double _wait = First;

    /// <summary>True while frames are not followed to the screen.</summary>
    public bool Plain { get; private set; }

    internal const double Quiet = 60, Longest = 600;
    private double _quiet = Quiet;

    /// <summary>Frames arrive: the next silence is looked at soon again.</summary>
    public void Works() => _quiet = Quiet;

    /// <summary>
    /// PresentMon sometimes goes on running and tells of no frame any more, after the monitor was off for example (CapFrameX #395); only a
    /// new start helps. But where nothing moves on the screen there is nothing to tell, so it is tried less and less often.
    /// </summary>
    /// <param name="seconds">Since the last frame, or since the last start when that was later.</param>
    /// <returns>True when it has to be started anew, in the way that has worked.</returns>
    public bool Stalled(double seconds)
    {
        if (seconds < _quiet) return false;
        _quiet = Math.Min(_quiet * 2, Longest);
        return true;
    }

    /// <summary>Frames arrive without following them. Whether they do with it as well shows only now that something is there to be told of.</summary>
    public void TryFully() => (Plain, _wait) = (false, First);

    /// <summary>Takes the last switch back.</summary>
    public void Keep() => Plain = !Plain;

    /// <param name="seconds">Since PresentMon was started the last time.</param>
    /// <param name="heard">Whether it has told of any frame of any program since then.</param>
    /// <returns>True when it has to be started anew in the other way.</returns>
    public bool Switch(double seconds, bool heard)
    {
        if (heard || seconds < (Plain ? Trial : _wait)) return false;
        if (Plain) _wait = Again;
        Plain = !Plain;
        return true;
    }
}
