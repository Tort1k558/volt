namespace Volt.Desktop.Controls;

/// <param name="Text">A symbol, or a symbol with its word.</param>
public sealed record ChartMark(double X, double Width, string Text, bool Critical);

/// <summary>
/// Where the symbols and words of events stand on a chart. What happens again and again is explained once beside the title; a word is
/// written out only for what happens once, and only where no other event crosses it. Everything else is named when somebody points at it.
/// </summary>
public static class ChartMarks
{
    private const double Gap = 3;

    /// <param name="toPixel">Place of a moment on the chart.</param>
    /// <param name="width">Width of a text.</param>
    /// <param name="left">Edges of the plot; nothing is cut there.</param>
    public static (List<ChartMark> Marks, List<(string Text, bool Critical)> Legend) Arrange(IEnumerable<ChartBand> bands, double from, double to, Func<double, double> toPixel, Func<string, double> width, double left, double right)
    {
        var seen = bands.Where(b => b.To >= from && b.From <= to).OrderBy(b => b.From).ToList();
        var groups = seen.GroupBy(b => b.Label).ToList();
        // One kind of event has one symbol, although two stutters in a row last a moment and one does not.
        var symbols = groups.ToDictionary(g => g.Key, g => g.Any(b => b.Note) ? "\u25C6" : g.Any(b => b.Point) ? "\u25BC" : "\u26A0"); // what the user has marked is no stutter
        var often = groups.Where(g => g.Count() > 1).OrderByDescending(g => g.Count()).ToList();
        var marks = new List<ChartMark>();
        bool Free(double x, double w) => x >= left && x + w <= right && marks.All(m => x >= m.X + m.Width + 1 || x + w + 1 <= m.X);
        double Start(ChartBand b) => Math.Max(left, toPixel(b.From));
        bool Put(ChartBand b, string text)
        {
            double w = width(text), at = Start(b);
            foreach (double x in new[] { at + Gap, at - Gap - w })
            {
                if (!Free(x, w)) continue;
                // The edges of other events must not run through a word.
                if (text.Length > 1 && seen.Any(o => o != b && new[] { toPixel(o.From), toPixel(o.To) }.Any(e => e > x - Gap && e < x + w + Gap))) continue;
                marks.Add(new(x, w, text, b.Critical));
                return true;
            }
            return false;
        }
        // What is there once is rarer than the many, so it chooses first.
        foreach (var b in groups.Where(g => g.Count() == 1).Select(g => g.Single()))
            if (!Put(b, symbols[b.Label] + " " + b.Label)) Put(b, symbols[b.Label]);
        foreach (var b in seen.Where(b => often.Any(g => g.Key == b.Label))) Put(b, symbols[b.Label]);
        return (marks, [.. often.Select(g => (symbols[g.Key] + " " + g.Key, g.Any(b => b.Critical)))]);
    }

    /// <summary>What happened at this moment, or as near to it as somebody can point; "" for nothing.</summary>
    public static string At(IEnumerable<ChartBand> bands, double x, double near)
    {
        var hit = bands.Where(b => x >= b.From - near && x <= b.To + near).ToList();
        // A stutter inside a test run is what is meant.
        var points = hit.Where(b => b.To - b.From <= near * 2).ToList();
        return string.Join(", ", (points.Count > 0 ? points : hit).Select(b => b.Label).Distinct().Take(2));
    }
}
