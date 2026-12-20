using Volt.Windows.Inventory;

namespace Volt.Tests;

public class PendingRebootTests
{
    [Fact]
    public void Reasons_turn_into_a_warning()
    {
        var items = new List<HealthItem>();
        HealthCheck.PendingReboot(items, ["update"]);
        HealthCheck.PendingReboot(items, []);
        Assert.Equal(HealthLevel.Warning, items[0].Level);
        Assert.Equal("reboot.none", items[1].Key);
    }

    [Fact]
    public void Real_registry_can_be_read() => Assert.NotNull(HealthCheck.RebootReasons());
}
