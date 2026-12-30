namespace Volt.Desktop.Services;

/// <summary>How the tiles of the panel share a window of any shape: a monitor, an upright one, or a strip of 1920 × 480 in the case.</summary>
public static class PanelLayout
{
    /// <summary>Around and inside of a tile, in units of the window.</summary>
    public const double Around = 12, Across = 32, Down = 22;
    /// <summary>"4.85 GHz" needs so many times the size of its letters.</summary>
    private const double WidthOfText = 4.7;
    /// <summary>Title, number and bar together, in sizes of the number.</summary>
    private const double HeightOfAll = 2.05;

    /// <summary>The number of columns with which the numbers get largest, and their size.</summary>
    public static (int Columns, double Letters) Fit(int tiles, double width, double height)
    {
        var best = (Columns: 1, Letters: 0.0);
        for (int columns = 1; columns <= Math.Max(1, tiles); columns++)
        {
            int rows = (int)Math.Ceiling(Math.Max(1, tiles) / (double)columns);
            double letters = Math.Min((width / columns - Around - Across) / WidthOfText, (height / rows - Around - Down) / HeightOfAll);
            if (letters > best.Letters + 0.01) best = (columns, letters);
        }
        return (best.Columns, Math.Clamp(best.Letters, 12, 200));
    }

    /// <summary>"left,top,right,bottom" from the settings; null when it is nothing or no longer lies on any monitor.</summary>
    public static PixelRect? Place(string saved, IReadOnlyList<PixelRect> monitors)
    {
        var n = saved.Split(',').Select(x => int.TryParse(x, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : (int?)null).ToList();
        if (n.Count != 4 || n.Contains(null)) return null;
        var r = new PixelRect(n[0]!.Value, n[1]!.Value, n[2]!.Value, n[3]!.Value);
        (int x, int y) = ((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        return r.Width >= 100 && r.Height >= 80 && monitors.Any(m => x >= m.Left && x < m.Right && y >= m.Top && y < m.Bottom) ? r : null;
    }

    /// <summary>
    /// What to remember of a window that is being closed. When the monitor of its last place is gone, Windows has moved it, and nobody
    /// has chosen where it is now; a place the user drags it to is remembered at once.
    /// </summary>
    public static string Keep(string saved, PixelRect here, IReadOnlyList<PixelRect> monitors) => saved.Length > 0 && Place(saved, monitors) is null && Place(saved, [new(-100_000, -100_000, 100_000, 100_000)]) is not null ? saved : Text(here);

    /// <param name="name">Class of the window in front. The desktop is one too, and lies below everything else.</param>
    /// <param name="alwaysOnTop">Such a window is above the panel anyway.</param>
    public static bool GoesBelow(string name, bool alwaysOnTop) => !alwaysOnTop && name is not ("Progman" or "WorkerW" or "Shell_TrayWnd");

    /// <summary>The monitor this place lies on; -1 = none that is there.</summary>
    public static int On(PixelRect place, IReadOnlyList<PixelRect> monitors)
    {
        (int x, int y) = ((place.Left + place.Right) / 2, (place.Top + place.Bottom) / 2);
        for (int i = 0; i < monitors.Count; i++) if (x >= monitors[i].Left && x < monitors[i].Right && y >= monitors[i].Top && y < monitors[i].Bottom) return i;
        return -1;
    }

    /// <summary>
    /// Whether the panel comes back by itself. Not when Volt starts unseen in the tray, unless that is wanted; and not while the monitor it
    /// belongs to is off, for then it would lie on the one people work on. It waits for the next start.
    /// </summary>
    public static bool ComesBack(bool wasOpen, bool inTray, bool alsoInTray, string saved, IReadOnlyList<PixelRect> monitors) =>
        wasOpen && (!inTray || alsoInTray) && (saved.Length == 0 || Place(saved, monitors) is not null);

    public static string Text(PixelRect r) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{r.Left},{r.Top},{r.Right},{r.Bottom}");
}
