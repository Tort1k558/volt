using Volt.Desktop.Infrastructure;

namespace Volt.Tests;

public class WheelTests
{
    [Theory]
    [InlineData(0, 500, 120, false)] // at the top, upwards: the page takes over
    [InlineData(0, 500, -120, true)]
    [InlineData(250, 500, 120, true)]
    [InlineData(500, 500, -120, false)] // at the end, downwards
    [InlineData(500, 500, 120, true)]
    [InlineData(0, 0, -120, false)] // everything is visible
    public void A_list_gives_the_wheel_away_only_at_its_end(double offset, double scrollable, int delta, bool keeps) => Assert.Equal(keeps, WheelGoesOn.Moves(offset, scrollable, delta));
}
