using Volt.Desktop.Controls;

namespace Volt.Tests;

/// <summary>The words on the frame-time chart ran into each other, into the test run and over the right edge.</summary>
public class ChartMarksTests
{
    private const double Left = 64, Minutes = 600_000;
    private static double Width(string text) => text.Length == 1 ? 8 : 8 + (text.Length - 1) * 6.5;

    private static List<ChartBand> Bands(int count, string word)
    {
        var random = new Random(count);
        List<ChartBand> all = [.. Enumerable.Range(0, count).Select(i => random.NextDouble() * Minutes).Select((at, i) => new ChartBand(at, at + (i % 9 == 4 ? 700 : 0), word, i % 9 != 4))];
        all.Add(new(120_000, 210_000, "Test run 1", false, Note: true));
        return all;
    }

    [Theory]
    [InlineData(1), InlineData(2), InlineData(5), InlineData(26), InlineData(200)]
    public void Labels_never_overlap_and_are_never_cut(int count)
    {
        foreach (string word in new[] { "stutter", "рывок", "A very long name of an event from the log of Windows" })
            foreach (double plot in new[] { 300.0, 390, 745, 1300 })
            {
                var bands = Bands(count, word);
                double Pixel(double x) => Left + x / Minutes * plot;
                var (marks, legend) = ChartMarks.Arrange(bands, 0, Minutes, Pixel, Width, Left, Left + plot);
                Assert.NotEmpty(marks);
                Assert.All(marks, m => Assert.True(m.X >= Left && m.X + m.Width <= Left + plot, $"{word} {plot}: {m}"));
                var order = marks.OrderBy(m => m.X).ToList();
                for (int i = 1; i < order.Count; i++) Assert.True(order[i].X >= order[i - 1].X + order[i - 1].Width, $"{order[i - 1]} {order[i]}");
                // No line of another event runs through a word.
                foreach (var m in marks.Where(m => m.Text.Length > 1))
                    Assert.DoesNotContain(bands.Where(b => !m.Text.EndsWith(b.Label, StringComparison.Ordinal)).SelectMany(b => new[] { Pixel(b.From), Pixel(b.To) }), x => x > m.X && x < m.X + m.Width);
                // A test run must not look like one more of them.
                Assert.True(marks.Count(m => m.Text[0] == '\u25BC') <= count);
                // What is there again and again is explained once, and not on the chart.
                if (count > 1) { Assert.Equal("▼ " + word, Assert.Single(legend).Text); Assert.DoesNotContain(marks, m => m.Text.Contains(word)); }
                else Assert.Empty(legend);
            }
    }

    [Fact]
    public void A_single_event_has_its_word_also_at_the_right_edge()
    {
        foreach (double at in new[] { 5_000.0, 300_000, 598_000 })
        {
            var (marks, _) = ChartMarks.Arrange([new(at, at, "stutter", true)], 0, Minutes, x => Left + x / Minutes * 400, Width, Left, Left + 400);
            Assert.Equal("▼ stutter", Assert.Single(marks).Text);
        }
    }

    [Fact]
    public void Who_points_at_a_marker_is_told_what_it_is()
    {
        ChartBand[] bands = [new(1000, 1000, "stutter", true), new(0, 90_000, "Test run 1", false, Note: true)];
        Assert.Equal("stutter", ChartMarks.At(bands, 1300, 500));
        Assert.Equal("Test run 1", ChartMarks.At(bands, 40_000, 500));
        Assert.Equal("", ChartMarks.At(bands, 200_000, 500));
    }
}
