namespace Volt.Desktop.Services;

/// <summary>A rectangle in real pixels of the desktop, which may begin left of or above zero.</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool Covers(PixelRect o) => Left <= o.Left && Top <= o.Top && Right >= o.Right && Bottom >= o.Bottom;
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
