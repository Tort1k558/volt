using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Volt.Desktop.Infrastructure;
using Volt.Core.Localization;
using Volt.Windows.Inventory;

namespace Volt.Desktop.Controls;

/// <summary>
/// Folder contents as nested tiles: the area is the size, and a subfolder is drawn inside its folder. A click selects,
/// a double click opens the folder.
/// </summary>
public sealed class Treemap : FrameworkElement
{
    private const int Levels = 4;
    private const double Header = 18, MinSide = 5;
    private static readonly string[] Palette = ["Line0Brush", "Line3Brush", "Line2Brush", "Line1Brush", "WarningBrush"];
    private readonly List<(Rect Area, SpaceNode Node)> _tiles = [];
    private SpaceNode? _hover;

    private static FrameworkPropertyMetadata Render() => new(null, FrameworkPropertyMetadataOptions.AffectsRender);
    public static readonly DependencyProperty RootProperty = DependencyProperty.Register(nameof(Root), typeof(SpaceNode), typeof(Treemap), Render());
    public static readonly DependencyProperty HighlightProperty = DependencyProperty.Register(nameof(Highlight), typeof(SpaceNode), typeof(Treemap), Render());
    public static readonly DependencyProperty SelectCommandProperty = DependencyProperty.Register(nameof(SelectCommand), typeof(ICommand), typeof(Treemap));
    public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(nameof(OpenCommand), typeof(ICommand), typeof(Treemap));

    public SpaceNode? Root { get => (SpaceNode?)GetValue(RootProperty); set => SetValue(RootProperty, value); }
    public SpaceNode? Highlight { get => (SpaceNode?)GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); }
    public ICommand? SelectCommand { get => (ICommand?)GetValue(SelectCommandProperty); set => SetValue(SelectCommandProperty, value); }
    public ICommand? OpenCommand { get => (ICommand?)GetValue(OpenCommandProperty); set => SetValue(OpenCommandProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        _tiles.Clear();
        var area = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(Brushes.Transparent, null, area); // keeps empty places clickable
        if (Root is null || area.Width < 20 || area.Height < 20) return;
        Draw(dc, Root, area, 0, null);
        if (Highlight is not null && _tiles.FirstOrDefault(t => t.Node == Highlight) is { Node: not null } tile)
            dc.DrawRectangle(null, new Pen((Brush)FindResource("TextBrush"), 2), Rect.Inflate(tile.Area, -1, -1));
    }

    private void Draw(DrawingContext dc, SpaceNode folder, Rect area, int level, Brush? color)
    {
        var children = folder.Children;
        if (children.Count == 0 || folder.Bytes <= 0) return;
        double scale = area.Width * area.Height / folder.Bytes;
        int index = 0;
        foreach (var (rect, node) in Squarify(children, area, scale))
        {
            var brush = color ?? (Brush)FindResource(Palette[index % Palette.Length]);
            index++;
            if (rect.Width < MinSide || rect.Height < MinSide) continue;
            var tile = new Rect(rect.X + 0.5, rect.Y + 0.5, Math.Max(0, rect.Width - 1), Math.Max(0, rect.Height - 1));
            _tiles.Add((tile, node));
            dc.PushOpacity(node.Folder ? 0.16 + level * 0.05 : 0.5);
            dc.DrawRoundedRectangle(brush, null, tile, 3, 3);
            dc.Pop();
            bool labelled = tile.Width > 54 && tile.Height > Header + 2;
            if (labelled) Label(dc, node, tile);
            if (node.Folder && level + 1 < Levels && tile.Height > Header + 14 && tile.Width > 24)
                Draw(dc, node, new Rect(tile.X + 3, tile.Y + Header, tile.Width - 6, tile.Height - Header - 3), level + 1, brush);
        }
    }

    private void Label(DrawingContext dc, SpaceNode node, Rect tile)
    {
        string size = ValueFormatter.Bytes(node.Bytes, Loc.Instance.Localizer.Culture);
        var text = new FormattedText($"{node.Name}  {size}", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable Text, Segoe UI"), 11,
            (Brush)FindResource("TextBrush"), VisualTreeHelper.GetDpi(this).PixelsPerDip)
        { MaxTextWidth = tile.Width - 10, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(text, new Point(tile.X + 5, tile.Y + 2));
    }

    /// <summary>Squarified layout: rows of tiles whose sides are as equal as possible.</summary>
    private static IEnumerable<(Rect, SpaceNode)> Squarify(IReadOnlyList<SpaceNode> nodes, Rect area, double scale)
    {
        int start = 0;
        while (start < nodes.Count && area.Width >= 1 && area.Height >= 1)
        {
            double side = Math.Min(area.Width, area.Height), sum = 0, best = double.MaxValue;
            int end = start;
            for (; end < nodes.Count; end++)
            {
                double next = sum + nodes[end].Bytes * scale;
                double thick = next / side, first = nodes[start].Bytes * scale / thick, last = nodes[end].Bytes * scale / thick;
                double worst = Math.Max(Ratio(first, thick), Ratio(last, thick));
                if (worst > best) break;
                best = worst;
                sum = next;
            }
            double thickness = Math.Min(sum / side, Math.Max(area.Width, area.Height)), offset = 0;
            bool vertical = area.Width >= area.Height;
            for (int i = start; i < end; i++)
            {
                double length = nodes[i].Bytes * scale / Math.Max(thickness, 1e-9);
                yield return (vertical ? new Rect(area.X, area.Y + offset, thickness, length) : new Rect(area.X + offset, area.Y, length, thickness), nodes[i]);
                offset += length;
            }
            area = vertical ? new Rect(area.X + thickness, area.Y, Math.Max(0, area.Width - thickness), area.Height)
                : new Rect(area.X, area.Y + thickness, area.Width, Math.Max(0, area.Height - thickness));
            start = Math.Max(end, start + 1);
        }
        static double Ratio(double a, double b) => a <= 0 || b <= 0 ? double.MaxValue : Math.Max(a / b, b / a);
    }

    /// <summary>The innermost tile: nested tiles are added after the folder that contains them.</summary>
    private SpaceNode? Hit(Point p)
    {
        for (int i = _tiles.Count - 1; i >= 0; i--)
            if (_tiles[i].Area.Contains(p)) return _tiles[i].Node;
        return null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Hit(e.GetPosition(this)) is not { } node) return;
        if (e.ClickCount == 2) OpenCommand?.Execute(node.Folder ? node : node.Parent);
        else SelectCommand?.Execute(node);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var node = Hit(e.GetPosition(this));
        if (node == _hover) return;
        _hover = node;
        ToolTip = node is null ? null : $"{node.Path}\n{ValueFormatter.Bytes(node.Bytes, Loc.Instance.Localizer.Culture)}";
    }
}
