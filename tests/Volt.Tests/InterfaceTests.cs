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
        // Seven cards leave somebody alone in every number of columns. They stood in one, over the whole width.
        foreach (var (width, columns) in new[] { (1000.0, 4), (700, 3), (450, 2), (150, 1) })
        {
            var seven = new AutoGrid { MinColumnWidth = 205, MaxColumns = 4 };
            for (int i = 0; i < 7; i++) seven.Children.Add(new Border { Height = 10 });
            seven.Measure(new Size(width, double.PositiveInfinity));
            Assert.Equal(columns, seven.Columns);
        }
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

    [Fact]
    public void Contrast_themes_get_only_the_colours_somebody_has_chosen()
    {
        System.Windows.Media.Color C(byte n) => System.Windows.Media.Color.FromRgb(n, n, n);
        var map = Volt.Desktop.Services.ContrastColors.Map(C(1), C(2), C(3), C(4), C(5));
        // A key that is missing keeps its usual colour, which may be unreadable there.
        var own = Regex.Matches(File.ReadAllText(Path.Combine(Desktop(), "Themes", "Colors.Light.xaml")), @"x:Key=""(\w+Brush)""").Select(m => m.Groups[1].Value)
            .Where(k => !Regex.IsMatch(k, "^(Accent(Fill|TextFill)|TextOnAccent|ListViewItem|ListBoxItem)"));
        Assert.Empty(own.Except(map.Keys));
        Assert.Equal(C(1), map["SelectedNavBrush"]);
        Assert.Equal(C(2), map["MutedTextBrush"]);
        Assert.NotEqual(map["AccentBrush"], map["AccentTextBrush"]);
    }

    [Theory]
    [InlineData(1, 1280, 800, 1)]
    [InlineData(1.5, 1280, 800, 1.5)]
    [InlineData(2.25, 1920, 1080, 2.25)]
    [InlineData(2.25, 1280, 800, 1.667)] // 480 points of height must be left
    [InlineData(2.25, 600, 700, 1)]
    [InlineData(1.5, 560, 340, 1)] // never smaller than without it
    public void Large_text_grows_as_far_as_the_window_has_room(double wish, double width, double height, double scale) =>
        Assert.Equal(scale, Volt.Desktop.Services.TextSize.Fit(wish, width, height), 3);

    [Fact]
    public void A_narrow_table_leaves_out_columns_instead_of_hiding_them_behind_its_edge() => Sta(() =>
    {
        var table = new DataGrid();
        foreach (double from in new[] { 0.0, 500, 800 })
        {
            var column = new DataGridTextColumn();
            Volt.Desktop.Infrastructure.Room.SetFrom(column, from);
            table.Columns.Add(column);
        }
        string At(double width) { Volt.Desktop.Infrastructure.Room.Arrange(table, width); return string.Concat(table.Columns.Select(c => c.Visibility == Visibility.Visible ? '1' : '0')); }
        Assert.Equal("100", At(440));
        Assert.Equal("110", At(500));
        Assert.Equal("111", At(900));
        Assert.Equal("100", At(440));
    });

    private sealed class Row : Volt.Desktop.Infrastructure.ObservableObject { public string Title => "Processor"; }

    [Fact]
    public void A_row_is_not_called_like_its_class()
    {
        Assert.Equal("Processor", new Row().ToString());
        Assert.Equal("Disk", new Volt.Desktop.ViewModels.InfoRow("Disk", "1 TB").ToString());
        // Every kind of row has something to be called by, and none is left out.
        var rows = typeof(Volt.Desktop.ViewModels.MainViewModel).Assembly.GetTypes().Where(t => t is { IsPublic: true, IsAbstract: false } or { IsNestedPublic: true, IsAbstract: false })
            .Where(t => t.Namespace == "Volt.Desktop.ViewModels" && Regex.IsMatch(t.Name, "(Row|Card|Item|RowItem)$")).ToList();
        Assert.True(rows.Count > 30);
        Assert.Empty(rows.Where(t => t.GetMethod("ToString", Type.EmptyTypes)!.DeclaringType is var d && (d == typeof(object) || (d == t && t.GetMethod("<Clone>$") is not null))).Select(t => t.Name));
        Assert.Empty(rows.Where(t => !Volt.Desktop.Infrastructure.SpokenName.Has(t)).Select(t => t.Name));
    }

    [Fact]
    public void Tabs_are_known_to_screen_readers_and_one_stop_of_the_Tab_key()
    {
        string styles = File.ReadAllText(Path.Combine(Desktop(), "Themes", "Styles.xaml"));
        // WPF looks for this name; without it nothing on a tab exists for screen readers.
        Assert.Equal(Regex.Matches(styles, @"ContentSource=""SelectedContent""").Count, Regex.Matches(styles, @"x:Name=""PART_SelectedContentHost"" ContentSource=""SelectedContent""").Count);
        Assert.DoesNotMatch(@"<WrapPanel IsItemsHost=""True""(?![^>]*TabNavigation=""Once"")", styles);
        var unnamed = Directory.GetFiles(Path.Combine(Desktop(), "Views"), "*.xaml").SelectMany(f => Regex.Matches(File.ReadAllText(f), "<(TabControl|DataGrid|GridSplitter|ListBox|ComboBox|Slider|TextBox)(?=[ >])[^>]*>")
            .Where(m => m.Groups[1].Value != "GridSplitter" && !m.Value.Contains("AutomationProperties.Name") && !m.Value.Contains("ValueText")).Select(m => Path.GetFileName(f) + ": " + m.Value[..Math.Min(90, m.Value.Length)]));
        Assert.Empty(unnamed);
    }
}
