using System.Net;
using System.Net.Sockets;
using System.Text;
using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Network;

namespace Volt.Tests;

/// <summary>The line works and pages do not open (superuser.com/questions/906555, 392179, 497446).</summary>
public class BrokenWayTests
{
    private static NetworkPath Steady(double ms) => NetworkPath.Of(Enumerable.Repeat(ms, 80), 80);
    private static readonly NetworkPath Silent = NetworkPath.Of([], 5), Losing = NetworkPath.Of(Enumerable.Repeat(40d, 72), 80);
    private static readonly NetworkState Fine = new(true, false, Steady(1), Steady(43), "", double.NaN, 30, 1, 1, "");
    private static string Key(NetworkState s) => NetworkReport.Judge(s).Key;

    [Fact]
    public void A_name_server_that_is_dead_is_told_from_a_dead_line()
    {
        var dead = Fine with { NameMs = double.NaN, NamesElsewhere = true, NameServer = "192.168.1.1" };
        Assert.Equal("dnsDead", Key(dead));
        Assert.Equal("dnsDead", Key(dead with { Outside = Losing })); // no page opens; that matters more than lost packets
        Assert.Equal("dnsDead", Key(dead with { Outside = Silent, Reaches = true })); // pings are swallowed
        Assert.Equal("dns", Key(dead with { NamesElsewhere = false })); // nobody answered: then it is not said who is to blame
        Assert.Equal("noInternet", Key(dead with { Outside = Silent, NamesElsewhere = false }));
    }

    [Fact]
    public void Without_pings_a_connection_proves_the_line()
    {
        Assert.Equal("unknown", Key(Fine with { Outside = Silent, Reaches = true }));
        Assert.Equal("dns", Key(Fine with { Outside = Silent, Reaches = true, NameMs = double.NaN }));
        Assert.Equal("noInternet", Key(Fine with { Outside = Silent, NameMs = double.NaN }));
    }

    [Fact]
    public void A_page_that_wants_a_sign_in_comes_first()
    {
        Assert.Equal("portal", Key(Fine with { Portal = true, Outside = Silent, NameMs = double.NaN }));
        Assert.Equal("portal", Key(Fine with { Portal = true }));
        Assert.Equal("offline", Key(Fine with { Portal = true, Connected = false }));
    }

    [Fact]
    public void A_vpn_that_lets_nothing_through_is_named()
    {
        var vpn = Fine with { Tunnel = "VPN", NameMs = double.NaN };
        Assert.Equal("tunnelDead", Key(vpn));
        Assert.Equal("dns", Key(vpn with { ThroughTunnel = 50 })); // it does let something through
        Assert.Equal("fine", Key(Fine with { Tunnel = "VPN" })); // names work, so nothing is claimed
    }

    [Fact]
    public void Ipv6_that_leads_nowhere_is_told_when_nothing_is_worse()
    {
        Assert.Equal("ipv6", Key(Fine with { DeadSix = true }));
        Assert.Equal("ipv6", Key(Fine with { DeadSix = true, Outside = Silent }));
        Assert.Equal("provider", Key(Fine with { DeadSix = true, Outside = Losing }));
    }

    [Theory]
    [InlineData("portal")]
    [InlineData("dnsDead")]
    [InlineData("tunnelDead")]
    [InlineData("ipv6")]
    public void Every_answer_has_its_words(string key)
    {
        Assert.NotEqual("trouble.net." + key, Loc.T("trouble.net." + key));
        Assert.NotEqual("trouble.net." + key + ".text", Loc.T("trouble.net." + key + ".text"));
    }

    [Theory]
    [InlineData(200, "Microsoft Connect Test", false)]
    [InlineData(200, "<html>Room number and name, please</html>", true)]
    [InlineData(302, "", true)]
    [InlineData(511, "", true)]
    [InlineData(503, "try later", false)] // the page of Microsoft itself is down
    [InlineData(404, "", false)]
    public async Task Somebody_who_answers_in_place_of_microsoft_is_noticed(int status, string body, bool portal)
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        int port = ((IPEndPoint)server.LocalEndpoint).Port;
        var answer = Task.Run(async () =>
        {
            using var client = await server.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            _ = await stream.ReadAsync(new byte[4096]);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} X\r\nContent-Length: {body.Length}\r\n{(status == 302 ? "Location: http://login.example/\r\n" : "")}Connection: close\r\n\r\n{body}"));
        });
        Assert.Equal(portal, await NetworkCheck.PortalAsync($"http://127.0.0.1:{port}/", default, patience: 90));
        await answer;
    }

    /// <summary>Such a page used to end the whole measurement with "The network could not be measured".</summary>
    [Theory]
    [InlineData("text/html; charset=windows-1251")]
    [InlineData("text/html; charset=none-of-these")]
    public async Task A_sign_in_page_in_any_character_set_is_noticed(string type)
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        int port = ((IPEndPoint)server.LocalEndpoint).Port;
        var answer = Task.Run(async () =>
        {
            using var client = await server.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            _ = await stream.ReadAsync(new byte[4096]);
            await stream.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {type}\r\nContent-Length: 4\r\nConnection: close\r\n\r\n"), 0xC2, 0xF5, 0xEE, 0xE4]);
        });
        Assert.True(await NetworkCheck.PortalAsync($"http://127.0.0.1:{port}/", default, patience: 90));
        await answer;
    }

    [Fact]
    public void Addresses_that_windows_makes_up_are_no_name_servers()
    {
        static string Of(params string[] told) => NetworkCheck.NameServers(told.Select(IPAddress.Parse));
        Assert.Equal("192.168.1.1", Of("fec0:0:0:ffff::1", "fec0:0:0:ffff::2", "fec0:0:0:ffff::3", "192.168.1.1"));
        Assert.Equal("192.168.1.1, 2a02:6b8::feed:ff", Of("2a02:6b8::feed:ff", "192.168.1.1"));
        Assert.Equal("", Of("fec0:0:0:ffff::1", "fec0:0:0:ffff::2"));

        // Then nobody is silent; none is set.
        var trouble = new Volt.Desktop.ViewModels.TroubleViewModel(null!);
        trouble.ShowNetwork(Fine with { NameMs = double.NaN, NamesElsewhere = true, NameServer = "" });
        Assert.Equal(Loc.T("trouble.net.dnsNone"), trouble.Title);
        trouble.ShowNetwork(Fine with { NameMs = double.NaN, NamesElsewhere = true, NameServer = "192.168.1.1" });
        Assert.Contains("192.168.1.1", trouble.Title);
    }

    [Fact]
    public async Task Without_an_answer_there_is_no_sign_in() => Assert.False(await NetworkCheck.PortalAsync("http://127.0.0.1:9/", default));

    [Theory]
    [InlineData("2a02:6b8::1", true)]
    [InlineData("fe80::1", false)] // only between neighbours
    [InlineData("fd12::1", false)] // only at home
    [InlineData("2001:0:1::1", false)] // Teredo
    [InlineData("::1", false)]
    [InlineData("192.168.1.2", false)]
    public void Only_addresses_for_the_internet_count(string address, bool real) => Assert.Equal(real, NetworkCheck.ForInternet(IPAddress.Parse(address)));
}
