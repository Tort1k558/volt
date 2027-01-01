using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace Volt.Desktop.Infrastructure;

/// <summary>For design checks: words that do not fit where they stand. Looking at eighteen pages in two languages and several widths found them only by chance.</summary>
internal static class CutText
{
    public static List<string> Find(Visual root)
    {
        var found = new List<string>();
        Walk(root, found, (root as FrameworkElement)?.ActualWidth ?? 0);
        return [.. found.Distinct()];
    }

    /// <summary>Buttons that start something (their AutomationId begins with "Start") and lie below the edge of the window.</summary>
    public static IEnumerable<string> Below(FrameworkElement root)
    {
        var all = new List<ButtonBase>();
        Collect(root, all);
        return all.Select(b => (Id: System.Windows.Automation.AutomationProperties.GetAutomationId(b), Bottom: b.TransformToAncestor(root).Transform(new Point(0, b.ActualHeight)).Y))
            .Where(b => b.Id.StartsWith("Start", StringComparison.Ordinal) && b.Bottom > root.ActualHeight).Select(b => $"below {b.Bottom:0} of {root.ActualHeight:0}: {b.Id}");
    }
    private static void Collect(DependencyObject at, List<ButtonBase> all)
    {
        if (at is UIElement { IsVisible: false }) return;
        if (at is ButtonBase b) all.Add(b);
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Collect(VisualTreeHelper.GetChild(at, i), all);
    }

    /// <summary>How many words stand on the page: a page that shows nothing in a narrow window has far fewer than in a wide one.</summary>
    public static int Count(DependencyObject at)
    {
        if (at is UIElement { IsVisible: false }) return 0;
        int n = at is TextBlock t && Text(t).Trim().Length > 1 ? 1 : 0;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) n += Count(VisualTreeHelper.GetChild(at, i));
        return n;
    }

    private static void Walk(DependencyObject at, List<string> found, double width)
    {
        if (at is UIElement { IsVisible: false }) return;
        if (at is TextBlock t && Cut(t) is { } how) found.Add($"{how}: {Text(t).ReplaceLineEndings(" ")} [{Place(t)}]");
        if (at is Controls.RingGauge ring) found.AddRange(InRing(ring));
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Walk(VisualTreeHelper.GetChild(at, i), found, width);
    }

    internal static IEnumerable<string> InRing(Controls.RingGauge ring) => ring.Unfit().Select(u => $"broken {u.Needed:0} to {u.Room:0}: {u.Text} [RingGauge]");

    private static string Text(TextBlock t) => t.Text.Length > 0 ? t.Text : new TextRange(t.ContentStart, t.ContentEnd).Text;

    private static string? Cut(TextBlock t)
    {
        string text = Text(t).Trim();
        // Icons are letters of a font of their own.
        if (text.Length < 2 || t.ActualWidth <= 0 || t.FontFamily.Source.Contains("Icons", StringComparison.Ordinal)) return null;
        if (LayoutInformation.GetLayoutClip(t) is { } clip && (clip.Bounds.Width < t.ActualWidth - 2 || clip.Bounds.Height < t.ActualHeight - 2)) return "clipped";
        double Width(string s) => new FormattedText(s, CultureInfo.CurrentUICulture, t.FlowDirection, new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, Brushes.Black, 1).WidthIncludingTrailingWhitespace;
        if (t.TextWrapping != TextWrapping.NoWrap)
        {
            // Text that wraps always "fits", also in a column of single letters. A word broken in the middle gives it away; paths and codes may break.
            double word = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('.', ',', ':', '?', '!', '(', ')')).Where(w => w.Length is > 1 and < 20 && w.All(char.IsLetter)).Select(Width).DefaultIfEmpty(0).Max();
            return word > t.ActualWidth * 1.05 + 2 ? $"broken {word:0} to {t.ActualWidth:0}" : null;
        }
        double needed = Width(text);
        // The screen rounds letters to whole points, which makes a few of difference in a long word.
        return needed > t.ActualWidth * 1.05 + 2 ? $"cut {needed:0} to {t.ActualWidth:0}" : null;
    }

    /// <summary>What it stands in: a button without its word is worse than a long path in a table.</summary>
    private static string Place(DependencyObject at)
    {
        for (var up = VisualTreeHelper.GetParent(at); up is not null; up = VisualTreeHelper.GetParent(up))
            if (up is DataGridCell or DataGridColumnHeader or ButtonBase or TabItem or ListBoxItem or ComboBox or Expander or UserControl) return up.GetType().Name + (up is FrameworkElement { ToolTip: not null } ? ", tip" : "");
        return "window";
    }
}
