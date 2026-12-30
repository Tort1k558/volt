using System.Windows.Media;
using Volt.Desktop.Controls;
using Volt.Desktop.Services;
using Volt.Windows.Frames;

namespace Volt.Tests;

/// <summary>The overlay on any monitor and over any picture, and what happens when a game covers it.</summary>
public class OverlayLookTests
{
    private static PixelRect Screen(int width, int height, int left = 0) => new(left, 0, left + width, height);

    [Theory]
    [InlineData(1920, 1080, 1, 1)]
    [InlineData(2560, 1440, 1, 1.33)]
    [InlineData(3440, 1440, 1, 1.33)] // the width of an ultrawide does not count
    [InlineData(1440, 2560, 1, 1.33)] // nor does turning it
    [InlineData(3840, 2160, 1, 2)]
    [InlineData(3840, 2160, 1.5, 1.33)] // Windows does the rest
    [InlineData(3840, 2160, 2, 1)]
    [InlineData(1920, 1080, 1.25, 1)] // never smaller than Windows shows it
    [InlineData(1280, 720, 1, 1)]
    public void The_size_follows_the_monitor(int width, int height, double scaling, double expected) => Assert.Equal(expected, OverlayPlace.AutoSize(Screen(width, height), scaling), 2);

    [Fact]
    public void A_size_somebody_has_chosen_stays()
    {
        Assert.True(new AppSettings().OverlayGrows);
        Assert.False(new AppSettings { OverlayScale = 1.5 }.OverlayGrows); // set for his 4K monitor in an older version
        Assert.True(new AppSettings { OverlayScale = 1.5, OverlayAutoSize = true }.OverlayGrows);
    }

    /// <summary>Found in a review: with large text the preview was twice as large as the overlay, and on a 4K monitor half as large.</summary>
    [Theory]
    [InlineData(1, true, 1.33, 1, 1.33)]
    [InlineData(1, true, 2, 2, 1)] // the page is enlarged by two already
    [InlineData(1.5, false, 2, 1, 1.5)] // one size everywhere
    [InlineData(1, false, 1, 2.25, 0.444)]
    public void The_preview_is_as_large_as_the_overlay(double chosen, bool grows, double monitor, double page, double expected) => Assert.Equal(expected, OverlayPanel.ScaleOf(chosen, grows, monitor, page), 2);

    [Fact]
    public void The_overlay_goes_to_the_largest_other_monitor()
    {
        PixelRect game = Screen(2560, 1440), small = Screen(800, 480, 2560), large = Screen(1920, 1080, -1920);
        Assert.Equal(2, OverlayPlace.Other([game, small, large], game));
        Assert.Equal(0, OverlayPlace.Other([game, small], small));
        Assert.Equal(-1, OverlayPlace.Other([game], game));
    }

    [Fact]
    public void Only_a_game_that_stays_in_front_of_everything_counts()
    {
        var w = new CoverWatch();
        List<CoverStep> Look(bool? covers, bool other, int times) => [.. Enumerable.Range(0, times).Select(_ => w.Look(covers, other))];
        Assert.All(Look(null, true, 10), s => Assert.Equal(CoverStep.None, s)); // not known
        Assert.All(Look(true, true, 2), s => Assert.Equal(CoverStep.None, s)); // it is changing its mode
        Assert.All(Look(false, true, 5), s => Assert.Equal(CoverStep.None, s));
        Assert.Equal([CoverStep.None, CoverStep.None, CoverStep.MoveAway, CoverStep.None], Look(true, true, 4));
        Assert.True(w.Away);
        Assert.Equal([CoverStep.None, CoverStep.None, CoverStep.ComeBack, CoverStep.None], Look(false, true, 4));
        Assert.False(w.Away);
        // Without another monitor it is said once.
        Assert.Equal([CoverStep.None, CoverStep.None, CoverStep.Tell, CoverStep.None], Look(true, false, 4));
        Assert.DoesNotContain(CoverStep.Tell, Look(false, false, 5).Concat(Look(true, false, 5)));
        // The next game is told of as well.
        Assert.Equal([CoverStep.None, CoverStep.None, CoverStep.Tell, CoverStep.None], Enumerable.Range(0, 4).Select(_ => w.Look(true, false, program: 77)));
        // The other monitor is switched off meanwhile.
        w = new();
        Assert.Contains(CoverStep.MoveAway, Look(true, true, 3));
        Assert.Equal(CoverStep.ComeBack, w.Look(true, false));
    }

    /// <summary>A film or a meeting in full screen is no game, whatever its frames look like.</summary>
    [Theory]
    [InlineData(true, 42, 42, true)]
    [InlineData(true, 42, null, false)] // a player, while no game runs
    [InlineData(true, 42, 43, false)] // a player beside a game
    [InlineData(false, 42, 42, false)] // Windows only says that somebody has asked for that mode
    [InlineData(true, null, null, false)]
    public void Only_a_game_that_was_recognised_is_told_of_with_a_sound(bool certain, int? program, int? game, bool sounds) =>
        Assert.Equal(sounds, Volt.Desktop.ViewModels.MainViewModel.CoverSounds(certain, program, game));

    [Theory]
    [InlineData("Hardware: Legacy Flip", true)]
    [InlineData("Hardware: Legacy Copy to front buffer", true)]
    [InlineData("Hardware: Independent Flip", false)] // what most games get that ask for "exclusive"
    [InlineData("Hardware Composed: Independent Flip", false)]
    [InlineData("Composed: Flip", false)]
    [InlineData("Other", false)]
    public void Present_modes_that_hide_an_overlay(string mode, bool exclusive) => Assert.Equal(exclusive, PresentMonCapture.IsExclusive($"game.exe,42,0x1,DXGI,0,0,0,{mode},1000.5,6.9"));

    private static void OnWindowThread(Action test)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { test(); } catch (Exception ex) { error = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    /// <summary>White letters on a white picture without any background: without an edge not one pixel would differ.</summary>
    [Fact]
    public void Letters_can_be_read_without_a_background() => OnWindowThread(() =>
    {
        var text = new OutlinedText();
        text.Show([("144 FPS", Brushes.White)]);
        string file = Path.Combine(Path.GetTempPath(), $"volt-letters-{Guid.NewGuid():N}.png");
        try
        {
            Snapshot.Render(text, Brushes.White, 100, 30, file);
            using var stream = File.OpenRead(file);
            var picture = new System.Windows.Media.Imaging.FormatConvertedBitmap(System.Windows.Media.Imaging.BitmapFrame.Create(stream, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
            var pixels = new byte[100 * 30 * 4];
            picture.CopyPixels(pixels, 400, 0);
            var light = pixels.Chunk(4).Select(p => (p[0] + p[1] + p[2]) / 3).ToList();
            Assert.True(light.Count(l => l < 90) > 150, $"dark pixels: {light.Count(l => l < 90)}");
        }
        finally { File.Delete(file); }
    });

    [Fact]
    public void The_same_text_is_not_laid_out_again() => OnWindowThread(() =>
    {
        var text = new OutlinedText();
        text.Show([("60", Brushes.White), (" FPS\n", Brushes.Gray), ("CPU 40%", Brushes.White)]);
        text.Show([("60", Brushes.White), (" FPS\n", Brushes.Gray), ("CPU 40%", Brushes.White)]);
        Assert.Equal(1, text.Laid);
        text.Measure(new(1000, 1000));
        double two = text.DesiredSize.Height;
        text.Show([("60", Brushes.Red), (" FPS", Brushes.Gray)]);
        Assert.Equal(2, text.Laid);
        text.Measure(new(1000, 1000));
        Assert.Equal(two / 2, text.DesiredSize.Height, 0);
    });

    // ---- the panel ----

    [Theory]
    [InlineData(10, 1920, 1080)]
    [InlineData(10, 1920, 480)] // a strip in the case
    [InlineData(8, 480, 320)]
    [InlineData(10, 480, 1920)] // the same strip upright
    [InlineData(5, 1280, 800)]
    [InlineData(1, 900, 520)]
    public void Numbers_are_as_large_as_the_screen_allows_and_fit(int tiles, double width, double height)
    {
        var (columns, letters) = PanelLayout.Fit(tiles, width, height);
        int rows = (int)Math.Ceiling(tiles / (double)columns);
        Assert.True(letters * 4.7 <= width / columns - PanelLayout.Around - PanelLayout.Across + 0.01, "too wide");
        Assert.True(letters * 2.05 <= height / rows - PanelLayout.Around - PanelLayout.Down + 0.01, "too high");
        Assert.InRange(letters, 12.5, 200); // larger than the least, which would not have been checked
        // Three columns, as it always was, are never better.
        double three = Math.Min((width / 3 - PanelLayout.Around - PanelLayout.Across) / 4.7, (height / Math.Ceiling(tiles / 3.0) - PanelLayout.Around - PanelLayout.Down) / 2.05);
        Assert.True(letters >= Math.Min(200, three) - 0.01);
    }

    /// <summary>A monitor that is switched off is gone for Windows, which moves the window to another one.</summary>
    [Fact]
    public void A_place_nobody_has_chosen_is_not_remembered()
    {
        PixelRect main = Screen(2560, 1440), left = Screen(1920, 480, -1920), moved = new(60, 60, 960, 500);
        const string place = "-1900,20,-1000,460";
        Assert.Equal(place, PanelLayout.Keep(place, moved, [main])); // its monitor is off
        Assert.Equal(PanelLayout.Text(moved), PanelLayout.Keep(place, moved, [main, left])); // moved by keys, for example
        Assert.Equal(PanelLayout.Text(moved), PanelLayout.Keep("", moved, [main]));
        Assert.Equal(PanelLayout.Text(moved), PanelLayout.Keep("nonsense", moved, [main]));
    }

    [Fact]
    public void The_panel_comes_back_only_to_a_monitor_that_is_there()
    {
        PixelRect main = Screen(2560, 1440), left = Screen(1920, 480, -1920), place = new(-1900, 20, -1000, 460);
        Assert.Equal("-1900,20,-1000,460", PanelLayout.Text(place));
        Assert.Equal(place, PanelLayout.Place(PanelLayout.Text(place), [main, left]));
        Assert.Null(PanelLayout.Place(PanelLayout.Text(place), [main])); // unplugged
        Assert.Equal((1, 0, -1), (PanelLayout.On(place, [main, left]), PanelLayout.On(place, [left, main]), PanelLayout.On(place, [main])));
        string saved = PanelLayout.Text(place);
        Assert.True(PanelLayout.ComesBack(true, inTray: false, alsoInTray: false, saved, [main, left]));
        Assert.True(PanelLayout.ComesBack(true, false, false, "", [main]));
        Assert.False(PanelLayout.ComesBack(false, false, true, saved, [main, left])); // somebody had closed it
        Assert.False(PanelLayout.ComesBack(true, inTray: true, alsoInTray: false, saved, [main, left]));
        Assert.True(PanelLayout.ComesBack(true, inTray: true, alsoInTray: true, saved, [main, left]));
        Assert.False(PanelLayout.ComesBack(true, false, false, saved, [main])); // its monitor is off: not on the one people work on
        foreach (string nonsense in new[] { "", "1,2,3", "a,b,c,d", "0,0,5,5" }) Assert.Null(PanelLayout.Place(nonsense, [main]));
    }

    [Theory]
    [InlineData("Chrome_WidgetWin_1", false, true)]
    [InlineData("Chrome_WidgetWin_1", true, false)]
    [InlineData("Progman", false, false)] // the desktop: below it nobody would find the panel
    [InlineData("WorkerW", false, false)]
    public void The_panel_comes_back_below_the_window_in_front(string name, bool alwaysOnTop, bool below) => Assert.Equal(below, PanelLayout.GoesBelow(name, alwaysOnTop));

    // ---- rings ----
    private static List<string> InRing(double size, double thickness, string text, string caption)
    {
        List<string> found = [];
        OnWindowThread(() =>
        {
            var ring = new RingGauge { Thickness = thickness, Text = text, Caption = caption };
            ring.Measure(new(size, size));
            ring.Arrange(new(0, 0, size, size));
            found = [.. Volt.Desktop.Infrastructure.CutText.InRing(ring)];
        });
        return found;
    }

    /// <summary>Seen on a screenshot: "Предупреждение" was cut off by the ring of a drive, and the check for cut text did not look there.</summary>
    [Fact]
    public void Every_word_in_a_ring_fits()
    {
        Assert.NotEmpty(InRing(92, 8, "⚠", "Предупреждение")); // the check sees it
        foreach (string language in new[] { "en", "ru" })
        {
            var words = new Volt.Core.Localization.Localizer(language);
            foreach (string key in new[] { "disk.lifeLeft", "disk.settledShort", "disk.notRead", "disk.health.critical", "disk.health.warningShort", "disk.health.healthy", "disk.health.unknown" })
                foreach (string text in new[] { "100%", "⛔", "✓" }) Assert.Empty(InRing(92, 8, text, words.Get(key)));
            foreach (string time in new[] { "4:59", "59:59", "1:00:00" }) Assert.Empty(InRing(120, 10, time, string.Format(words.Get("stab.remaining"), time)));
        }
        foreach (string text in new[] { "100%", "104 °C", "5850" }) Assert.Empty(InRing(80, 7, text, ""));
    }
}
