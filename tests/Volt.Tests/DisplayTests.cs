using Volt.Windows.Inventory;

namespace Volt.Tests;

public class DisplayTests
{
    [Fact]
    public void Monitor_running_below_its_best_refresh_rate_is_reported()
    {
        var slow = new DisplayInfo("HP X24c", "RX 6700 XT", true, new DisplayMode(1920, 1080, 60, 32), 144, new DisplayMode(1920, 1080, 144, 32), [60, 120, 144]);
        var fine = slow with { Current = new DisplayMode(1920, 1080, 144, 32) };
        var almost = slow with { Current = new DisplayMode(1920, 1080, 143, 32) };
        var items = new List<HealthItem>();
        HealthCheck.DisplayRefresh([slow, fine, almost], items);
        Assert.Equal("display.lowRefresh", items[0].Key);
        Assert.Equal(["HP X24c", "60", "144"], items[0].Args);
        Assert.Equal("display.ok", items[1].Key);
        Assert.Equal("display.ok", items[2].Key); // 143 vs 144 Hz is the same mode family
    }

    [Fact]
    public void Real_displays_are_enumerated() => Assert.All(Displays.Read(), d => Assert.True(d.Current.Width > 0));
}
