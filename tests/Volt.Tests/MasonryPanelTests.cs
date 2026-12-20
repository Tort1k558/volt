using System.Windows;
using System.Windows.Controls;
using Volt.Desktop.Controls;

namespace Volt.Tests;

public class MasonryPanelTests
{
    [Fact]
    public void Short_cards_fill_the_shortest_column()
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try
            {
                var panel = new MasonryPanel { MinColumnWidth = 200, MaxColumns = 3 };
                foreach (double h in new[] { 300.0, 50, 50, 50 }) panel.Children.Add(new Border { Height = h });
                panel.Measure(new Size(400, double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, 400, panel.DesiredSize.Height));
                // Two columns: the tall card left, the three short ones stacked on the right.
                Assert.Equal(300, panel.DesiredSize.Height);
                var right = panel.Children.Cast<Border>().Skip(1).Select(b => b.TranslatePoint(new Point(), panel)).ToList();
                Assert.All(right, p => Assert.Equal(200, p.X));
                Assert.Equal([0.0, 50, 100], right.Select(p => p.Y));
            }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        if (error is not null) throw error;
    }
}
