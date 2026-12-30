using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Volt.Desktop.Controls;

namespace Volt.Tests;

public class InterfaceTests
{
    private static string Desktop()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("Volt.slnx not found above the test output."), "src", "Volt.Desktop");
    }

    private static void Sta(Action check)
    {
        Exception? error = null;
        var t = new Thread(() => { try { check(); } catch (Exception ex) { error = ex; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        if (error is not null) throw error;
    }

    /// <summary>A text that needs <paramref name="natural"/> points in one line, with a button of 150 beside it.</summary>
    private static (Rect Text, Rect Button) Place(double width, double natural)
    {
        var button = new Border { Width = 150, Height = 30, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(button, Dock.Right);
        var text = new WrapPanel(); // wraps like a text, without depending on a font
        for (int i = 0; i < natural / 10; i++) text.Children.Add(new Border { Width = 10, Height = 20 });
        var panel = new SideBySide { Children = { button, text } };
        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
        Rect Of(FrameworkElement e) => new(e.TranslatePoint(new Point(), panel), e.RenderSize);
        return (Of(text), Of(button));
    }

    [Fact]
    public void Buttons_stay_beside_a_text_that_has_room() => Sta(() =>
    {
        var (text, button) = Place(600, 1000);
        Assert.Equal(450, button.X);
        Assert.Equal(438, text.Width);
    });

    [Fact]
    public void Buttons_go_below_a_text_they_would_squeeze() => Sta(() =>
    {
        var (text, button) = Place(300, 1000);
        Assert.Equal(300, text.Width);
        Assert.True(button.Y >= text.Bottom);
        Assert.Equal(0, button.X); // in line with the text, whatever margin it has beside it
    });

    [Fact]
    public void A_short_text_keeps_its_buttons_beside_it() => Sta(() => Assert.Equal(150, Place(300, 100).Button.X));

    [Fact]
    public void Cards_take_as_many_columns_as_fit() => Sta(() =>
    {
        foreach (var (width, columns) in new[] { (700.0, 3), (450, 2), (150, 1) })
        {
            var grid = new AutoGrid { MinColumnWidth = 200, MaxColumns = 3 };
            for (int i = 0; i < 6; i++) grid.Children.Add(new Border { Height = 10 });
            grid.Measure(new Size(width, double.PositiveInfinity));
            Assert.Equal(columns, grid.Columns);
        }
        var four = new AutoGrid { MinColumnWidth = 140, MaxColumns = 4 };
        for (int i = 0; i < 4; i++) four.Children.Add(new Border { Height = 10 });
        four.Measure(new Size(480, double.PositiveInfinity));
        Assert.Equal(2, four.Columns); // three would leave the fourth alone in its row
    });

    [Fact]
    public void Every_colour_a_page_asks_for_exists()
    {
        // A misspelt one is no error: the errors of the memory test were written in black on dark blue.
        string themes = string.Concat(Directory.GetFiles(Path.Combine(Desktop(), "Themes"), "*.xaml").Select(File.ReadAllText));
        var missing = Directory.GetFiles(Desktop(), "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\{DynamicResource (\w+Brush)\}").Select(m => (File: Path.GetFileName(f), Key: m.Groups[1].Value)))
            .Where(x => !themes.Contains($"x:Key=\"{x.Key}\"")).Distinct();
        Assert.Empty(missing);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Text_can_be_read_on_every_surface(string theme)
    {
        var colours = Regex.Matches(File.ReadAllText(Path.Combine(Desktop(), "Themes", $"Colors.{theme}.xaml")), @"<SolidColorBrush x:Key=""(\w+)"" Color=""#(\w{6})""")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        double Light(string key)
        {
            double[] c = [.. Enumerable.Range(0, 3).Select(i => int.Parse(colours[key].AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0).Select(v => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4))];
            return 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
        }
        var weak = from text in new[] { "TextBrush", "MutedTextBrush", "OkBrush", "WarningBrush", "CriticalBrush", "AccentBrush" }
                   from under in new[] { "WindowBrush", "SidebarBrush", "SurfaceBrush", "SurfaceAltBrush", "SelectedNavBrush", "HoverBrush", "ChipBrush" }
                   let a = Light(text)
                   let b = Light(under)
                   let contrast = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05)
                   where contrast < 4.5
                   select $"{text} on {under}: {contrast:0.0}";
        Assert.Empty(weak);
        // What the mouse points at must look different from its neighbours.
        Assert.NotEqual(colours["SurfaceBrush"], colours["HoverBrush"]);
        Assert.NotEqual(colours["SidebarBrush"], colours["HoverBrush"]);
    }

    [Fact]
    public void Titles_do_not_jump_from_page_to_page()
    {
        // Hosted pages begin below the header of their section, the others with their own title. A margin without a left side is that of the content in a page that scrolls.
        var margins = Directory.GetFiles(Path.Combine(Desktop(), "Views"), "*View.xaml")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"^ {4,8}<(?:DockPanel|Grid|StackPanel) Margin=""([^""]+)"">", RegexOptions.Multiline).Select(m => (Page: Path.GetFileName(f), Margin: m.Groups[1].Value))).ToList();
        Assert.True(margins.Count >= 15);
        Assert.All(margins.Where(m => m.Page != "CleanerView.xaml" && !m.Margin.StartsWith("0,", StringComparison.Ordinal)), m => Assert.Matches(@"^\{StaticResource (Hosted)?PageMargin\}$", m.Margin));
    }
}
