using Volt.Windows.Inventory;

namespace Volt.Tests;

public class DeviceIdTests
{
    [Theory]
    [InlineData(@"ROOT\AMDTOOLS64\0000", @"ROOT\AMDTOOLS64")]
    [InlineData(@"USB\VID_046D&PID_C52B\5&2F3A9B1&0&3", @"USB\VID_046D&PID_C52B")]
    [InlineData("", "?")]
    [InlineData(null, "?")]
    public void Instance_part_with_possible_serial_is_dropped(string? id, string expected) =>
        Assert.Equal(expected, DriverInventory.DeviceIdWithoutInstance(id));
}
