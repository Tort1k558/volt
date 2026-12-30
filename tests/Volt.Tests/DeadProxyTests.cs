using System.Net;
using System.Net.Sockets;
using Volt.Core.Analysis;
using Volt.Windows.Network;

namespace Volt.Tests;

/// <summary>A proxy at 127.0.0.1 that nobody serves any more (superuser.com/questions/1238840, 182253): Volt said "your connection is fine".</summary>
public class DeadProxyTests
{
    [Theory]
    [InlineData("127.0.0.1:7890", "127.0.0.1", 7890)]
    [InlineData("http=a:80;https=b:8443;socks=c:1080", "b", 8443)]
    [InlineData("socks=127.0.0.1:10808", "127.0.0.1", 10808)]
    [InlineData("socks=c", "c", 1080)]
    [InlineData("http://proxy.example.com:3128/", "proxy.example.com", 3128)]
    [InlineData("proxy.example.com", "proxy.example.com", 80)]
    [InlineData("[::1]:8080", "[::1]", 8080)]
    public void The_proxy_for_ordinary_pages_is_read(string setting, string host, int port) => Assert.Equal((host, port), SystemProxy.Server(setting));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http=a:80")] // pages with https go straight out
    [InlineData("a:nonsense")]
    public void Without_one_nothing_is_claimed(string? setting) => Assert.Null(SystemProxy.Server(setting));

    [Fact]
    public async Task A_program_that_runs_answers_and_one_that_has_ended_does_not()
    {
        using var program = new TcpListener(IPAddress.Loopback, 0);
        program.Start();
        int port = ((IPEndPoint)program.LocalEndpoint).Port;
        Assert.True(await SystemProxy.AnswersAsync("127.0.0.1", port, default));
        program.Stop();
        Assert.False(await SystemProxy.AnswersAsync("127.0.0.1", port, default));
    }

    [Fact]
    public void The_address_tells_whether_it_is_this_pc()
    {
        Assert.True(SystemProxy.IsHere("127.0.0.1:7890"));
        Assert.True(SystemProxy.IsHere("localhost:8080"));
        Assert.True(SystemProxy.IsHere("[::1]:8080"));
        Assert.False(SystemProxy.IsHere("10.0.0.1:3128"));
        Assert.False(SystemProxy.IsHere(""));
    }

    [Fact]
    public void A_dead_proxy_matters_more_than_a_delay_but_not_more_than_no_internet()
    {
        static NetworkPath Steady(double ms) => NetworkPath.Of(Enumerable.Repeat(ms, 80), 80);
        var silent = NetworkPath.Of([], 5);
        var s = new NetworkState(true, false, Steady(1), Steady(43), "", double.NaN, 30, 1, 1, "") { DeadProxy = "127.0.0.1:7890", ProxyHere = true };
        Assert.Equal("proxyHere", NetworkReport.Judge(s).Key);
        Assert.Equal("proxyAway", NetworkReport.Judge(s with { DeadProxy = "10.0.0.1:3128", ProxyHere = false }).Key);
        Assert.Equal("proxyHere", NetworkReport.Judge(s with { Tunnel = "VPN", ThroughTunnel = 200 }).Key);
        Assert.Equal("proxyHere", NetworkReport.Judge(s with { Outside = silent }).Key); // pings are swallowed, names are answered
        Assert.Equal("noInternet", NetworkReport.Judge(s with { Outside = silent, NameMs = double.NaN }).Key);
        Assert.Equal("fine", NetworkReport.Judge(s with { DeadProxy = "" }).Key);
    }
}
