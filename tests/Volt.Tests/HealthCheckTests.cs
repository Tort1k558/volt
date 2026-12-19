using Volt.Core.Model;
using Volt.Windows.Inventory;

namespace Volt.Tests;

public class HealthCheckTests
{
    [Theory]
    [InlineData("F4-3600C16-8GVKC", 3600)]
    [InlineData("CMK16GX4M2B3200C16", 3200)]
    [InlineData("AX4U320016G16A-CBK20", 3200)]
    [InlineData("CT8G4DFRA266.M16FG", null)]
    [InlineData("KF436C17BB/8", 3600)]
    [InlineData("KF560C36-16", 6000)]
    [InlineData("", null)]
    public void Rated_speed_is_read_from_common_part_numbers(string part, int? expected) =>
        Assert.Equal(expected, HealthCheck.RatedSpeedFromPart(part));

    private static ConfigSnapshot Snapshot(params RamModule[] modules) => new() { RamModules = modules.ToList() };

    [Fact]
    public void Memory_below_its_rating_is_reported()
    {
        var items = new List<HealthItem>();
        HealthCheck.Memory(Snapshot(
            new RamModule { Slot = "DIMM_A2", PartNumber = "F4-3600C16-8GVKC", CapacityBytes = 8L << 30, ConfiguredSpeed = 2133 },
            new RamModule { Slot = "DIMM_B2", PartNumber = "F4-3600C16-8GVKC", CapacityBytes = 8L << 30, ConfiguredSpeed = 2133 }), items);
        var slow = Assert.Single(items, i => i.Key == "ram.slow");
        Assert.Equal(HealthLevel.Warning, slow.Level);
        Assert.Equal(["2133", "3600"], slow.Args);
        Assert.Contains(items, i => i.Key == "ram.dual");
    }

    [Fact]
    public void Two_modules_in_one_channel_and_single_module_are_reported()
    {
        var items = new List<HealthItem>();
        HealthCheck.Memory(Snapshot(
            new RamModule { Slot = "DIMM_A1", PartNumber = "X", CapacityBytes = 8L << 30, ConfiguredSpeed = 3200 },
            new RamModule { Slot = "DIMM_A2", PartNumber = "X", CapacityBytes = 8L << 30, ConfiguredSpeed = 3200 }), items);
        Assert.Contains(items, i => i.Key == "ram.sameChannel");

        var single = new List<HealthItem>();
        HealthCheck.Memory(Snapshot(new RamModule { Slot = "DIMM_A1", PartNumber = "X", CapacityBytes = 8L << 30, ConfiguredSpeed = 3200 }), single);
        Assert.Contains(single, i => i.Key == "ram.single");
    }

    [Fact]
    public void Matching_speed_and_mixed_kits_are_reported_honestly()
    {
        var items = new List<HealthItem>();
        HealthCheck.Memory(Snapshot(
            new RamModule { Slot = "DIMM_A1", PartNumber = "AX4U320016G16A-CBK20", CapacityBytes = 16L << 30, ConfiguredSpeed = 3200 },
            new RamModule { Slot = "DIMM_B1", PartNumber = "CT8G4DFRA266.M16FG", CapacityBytes = 8L << 30, ConfiguredSpeed = 3200 }), items);
        Assert.Contains(items, i => i.Key == "ram.speed" && i.Level == HealthLevel.Ok);
        Assert.Contains(items, i => i.Key == "ram.mixed");
        Assert.DoesNotContain(items, i => i.Key == "ram.slow");
    }

    [Fact]
    public void Real_machine_check_runs_without_throwing()
    {
        var items = HealthCheck.Run(InventoryService.Capture(kernelDriverAvailable: false));
        Assert.NotEmpty(items);
        Assert.Contains(items, i => i.Area == "storage");
    }
}
