using System.Net;
using Volt.Core.Analysis;
using Volt.Windows.Network;

namespace Volt.Tests;

public class NameServerTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(9003, true)] // there is no such name: somebody has answered
    [InlineData(9501, true)]
    [InlineData(1460, false)] // time is up
    [InlineData(9002, false)] // the server has failed
    [InlineData(9852, false)] // no server is set
    [InlineData(1231, false)] // the network cannot be reached
    public void Only_an_answer_counts_as_one(int status, bool answered) => Assert.Equal(answered, NetworkCheck.Answered(status));

    /// <summary>Needs a network, so it runs on the servers of GitHub only.</summary>
    [Fact]
    public void A_dead_name_server_does_not_look_like_a_quick_one()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        string name = $"volt-{Guid.NewGuid():N}.example.com";
        int alive = NetworkCheck.AskName(name), dead = NetworkCheck.AskName(name, IPAddress.Loopback);
        Assert.True(NetworkCheck.Answered(alive), $"alive: {alive}");
        Assert.False(NetworkCheck.Answered(dead), $"dead: {dead}");
    }

    [Fact]
    public void Without_answers_from_anywhere_there_is_no_internet()
    {
        var home = NetworkPath.Of([1, 1, 1], 3);
        var nobody = NetworkPath.Of([], 5);
        Assert.Equal("noInternet", NetworkReport.Judge(new(true, false, home, nobody, "", double.NaN, double.NaN, 0, 0, "")).Key);
        Assert.Equal("unknown", NetworkReport.Judge(new(true, false, home, nobody, "", double.NaN, 20, 0, 0, "")).Key);
    }
}
