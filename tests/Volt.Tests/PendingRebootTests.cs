using Volt.Windows.Inventory;

namespace Volt.Tests;

public class PendingRebootTests
{
    [Fact]
    public void A_pending_restart_is_a_note_and_no_fault()
    {
        var items = new List<HealthItem>();
        HealthCheck.PendingReboot(items, ["update"]);
        HealthCheck.PendingReboot(items, []);
        Assert.Equal(HealthLevel.Info, items[0].Level);
        Assert.Equal("reboot.none", items[1].Key);
    }

    [Fact]
    public void Real_registry_can_be_read() => Assert.NotNull(HealthCheck.RebootReasons());
}
