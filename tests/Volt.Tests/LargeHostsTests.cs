using System.Diagnostics;
using Volt.Windows.Network;
using Xunit;

namespace Volt.Tests;

public class LargeHostsTests
{
    [Fact]
    public void A_list_against_advertising_is_read_at_once()
    {
        var clock = Stopwatch.StartNew();

        var sites = LocalBlocks.Sites(Enumerable.Range(0, 150_000).Select(i => $"0.0.0.0 ads{i}.example.com").Append("0.0.0.0 ADS7.example.com"));

        Assert.Equal(150_000, sites.Count); // the same name twice counts once
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(45), $"{clock.Elapsed.TotalSeconds:0.0} s"); // comparing each with each took minutes
    }
}
