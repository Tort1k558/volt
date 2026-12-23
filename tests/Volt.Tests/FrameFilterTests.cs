using Volt.Core.Analysis;

namespace Volt.Tests;

public class FrameFilterTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_second_picture_once_a_second_makes_no_stutters(bool slowOneFirst)
    {
        var filter = new MainSwapChain();
        int main = 0, second = 0, lost = 0;
        double nextSecond = slowOneFirst ? 0 : 500;
        for (double t = slowOneFirst ? 5 : 0; t < 20_000; t += 10)
        {
            if (t >= nextSecond) { nextSecond += 1000; if (filter.Accept(7, 2, t - 1)) second++; }
            if (filter.Accept(7, 1, t)) main++; else lost++;
        }
        Assert.InRange(second, 0, slowOneFirst ? 1 : 0);
        Assert.InRange(lost, 0, 60);
        Assert.True(main > 1900);
    }

    [Fact]
    public void A_new_swap_chain_after_changing_the_resolution_takes_over_at_once()
    {
        var filter = new MainSwapChain();
        for (double t = 0; t < 5000; t += 10) Assert.True(filter.Accept(7, 1, t));
        int refused = 0;
        for (double t = 5300; t < 8000; t += 10) if (!filter.Accept(7, 2, t)) refused++;
        Assert.InRange(refused, 0, 40);
        Assert.True(filter.Accept(7, 2, 8000));
    }

    [Fact]
    public void Two_equally_busy_pictures_do_not_take_turns()
    {
        var filter = new MainSwapChain();
        var accepted = new List<ulong>();
        for (double t = 0; t < 10_000; t += 10) foreach (ulong chain in new ulong[] { 1, 2 }) if (filter.Accept(7, chain, t)) accepted.Add(chain);
        Assert.Single(accepted.Distinct());
        Assert.Equal(1000, accepted.Count);
    }

    [Fact]
    public void Programs_are_kept_apart()
    {
        var filter = new MainSwapChain();
        for (double t = 0; t < 3000; t += 10) { Assert.True(filter.Accept(1, 5, t)); Assert.True(filter.Accept(2, 6, t)); }
    }

    [Fact]
    public void Time_in_another_window_does_not_count()
    {
        var away = new AwayTime();
        away.Seen(0, 99);
        Assert.False(away.During(7, 0, 500)); // the game has never been in front: no judgement
        away.Seen(1000, 7);
        Assert.False(away.During(7, 100, 200)); // still loading, before the first time in front
        Assert.False(away.During(7, 1500, 1510));
        away.Seen(5000, 99);
        away.Seen(5050, 0);
        away.Seen(9000, 7);
        Assert.False(away.During(7, 4980, 4990));
        Assert.True(away.During(7, 4995, 5005));
        Assert.True(away.During(7, 6000, 7000));
        Assert.True(away.During(7, 8900, 9400)); // the long frame of coming back
        Assert.False(away.During(7, 9000, 9010));
    }
}
