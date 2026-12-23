using Volt.Desktop.Services;

namespace Volt.Tests;

public class OverlayPlaceTests
{
    private static readonly PixelRect Main = new(0, 0, 1920, 1080), MainWork = new(0, 0, 1920, 1040);
    /// <summary>A second monitor to the left and higher up, with larger pixels.</summary>
    private static readonly PixelRect Left = new(-2560, -200, 0, 1240), LeftWork = new(-2560, -200, 0, 1180);

    [Fact]
    public void In_a_game_that_fills_the_screen_the_task_bar_does_not_count()
    {
        Assert.Equal((12, 1080 - 100 - 12), OverlayPlace.Compute(Main, MainWork, Main, 300, 100, 2, 12));
        Assert.Equal((12, 1040 - 100 - 12), OverlayPlace.Compute(Main, MainWork, new(100, 100, 1500, 900), 300, 100, 2, 12));
        Assert.Equal((12, 1040 - 100 - 12), OverlayPlace.Compute(Main, MainWork, null, 300, 100, 2, 12));
    }

    [Theory]
    [InlineData(0, -2560 + 18, -200 + 18)]
    [InlineData(1, -300 - 18, -200 + 18)]
    [InlineData(2, -2560 + 18, 1240 - 100 - 18)]
    [InlineData(3, -300 - 18, 1240 - 100 - 18)]
    public void Every_corner_lies_on_the_monitor_of_the_game(int corner, int x, int y) =>
        Assert.Equal((x, y), OverlayPlace.Compute(Left, LeftWork, Left, 300, 100, corner, 18));

    [Fact]
    public void An_overlay_wider_than_the_screen_shows_its_beginning() =>
        Assert.Equal((-2560, -200 + 12), OverlayPlace.Compute(Left, LeftWork, Left, 3000, 50, 1, 12));

    [Fact]
    public void A_dense_graph_keeps_every_stutter()
    {
        var frames = Enumerable.Repeat(4.0, 1000).ToArray();
        frames[617] = 90;
        var bars = OverlayPlace.Bars(frames, 220);
        Assert.Equal((220, 90d, 1), (bars.Length, bars.Max(), bars.Count(b => b > 4)));
        Assert.Equal([1d, 2d], OverlayPlace.Bars([1, 2], 220));
    }
}
