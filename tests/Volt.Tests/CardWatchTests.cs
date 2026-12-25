using Volt.Windows.Sources;

namespace Volt.Tests;

public class CardWatchTests
{
    [Fact]
    public void A_card_is_left_alone_until_its_driver_is_back()
    {
        string luid = "0:A";
        var w = new CardWatch(() => luid);
        CardWatch.Advice At(double seconds) => w.Look(TimeSpan.FromSeconds(seconds));
        Assert.Equal(CardWatch.Advice.Ask, At(0));
        Assert.Equal(CardWatch.Advice.Ask, At(1));
        luid = "";
        Assert.Equal(CardWatch.Advice.Leave, At(2));
        Assert.Equal(CardWatch.Advice.Leave, At(60)); // an update takes its time
        luid = "0:B";
        Assert.Equal(CardWatch.Advice.Leave, At(61));
        luid = "0:C"; // the installer starts it more than once
        Assert.Equal(CardWatch.Advice.Leave, At(63));
        Assert.Equal(CardWatch.Advice.Leave, At(67));
        Assert.Equal(CardWatch.Advice.OpenAnew, At(68));
        w.Opened(true);
        Assert.Equal(CardWatch.Advice.Ask, At(69));
    }

    [Fact]
    public void A_restart_between_two_looks_is_noticed_and_a_failed_opening_repeated()
    {
        string luid = "0:A";
        var w = new CardWatch(() => luid);
        w.Look(TimeSpan.Zero);
        luid = "0:B";
        Assert.Equal(CardWatch.Advice.Leave, w.Look(TimeSpan.FromSeconds(1)));
        Assert.Equal(CardWatch.Advice.OpenAnew, w.Look(TimeSpan.FromSeconds(6)));
        w.Opened(false);
        Assert.Equal(CardWatch.Advice.Leave, w.Look(TimeSpan.FromSeconds(7)));
        Assert.Equal(CardWatch.Advice.Leave, w.Look(TimeSpan.FromSeconds(13))); // longer than the first time
        Assert.Equal(CardWatch.Advice.OpenAnew, w.Look(TimeSpan.FromSeconds(17)));
    }

    [Fact]
    public void Where_it_cannot_be_told_the_card_is_asked_as_before()
    {
        var w = new CardWatch(() => "");
        Assert.All(Enumerable.Range(0, 5), i => Assert.Equal(CardWatch.Advice.Ask, w.Look(TimeSpan.FromSeconds(i))));
    }

    [Fact]
    public void Without_a_restart_the_number_stays_the_same() => Assert.Equal(CardWatch.Luids(""), CardWatch.Luids(""));
}
