using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>A drive "T5" of the maker "F8" claimed 1 099 511 627 776 bytes, lost data after 21 GB, and Volt had nothing to say about it.</summary>
public class ForgedSizeTests
{
    [Theory]
    [InlineData(1099511627776, true)] // the one that was seen
    [InlineData(2199023255552, true)]
    [InlineData(1000204886016, false)] // real drives of 1 TB, 2 TB, 512, 500 and 240 GB
    [InlineData(1024209543168, false)]
    [InlineData(2000398934016, false)]
    [InlineData(512110190592, false)]
    [InlineData(500107862016, false)]
    [InlineData(240057409536, false)]
    [InlineData(32080200192, false)]
    [InlineData(34359738368, false)] // 32 GB exactly: too small to be suspected
    [InlineData(0, false)]
    public void Only_a_number_that_was_typed_in_is_suspected(long bytes, bool suspected) => Assert.Equal(suspected, HealthCheck.Typed(bytes));

    [Fact]
    public void It_is_called_a_suspicion_and_only_for_USB()
    {
        var items = new List<HealthItem>();
        HealthCheck.RoundSize(items, [new() { Model = "T5 USB Device", Interface = "USB", SizeBytes = 1L << 40 }, new() { Model = "Array", Interface = "RAID", SizeBytes = 1L << 40 }, new() { Model = "Real", Interface = "USB", SizeBytes = 1000204886016 }]);
        Assert.Equal(["T5", "1024 GB"], Volt.Core.Localization.ArgText.Show(Assert.Single(items).Args, System.Globalization.CultureInfo.GetCultureInfo("en-US")));
        foreach (string part in new[] { "title", "detail", "advice" }) Assert.NotEqual($"health.usb.size.{part}", Loc.F($"health.usb.size.{part}", "T5", "1024 GB"));
        Assert.Equal("nav.diskspeed", new Volt.Desktop.ViewModels.HealthRow(items[0]).Destination);
    }
}
