using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>An SSD that says nothing about its wear was shown with "100 % left", whatever its age.</summary>
public class DiskWearTests
{
    private static DiskDetail Ssd(int? fromWindows) => new()
    {
        Model = "Example SATA SSD", Interface = "SATA", MediaType = "SSD", SizeBytes = 480_103_981_056, Health = "healthy",
        ReliabilityAvailable = true, PowerOnHours = 43_000, WearPercent = DiskDetails.WearOf("SSD", fromWindows),
    };

    [Fact]
    public void Nothing_is_promised_when_the_drive_does_not_tell()
    {
        var card = new DiskCard(Ssd(0), true);
        Assert.DoesNotContain("%", card.LifeText);
        Assert.Equal("ok", card.HealthKind); // nothing speaks against it either
        Assert.Contains(card.Rows, r => r.Value == Loc.T("disk.wearUnknown"));

        var told = new DiskCard(Ssd(31), true);
        Assert.Equal("69%", told.LifeText);
        Assert.DoesNotContain(told.Rows, r => r.Value == Loc.T("disk.wearUnknown"));

        // Only a zero and nothing else: then not even the counters were read, and there is no green tick.
        var silent = new DiskDetail { Model = "Example", MediaType = "SSD", Health = "healthy", ReliabilityAvailable = true, WearPercent = DiskDetails.WearOf("SSD", 0) };
        Assert.False(silent.CountersRead);
        Assert.Equal("none", new DiskCard(silent, true).HealthKind);
    }

    [Fact]
    public void A_new_NVMe_drive_may_say_zero()
    {
        var card = new DiskCard(new DiskDetail { Model = "Example NVMe", MediaType = "SSD", Health = "healthy", WearPercent = 0, PowerOnHours = 3, ReliabilityAvailable = true }, true);
        Assert.Equal("100%", card.LifeText);
    }
}
