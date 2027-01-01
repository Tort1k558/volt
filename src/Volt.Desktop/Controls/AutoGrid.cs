using System.Windows;
using System.Windows.Controls.Primitives;

namespace Volt.Desktop.Controls;

/// <summary>Equal cells in as many columns as fit: three cards side by side in a small window broke their titles in the middle of a word.</summary>
public sealed class AutoGrid : UniformGrid
{
    public double MinColumnWidth { get; set; } = 200;
    public int MaxColumns { get; set; } = 3;

    protected override Size MeasureOverride(Size constraint)
    {
        int columns = double.IsInfinity(constraint.Width) ? MaxColumns : Math.Clamp((int)(constraint.Width / MinColumnWidth), 1, MaxColumns);
        // No card left over in the last row, where another number of columns avoids it. With seven cards none does, and they
        // stood in one column over the whole width.
        for (int fewer = columns; fewer > 1; fewer--)
            if (InternalChildren.Count % fewer == 0) { columns = fewer; break; }
        if (Columns != columns) Columns = columns;
        return base.MeasureOverride(constraint);
    }
}
