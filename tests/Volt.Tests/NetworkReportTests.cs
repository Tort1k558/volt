using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;

namespace Volt.Tests;

public class NetworkReportTests
{
    private static NetworkPath Steady(double ms) => NetworkPath.Of(Enumerable.Repeat(ms, 80), 80);
    private static readonly NetworkPath Silent = NetworkPath.Of([], 5), Jumping = NetworkPath.Of([.. Enumerable.Repeat(40d, 70), .. Enumerable.Repeat(200d, 10)], 80), Losing = NetworkPath.Of(Enumerable.Repeat(40d, 72), 80);
    private static readonly NetworkState Fine = new(true, false, Steady(1), Steady(43), "", double.NaN, 30, 1, 1, "");
    private static string Key(NetworkState s) => NetworkReport.Judge(s).Key;

    /// <summary>A plain ping showed 0.5 ms on the development PC, because the tunnel answered it itself; really it was 57.</summary>
    [Fact]
    public void A_vpn_that_adds_most_of_the_delay_is_named()
    {
        Assert.Equal("tunnel", Key(Fine with { Tunnel = "VPN", ThroughTunnel = 114 }));
        Assert.Equal("fine", Key(Fine with { Tunnel = "VPN", ThroughTunnel = 55 }));
        Assert.Equal("fine", Key(Fine with { Tunnel = "VPN" })); // it could not be measured, so nothing is claimed
    }

    [Fact]
    public void The_first_bad_part_of_the_way_is_named()
    {
        Assert.Equal("homeWifi", Key(Fine with { Wireless = true, Router = Jumping, Outside = Jumping }));
        Assert.Equal("homeCable", Key(Fine with { Router = Losing, Outside = Losing }));
        Assert.Equal("provider", Key(Fine with { Outside = Losing }));
        Assert.Equal("busy", Key(Fine with { Outside = Jumping, UpMbit = 8 }));
        // Routers answer pings when they have time. As long as the way outside is steady that is no fault.
        Assert.Equal("fine", Key(Fine with { Router = Jumping }));
        Assert.Equal("far", Key(Fine with { Outside = Steady(180) }));
        Assert.Equal("dns", Key(Fine with { NameMs = double.NaN }));
    }

    [Fact]
    public void Without_answers_only_what_is_certain_is_said()
    {
        Assert.Equal("offline", Key(Fine with { Connected = false }));
        Assert.Equal("noInternet", Key(Fine with { Outside = Silent, NameMs = double.NaN }));
        Assert.Equal("noRouter", Key(Fine with { Router = Silent, Outside = Silent, NameMs = double.NaN }));
        Assert.Equal("unknown", Key(Fine with { Outside = Silent })); // pings are swallowed, but names are answered
        Assert.Equal("tunnelBlocks", Key(Fine with { Outside = Silent, Tunnel = "VPN", NameMs = 1 })); // the tunnel itself answers names, and may be what blocks everything beside it
    }

    [Fact]
    public void One_lost_packet_is_no_verdict()
    {
        Assert.False(NetworkPath.Of(Enumerable.Repeat(40d, 79), 80).Unsteady);
        Assert.True(Losing.Unsteady && Jumping.Unsteady);
        Assert.False(Silent.Unsteady);
    }

    [Theory]
    [InlineData("offline")]
    [InlineData("noRouter")]
    [InlineData("noInternet")]
    [InlineData("proxyHere")]
    [InlineData("proxyAway")]
    [InlineData("homeWifi")]
    [InlineData("homeCable")]
    [InlineData("busy")]
    [InlineData("provider")]
    [InlineData("tunnel")]
    [InlineData("dns")]
    [InlineData("far")]
    [InlineData("unknown")]
    [InlineData("fine")]
    public void Every_answer_has_its_words(string key)
    {
        Assert.NotEqual("trouble.net." + key, Loc.T("trouble.net." + key));
        Assert.NotEqual("trouble.net." + key + ".step", Loc.T("trouble.net." + key + ".step"));
    }

    /// <summary>"Stuck at 100 Mbps" is asked again and again (superuser.com/questions/1564447, 1911126); pings are fine all the while.</summary>
    [Fact]
    public void A_cable_that_runs_slower_than_the_card_can_is_told()
    {
        var slow = Fine with { LinkMbit = 100, CardMbit = 1000 };
        Assert.Equal("slowCable", Key(slow));
        Assert.Equal("slowSet", Key(slow with { LinkFixed = true }));
        Assert.Equal("fine", Key(slow with { LinkMbit = 1000 }));
        Assert.Equal("fine", Key(slow with { CardMbit = 100 })); // an old card can do no more
        Assert.Equal("fine", Key(slow with { CardMbit = 0 }));
        Assert.Equal("fine", Key(slow with { Wireless = true }));
        Assert.Equal("homeCable", Key(slow with { Router = NetworkPath.Of(Enumerable.Repeat(1.0, 80), 100), Outside = NetworkPath.Of(Enumerable.Repeat(40.0, 80), 100) })); // lost packets are worse
        foreach (string key in new[] { "slowCable", "slowSet" }) Assert.NotEqual("trouble.net." + key + ".step", Volt.Desktop.Infrastructure.Loc.T("trouble.net." + key + ".step"));
    }

    [Fact]
    public void The_driver_tells_what_the_card_can_do()
    {
        Assert.Equal((1000.0, false), Volt.Windows.Network.NetworkCheck.Speeds(["0", "1", "2", "3", "4", "6"], "0"));
        Assert.Equal((2500.0, true), Volt.Windows.Network.NetworkCheck.Speeds(["0", "4", "6", "2500"], "4"));
        Assert.Equal((0.0, false), Volt.Windows.Network.NetworkCheck.Speeds([], null));
    }
}
