using System.Text;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

/// <summary>One short line on the card of a part: whether it is all right and as fast as it can be.</summary>
public sealed record PartNote(HealthLevel Level, string Text, string? Tip) : SpokenRecord
{
    public string Kind => Level switch { HealthLevel.Ok => "ok", HealthLevel.Info => "info", HealthLevel.Warning => "warn", HealthLevel.Problem => "bad", _ => "none" };
    public string Glyph => Level switch { HealthLevel.Ok => "\uE73E", HealthLevel.Info => "\uE946", HealthLevel.Warning => "\uE7BA", HealthLevel.Problem => "\uEA39", _ => "\uE9CE" };
}

/// <summary>Brings the findings of the health check to the parts they are about.</summary>
internal static class PartNotes
{
    /// <summary>"ram", "gpu:name", "disk:number", "display:place", "battery", "os", or "" when it is about none of the parts.</summary>
    public static string PartOf(HealthItem i) => i.Subject.Length > 0 ? i.Subject
        : i.Key.StartsWith("ram.", StringComparison.Ordinal) ? "ram"
        : i.Key.StartsWith("pcie.", StringComparison.Ordinal) || i.Key == "gpudriver.none" ? "gpu:" + i.Args[0]
        : i.Key == "power.battery" || i.Key.StartsWith("battery.", StringComparison.Ordinal) ? "battery"
        : i.Key == "power.saver" ? "os" : "";

    /// <summary>Key of the section on the page that shows the part.</summary>
    public static string SectionOf(HealthItem i) => PartOf(i).Split(':')[0] is "disk" ? "storage" : PartOf(i).Split(':')[0];

    private static int Order(HealthItem i) => i.Level switch { HealthLevel.Problem => 0, HealthLevel.Warning => 1, HealthLevel.Info => 2, HealthLevel.NotChecked => 3, _ => 4 };

    /// <summary>The two most important lines. A part nothing is known about gets none: silence must not look like "fine".</summary>
    public static List<PartNote> For(string part, IEnumerable<HealthItem> items) => part.Length == 0 ? [] : items
        .Where(i => PartOf(i) == part && Loc.Instance.Localizer.Has("fit." + i.Key)).OrderBy(Order).Take(2)
        .Select(i => new PartNote(i.Level, Loc.F("fit." + i.Key, Volt.Core.Localization.ArgText.Show(i.Args, Loc.Instance.Localizer.Culture)), TipOf(i))).ToList();

    private static string? TipOf(HealthItem i)
    {
        if (i.Level == HealthLevel.Ok) return null;
        var row = new HealthRow(i);
        return $"{row.Detail}\n{row.Advice}".Trim() is { Length: > 0 } text ? text : null;
    }

    /// <summary>What needs explaining on the page of a part, with the way to put it right.</summary>
    public static List<HealthRow> Findings(string section, IEnumerable<HealthItem> items) =>
        items.Where(i => i.Level != HealthLevel.Ok && SectionOf(i) == section).OrderBy(Order).Select(i => new HealthRow(i)).ToList();

    /// <summary>The PC in a few lines, short enough for a chat. What is not as it should be stands behind the part.</summary>
    public static string Brief(IEnumerable<(InfoRow Row, IReadOnlyList<PartNote> Notes)> parts, string version)
    {
        var text = new StringBuilder();
        foreach (var (row, notes) in parts)
        {
            text.Append(row.Name).Append(": ").Append(row.Value);
            var told = notes.Where(n => n.Level is HealthLevel.Problem or HealthLevel.Warning or HealthLevel.Info).Select(n => n.Text).ToList();
            if (told.Count > 0) text.Append(" [").Append(string.Join("; ", told)).Append(']');
            text.AppendLine();
        }
        return text.Append("Volt ").Append(version).ToString();
    }
}
