using System.Windows;
using System.Windows.Media;

namespace Volt.Desktop.Services;

/// <summary>
/// The colours of Volt in a contrast theme of Windows. Somebody who has chosen one can read just these colours, so no other is used;
/// what a colour says otherwise is also said by a word, a sign or a border.
/// </summary>
internal static class ContrastColors
{
    private static readonly string[] Backgrounds =
        ["Window", "Sidebar", "Surface", "SurfaceAlt", "ChartBackground", "SelectedNav", "Banner", "Hover", "Chip", "BarTrack", "BandFill", "AccentText",
         "Badge0", "Badge1", "Badge2", "Badge3", "OkBg", "WarnBg", "BadBg", "InfoBg", "NeutralBg"];
    private static readonly string[] Texts = ["Text", "MutedText", "Border", "BannerBorder", "Ok", "Warning", "Critical", "Band", "Line1"];
    private static readonly string[] Accents = ["Accent", "Record", "Line0", "Bar"];
    private static readonly string[] Faint = ["Grid", "Line3"];

    /// <param name="background">Colours of Windows; <paramref name="accent"/> is that of links, which is made for the background of windows.</param>
    public static Dictionary<string, Color> Map(Color background, Color text, Color accent, Color faint, Color highlight)
    {
        var map = new Dictionary<string, Color>();
        void Add(string[] keys, Color color) { foreach (string key in keys) map[key + "Brush"] = color; }
        Add(Backgrounds, background);
        Add(Texts, text);
        Add(Accents, accent);
        Add(Faint, faint);
        map["Line2Brush"] = highlight;
        return map;
    }

    public static ResourceDictionary Build()
    {
        var colors = new ResourceDictionary();
        foreach (var (key, color) in Map(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.HotTrackColor, SystemColors.GrayTextColor, SystemColors.HighlightColor))
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            colors[key] = brush;
        }
        // Focus frames and marks of what is selected. The other accent colours are left to the Fluent theme, which knows contrast themes itself.
        colors[SystemColors.AccentColorBrushKey] = colors["AccentBrush"];
        return colors;
    }
}
