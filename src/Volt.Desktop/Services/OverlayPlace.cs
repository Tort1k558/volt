namespace Volt.Desktop.Services;

/// <summary>A rectangle in real pixels of the desktop, which may begin left of or above zero.</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool Covers(PixelRect o) => Left <= o.Left && Top <= o.Top && Right >= o.Right && Bottom >= o.Bottom;
}

/// <summary>What to do about a game that covers the overlay.</summary>
public enum CoverStep { None, MoveAway, Tell, ComeBack }

/// <summary>Asked once a second whether the game hides the overlay. A moment of it, as while a game changes its mode, does not count.</summary>
public sealed class CoverWatch
{
    private const int Lasting = 3;
    private int _covered, _free, _program;
    private bool _told;
    /// <summary>The overlay is on another monitor for as long as this lasts.</summary>
    public bool Away { get; private set; }

    /// <param name="covers">Null = not known, which changes nothing.</param>
    /// <param name="program">The process it is about; another one is told anew.</param>
    public CoverStep Look(bool? covers, bool otherMonitor, int program = 0)
    {
        if (covers is not { } hidden) return CoverStep.None;
        if (program != _program) (_program, _covered, _told) = (program, 0, false);
        (_covered, _free) = hidden ? (_covered + 1, 0) : (0, _free + 1);
        if (Away && (_free >= Lasting || !otherMonitor)) { Away = false; return CoverStep.ComeBack; }
        if (_covered < Lasting || Away) return CoverStep.None;
        if (otherMonitor) { Away = true; return CoverStep.MoveAway; }
        if (_told) return CoverStep.None;
        _told = true;
        return CoverStep.Tell;
    }
}

/// <summary>Where the overlay belongs: in a corner of the monitor the game is on.</summary>
public static class OverlayPlace
{
    /// <param name="monitor">The whole monitor.</param>
    /// <param name="work">The monitor without the task bar.</param>
    /// <param name="game">Window of the game; null when none runs. One that fills the monitor hides the task bar too.</param>
    /// <param name="corner">0 = top left, 1 = top right, 2 = bottom left, 3 = bottom right.</param>
    public static (int X, int Y) Compute(PixelRect monitor, PixelRect work, PixelRect? game, int width, int height, int corner, int margin)
    {
        var area = game is { } g && g.Covers(monitor) ? monitor : work;
        int x = corner is 1 or 3 ? area.Right - width - margin : area.Left + margin;
        int y = corner is 2 or 3 ? area.Bottom - height - margin : area.Top + margin;
        // An overlay larger than the screen shows its beginning.
        return (Math.Max(area.Left, x), Math.Max(area.Top, y));
    }

    /// <summary>
    /// How much larger than usual the overlay has to be on this monitor: the same share of the picture as at 1080p. What Windows enlarges
    /// already is not enlarged again, and nothing gets smaller than Windows would show it.
    /// </summary>
    /// <param name="scaling">1.5 = Windows shows everything at 150 %.</param>
    public static double AutoSize(PixelRect monitor, double scaling) => Math.Clamp(Math.Min(monitor.Width, monitor.Height) / 1080.0 / Math.Max(1, scaling), 1, 3);

    /// <summary>The largest monitor the game is not on; -1 when there is only one.</summary>
    public static int Other(IReadOnlyList<PixelRect> monitors, PixelRect game)
    {
        int best = -1;
        for (int i = 0; i < monitors.Count; i++)
            if (monitors[i] != game && (best < 0 || (long)monitors[i].Width * monitors[i].Height > (long)monitors[best].Width * monitors[best].Height)) best = i;
        return best;
    }

    /// <summary>One bar for each pixel at most: with several frames to a pixel the slowest, so that no stutter disappears.</summary>
    public static double[] Bars(double[] frames, int most)
    {
        if (frames.Length <= most) return frames;
        var bars = new double[most];
        for (int i = 0; i < frames.Length; i++)
        {
            int at = (int)((long)i * most / frames.Length);
            bars[at] = Math.Max(bars[at], frames[i]);
        }
        return bars;
    }
}
