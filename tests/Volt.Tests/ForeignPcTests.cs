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

    private const string First = @"SCSI\Disk&Ven_WDC&Prod_WDS240G2G0A-00JH\4&1&0&000000", Second = @"SCSI\Disk&Ven_WDC&Prod_WDS240G2G0A-00JH\4&1&0&010000", Model = "WDC WDS240G2G0A-00JH30";

    [Fact]
    public void Two_equal_drives_have_their_own_smart_values()
    {
        string[] smart = [First + "_0", Second.ToUpperInvariant() + "_0"];
        Assert.Equal(smart[0], DiskDetails.InstanceOf(smart, First, Model, 2));
        Assert.Equal(smart[1], DiskDetails.InstanceOf(smart, Second, Model, 2));
        Assert.Null(DiskDetails.InstanceOf(smart, null, Model, 2)); // nothing is better than the values of the other drive
        Assert.Null(DiskDetails.InstanceOf([smart[0]], Second, Model, 2)); // only one of them answers, and it is not this one
        Assert.Equal(smart[0], DiskDetails.InstanceOf([smart[0]], null, Model, 1)); // no doubt possible
        Assert.Null(DiskDetails.InstanceOf(smart, @"SCSI\Disk&Ven_WDC&Prod_WDS240G2G0A-00JH\4&1&0&0", Model, 2)); // the beginning of a name is not the name
    }

    [Fact]
    public void Home_lists_equal_drives_one_by_one()
    {
        Volt.Core.Model.DeviceInfo D(string key, string name) => new(key, Volt.Core.Model.DeviceKind.Storage, name);
        Assert.Equal([("a", "Same (1)"), ("b", "Same (2)"), ("c", "Other")], OverviewViewModel.DriveLabels([D("a", "Same"), D("b", "Same"), D("c", "Other"), D("a", "Same")]));
    }

    [Fact]
    public void Empty_counters_are_no_proof_of_health()
    {
        Assert.False(new DiskDetail { ReliabilityAvailable = true }.CountersRead);
        Assert.True(new DiskDetail { ReliabilityAvailable = true, PowerOnHours = 5 }.CountersRead);
    }

    [Fact]
    public void Nobody_is_sent_to_the_drivers_of_another_maker()
    {
        Assert.Contains("nvidia.com", DriverUpdatesPanel.MakerPage("NVIDIA GeForce RTX 4070"));
        Assert.Contains("intel.com", DriverUpdatesPanel.MakerPage("Intel(R) UHD Graphics 630"));
        Assert.Contains("amd.com", DriverUpdatesPanel.MakerPage("AMD Radeon RX 6700 XT"));
        Assert.Null(DriverUpdatesPanel.MakerPage("Microsoft Hyper-V Video")); // it used to lead to AMD
        Assert.Null(DriverUpdatesPanel.MakerPage(""));
    }

    [Fact]
    public void The_list_of_drivers_does_not_show_a_code_as_a_name()
    {
        const string code = @"PCI\VEN_1022&DEV_1639";
        var row = new DriverRow(new(code, "", "", "", "", true, 28));
        Assert.DoesNotContain("VEN_", row.Device);
        Assert.Equal(code, row.Entry.Device);
        Assert.Equal("Disk drive", new DriverRow(new("Disk drive", "", "", "", "", true, 0)).Device);
    }
}
