using System.Globalization;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>Seen on the servers of GitHub, a PC quite unlike the one Volt is made on: what is not known must not look like a value.</summary>
public class ForeignPcTests
{
    [Fact]
    public void An_unknown_memory_speed_is_no_zero()
    {
        Assert.Equal("3200 MT/s", MemoryViewModel.SpeedText(3200));
        Assert.DoesNotContain("0", MemoryViewModel.SpeedText(0));
    }

    [Theory]
    [InlineData(70, 70)]
    [InlineData(255, null)]
    [InlineData(0, null)]
    [InlineData(null, null)]
    public void A_drive_has_no_limit_of_255_degrees(int? told, int? limit) => Assert.Equal(limit, DiskDetails.PlausibleLimit(told));

    [Fact]
    public void A_new_drive_is_counted_in_hours_and_days()
    {
        string Text(double hours) => DiskCard.UsedFor(hours, CultureInfo.InvariantCulture);
        Assert.StartsWith("3 ", Text(3));
        Assert.StartsWith("30 ", Text(720));
        Assert.StartsWith("1.5 ", Text(13241));
        Assert.Equal(3, new[] { Text(3), Text(720), Text(13241) }.Select(t => t[(t.IndexOf(' ') + 1)..]).Distinct().Count());
    }

    [Fact]
    public void A_device_without_a_name_is_called_unknown_and_keeps_its_code()
    {
        const string code = @"PCI\VEN_1022&DEV_1639";
        var row = new HealthRow(new("devices", "devices.problems", HealthLevel.Warning, "2", code + ", Some printer"));
        Assert.DoesNotContain("VEN_", row.Title);
        Assert.Contains("Some printer", row.Title);
        Assert.Contains(code, row.Detail);
        Assert.Empty(new HealthRow(new("devices", "devices.problems", HealthLevel.Warning, "1", "Some printer")).Detail);
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070", "nvidia")]
    [InlineData("AMD Radeon(TM) Graphics", "amd")]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", "intel")]
    [InlineData("Microsoft Hyper-V Video", "none")]
    [InlineData(null, "none")]
    public void The_graphics_page_speaks_about_the_card_that_is_there(string? card, string kind)
    {
        string key = OverclockViewModel.AdviceKey(card);
        Assert.Equal("oc.gpu.other." + kind, key);
        Assert.NotEqual(key, Volt.Desktop.Infrastructure.Loc.T(key));
    }
}
