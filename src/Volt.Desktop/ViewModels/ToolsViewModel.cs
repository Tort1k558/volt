using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed record ToolLink(string Key, RelayCommand Open)
{
    public string Title => Loc.T(Key) + "  ›";
}

/// <summary>One tool: what it is for, and the page that does it.</summary>
public sealed record ToolTile(string Key, string Glyph, string BrushKey, string BadgeKey, RelayCommand Open, IReadOnlyList<ToolLink> More)
{
    public string Title => Loc.T("tool." + Key);
    public string Text => Loc.T($"tool.{Key}.text");
}

/// <summary>Start page of the "Tools" section: tiles named after what the user wants to do.</summary>
public sealed class ToolsViewModel(MainViewModel main) : PageViewModel(main)
{
    private List<ToolTile>? _tiles;
    public List<ToolTile> Tiles => _tiles ??= Create();

    private List<ToolTile> Create()
    {
        RelayCommand Go(PageViewModel page) => new(() => Main.Navigate(page));
        return
        [
            new("stability", "\uE73E", "Line2Brush", "Badge2Brush", Go(Main.Stress), [new("nav.memory", Go(Main.Memory))]),
            new("gpu", "\uE7F4", "Line1Brush", "Badge1Brush", Go(Main.Overclock), []),
            new("speed", "\uEC4A", "Line0Brush", "Badge0Brush", Go(Main.Benchmark), [new("nav.latency", Go(Main.Latency))]),
            new("space", "\uEDA2", "Line3Brush", "Badge3Brush", Go(Main.Space), [new("nav.cleaner", Go(Main.Cleaner))]),
            new("windows", "\uE90F", "Line0Brush", "Badge0Brush", Go(Main.Optimization), []),
            new("noise", "\uE767", "Line2Brush", "Badge2Brush", Go(Main.Fans), []),
        ];
    }

    public override void OnLanguageChanged()
    {
        _tiles = null;
        base.OnLanguageChanged();
    }
}
