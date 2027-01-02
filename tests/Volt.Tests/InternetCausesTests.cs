using System.Net;
using System.Net.Sockets;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Desktop.ViewModels;
using Volt.Windows.Network;

namespace Volt.Tests;

/// <summary>
/// Causes that tools/dev/internet-test.ps1 has made for real on a server, and Volt had named wrongly or not at all. "Ping works fine, but no
/// Internet connection in browser" (superuser.com/questions/1211083), "unable to get an IP address from the router" (181492).
/// </summary>
public class InternetCausesTests
{
    private static NetworkPath Steady(double ms) => NetworkPath.Of(Enumerable.Repeat(ms, 80), 80);
    private static readonly NetworkPath Silent = NetworkPath.Of([], 5), Jumping = NetworkPath.Of([.. Enumerable.Repeat(20d, 70), .. Enumerable.Repeat(270d, 10)], 80);
    private static readonly NetworkState Fine = new(true, false, Steady(1), Steady(20), "", double.NaN, 30, 0.1, 0.1, "");
    private static string Key(NetworkState s) => NetworkReport.Judge(s).Key;

    // ---- own traffic ----
    [Fact]
    public void A_full_line_is_told_from_a_bad_one()
    {
        Assert.Equal("busy", Key(Fine with { Outside = Steady(450), UpMbit = 20 }));      // late, but evenly late: was "usual for satellite"
        Assert.Equal("far", Key(Fine with { Outside = Steady(620) }));
        Assert.Equal("busy", Key(Fine with { Router = Jumping, Outside = Jumping, Wireless = true, UpMbit = 40 })); // the Wi-Fi is full of it
        Assert.Equal("maybeBusy", Key(Fine with { Outside = Jumping, UpMbit = 2.5 }));    // ADSL: 3 Mbit/s may be all there is
        Assert.Equal("maybeBusy", Key(Fine with { Outside = Jumping, DownMbit = 8 }));
        Assert.Equal("provider", Key(Fine with { Outside = Jumping }));
        Assert.Equal("homeCable", Key(Fine with { Router = Jumping, Outside = Jumping, UpMbit = 2.5 }));
        Assert.Equal("fine", Key(Fine with { UpMbit = 20, DownMbit = 300 }));              // much traffic and no harm
    }

    [Fact]
    public void Nothing_is_claimed_about_a_router_that_does_not_answer()
    {
        Assert.Equal("somewhere", Key(Fine with { Router = Silent, Outside = Jumping }));
        Assert.Equal("maybeBusy", Key(Fine with { Router = Silent, Outside = Jumping, UpMbit = 2.5 }));
        Assert.Equal("fine", Key(Fine with { Router = Silent }));
    }

    // ---- this PC itself ----
    [Fact]
    public void A_wrong_clock_comes_before_what_it_breaks()
    {
        var year = Fine with { ClockOff = TimeSpan.FromDays(365) };
        Assert.Equal("clock", Key(year));
        Assert.Equal("clock", Key(Fine with { ClockOff = TimeSpan.FromDays(-4000) }));
        Assert.Equal("clock", Key(year with { Tunnel = "VPN", NameMs = double.NaN })); // the encrypted question fails because of the clock, not of the VPN
        Assert.Equal("fine", Key(Fine with { ClockOff = TimeSpan.FromHours(4) }));     // another Windows or Linux on the same PC; certificates still work
        Assert.Equal("fine", Key(Fine));
    }

    /// <summary>The router at home still answers names, so "names work" proved nothing, and a VPN without a way out was called fine.</summary>
    [Fact]
    public void A_dead_vpn_is_noticed_while_names_are_still_answered()
    {
        var vpn = Fine with { Tunnel = "VPN" };
        Assert.Equal("tunnelDead", Key(vpn with { Page = false }));
        Assert.Equal("tunnelDead", Key(vpn with { NameMs = double.NaN }));
        Assert.Equal("fine", Key(vpn with { Page = true }));                       // only the three servers are closed to it
        Assert.Equal("fine", Key(vpn with { Page = false, ThroughTunnel = 40 }));  // only Microsoft is
        Assert.Equal("fine", Key(Fine with { Page = false }));
    }

    [Fact]
    public void Not_connected_has_several_reasons()
    {
        var off = Fine with { Connected = false };
        Assert.Equal("offline", Key(off));
        Assert.Equal("cardOff", Key(off with { CardOff = "Realtek" }));
        Assert.Equal("noAddress", Key(off with { NoAddress = true, CardOff = "Wi-Fi" })); // the cable is in, so the card that is off is not the reason
        Assert.Equal("addressSet", Key(off with { NoAddress = true, ByHand = true }));
        var gone = Fine with { Router = Silent, Outside = Silent, NameMs = double.NaN };
        Assert.Equal("noRouter", Key(gone));
        Assert.Equal("addressSet", Key(gone with { ByHand = true }));
        Assert.Equal("fine", Key(Fine with { ByHand = true }));
    }

    [Theory]
    [InlineData("cardOff")]
    [InlineData("noAddress")]
    [InlineData("addressSet")]
    [InlineData("clock")]
    [InlineData("maybeBusy")]
    [InlineData("somewhere")]
    public void Every_answer_has_its_words(string key)
    {
        foreach (string l in Localizer.Languages) Assert.True(Localizer.Load(l).ContainsKey("trouble.net." + key) && Localizer.Load(l).ContainsKey($"trouble.net.{key}.step"), key);
    }

    [Fact]
    public void What_keeps_single_sites_and_programs_away_is_told_when_the_line_is_fine()
    {
        var card = new TroubleViewModel(null!);
        card.ShowNetwork(Fine with { Hosts = ["www.example.com", "a.example", "b.example", "c.example"], Blocked = ["launcher"] });
        Assert.Contains("www.example.com", card.Text);
        Assert.DoesNotContain("c.example", card.Text); // three names and a number are enough
        Assert.Contains("launcher", card.Text);
        card.ShowNetwork(Fine with { Outside = Jumping, Hosts = ["www.example.com"] });
        Assert.DoesNotContain("www.example.com", card.Text); // there is a real reason
    }

    [Fact]
    public void The_hosts_file_is_read_as_Windows_does()
    {
        Assert.Equal(["www.example.com", "ads.example.net", "two.example.org"], LocalBlocks.Sites(["# 1.2.3.4 comment.example.com", "127.0.0.1 localhost", "203.0.113.5\twww.example.com # mine", "0.0.0.0 ads.example.net two.example.org", "0.0.0.0 ADS.example.net",
            "192.168.1.5 nas.local printer", "127.0.0.1 kubernetes.docker.internal", "", "nonsense line here", "::1 localhost", $"10.0.0.4 {Environment.MachineName}.example.cloud"]));
        Assert.True(LocalBlocks.SelfMade(IPAddress.Parse("169.254.7.1")));
        Assert.False(LocalBlocks.SelfMade(IPAddress.Parse("192.168.1.2")));
    }

    [Fact]
    public void The_real_PC_can_be_asked()
    {
        Assert.NotNull(LocalBlocks.Programs());
        Assert.NotNull(LocalBlocks.Hosts());
        Assert.NotNull(LocalBlocks.CardOff());
    }

    // ---- measured with connections where pings are swallowed ----
    [Fact]
    public async Task Connections_take_the_place_of_pings()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start(200);
        // Counted by attempts and with a patience no server needs: a local connection has taken 1.8 s on a busy one.
        var path = await NetworkCheck.ConnectsAsync([(IPEndPoint)server.LocalEndpoint], TimeSpan.Zero, CancellationToken.None, least: 4, patience: 60_000);
        Assert.Equal((4, 0), (path.Sent, path.Lost));
        Assert.True(path.Answers && path.Median is > 0 and < 60_000, $"{path}");
        // The first server is silent, and the next one takes its place.
        var second = await NetworkCheck.ConnectsAsync([new IPEndPoint(IPAddress.Loopback, 1), (IPEndPoint)server.LocalEndpoint], TimeSpan.Zero, CancellationToken.None, least: 3, patience: 60_000);
        Assert.Equal((3, 0), (second.Sent, second.Lost));
        server.Stop();
        Assert.False((await NetworkCheck.ConnectsAsync([new IPEndPoint(IPAddress.Loopback, 1)], TimeSpan.Zero, CancellationToken.None, least: 3)).Answers);
    }

    // ---- the time of the test page ----
    [Theory]
    [InlineData("Microsoft Connect Test", "", 365, false)]
    [InlineData("Microsoft Connect Test", "Age: 86400\r\n", 364, false)] // a page kept on the way for a day is no wrong clock
    [InlineData("Please sign in", "", null, true)]                       // who answers in place of Microsoft is no clock either
    public async Task The_clock_is_compared_with_the_page_Windows_uses_itself(string page, string more, int? days, bool portal)
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var serve = Task.Run(async () =>
        {
            using var c = await server.AcceptTcpClientAsync();
            var s = c.GetStream();
            if (await s.ReadAsync(new byte[4096]) == 0) return;
            await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nDate: {DateTime.UtcNow.AddDays(-365):R}\r\n{more}Content-Length: {page.Length}\r\nConnection: close\r\n\r\n{page}"));
        });
        var (isPortal, off, arrived) = await NetworkCheck.PageAsync($"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/", CancellationToken.None, 20);
        await serve;
        Assert.True(arrived);
        Assert.Equal((portal, days), (isPortal, off is { } o ? (int)Math.Round(o.TotalDays) : null));
    }
}
