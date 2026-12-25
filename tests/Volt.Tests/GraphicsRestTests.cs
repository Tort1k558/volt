using LibreHardwareMonitor.Hardware;
using Volt.Core.Sampling;
using Volt.Windows.Sources;

namespace Volt.Tests;

public class GraphicsRestTests
{
    /// <summary>One question a second; returns the seconds at which the card was asked.</summary>
    private static List<int> Asked(int seconds, bool battery, Func<int, bool> asleep, Func<int, double> load, bool needed = false)
    {
        var r = new GraphicsRest();
        double last = double.NaN;
        var list = new List<int>();
        for (int s = 0; s < seconds; s++) if (r.MayAsk(battery, asleep(s), last, needed, TimeSpan.FromSeconds(s))) { list.Add(s); last = load(s); }
        return list;
    }

    [Fact]
    public void On_mains_nothing_changes() => Assert.Equal(300, Asked(300, false, _ => true, _ => 0).Count);

    [Fact]
    public void A_sleeping_card_is_never_asked() => Assert.Empty(Asked(300, true, _ => true, _ => 0));

    /// <summary>The card of a laptop falls asleep after some seconds without work and questions.</summary>
    [Fact]
    public void An_idle_card_gets_long_breaks_in_which_it_can_fall_asleep()
    {
        var asked = Asked(600, true, _ => false, _ => 0);
        Assert.True(asked.Count < 100, $"{asked.Count} of 600");
        Assert.Contains(asked.Zip(asked.Skip(1)), p => p.Second - p.First >= 30);
    }

    [Fact]
    public void A_working_card_is_asked_every_second() => Assert.Equal(300, Asked(300, true, _ => false, _ => 60).Count);

    [Fact]
    public void A_card_that_is_woken_by_a_game_is_asked_at_once()
    {
        var asked = Asked(400, true, s => s < 100, _ => 80);
        Assert.Equal(Enumerable.Range(100, 300), asked);
    }

    [Fact]
    public void Work_that_begins_during_a_break_is_seen_after_half_a_minute_at_the_latest()
    {
        var asked = Asked(300, true, _ => false, s => s >= 40 ? 90 : 0);
        Assert.Equal(Enumerable.Range(75, 225), asked.Where(s => s >= 75));
    }

    [Fact]
    public void A_load_test_keeps_the_card_watched() => Assert.Equal(100, Asked(100, true, _ => false, _ => 0, needed: true).Count);

    [Theory]
    [InlineData(HardwareType.GpuNvidia, "NVIDIA GeForce RTX 4060 Laptop GPU", 2, true)]
    [InlineData(HardwareType.GpuAmd, "AMD Radeon RX 6700 XT", 1, false)] // the only card
    [InlineData(HardwareType.GpuAmd, "AMD Radeon RX 7600M XT", 2, true)]
    [InlineData(HardwareType.GpuAmd, "AMD Radeon(TM) 780M", 2, false)]
    [InlineData(HardwareType.GpuIntel, "Intel(R) Iris(R) Xe Graphics", 2, false)]
    public void Only_the_powerful_second_card_is_left_alone(HardwareType type, string name, int cards, bool second) => Assert.Equal(second, LhmSource.IsSecondCard(type, name, cards));

    [Fact]
    public void An_unknown_maker_has_no_power_state() => Assert.Null(DevicePower.OfGraphics("FFFF"));
}
