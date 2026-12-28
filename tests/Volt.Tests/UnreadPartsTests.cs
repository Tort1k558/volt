using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Storage;

namespace Volt.Tests;

/// <summary>
/// When Windows did not answer at one start, the history said that board, memory and drives had been taken out, and at the next start
/// that they had been put in again.
/// </summary>
public class UnreadPartsTests
{
    private static ConfigSnapshot Whole(int ram = 16) => new()
    {
        Os = new() { Name = "Windows 11", Build = "26200" }, Cpu = new() { Name = "CPU" }, Board = new() { Manufacturer = "M", Product = "Board", BiosVersion = "1" }, RamTotalBytes = (long)ram << 30,
        RamModules = [new() { Slot = "A1", CapacityBytes = (long)ram << 30, Manufacturer = "X", PartNumber = "Y" }], Gpus = [new() { Name = "GPU", DriverVersion = "1" }], Disks = [new() { Model = "SSD", SizeBytes = 1_000_000_000_000 }], Drivers = ["Net|X|1"],
    };
    /// <summary>What is left without the service for hardware questions.</summary>
    private static ConfigSnapshot Unanswered() => new() { Os = Whole().Os, Cpu = Whole().Cpu, RamTotalBytes = Whole().RamTotalBytes };

    [Fact]
    public void Parts_that_were_not_read_are_no_change()
    {
        Assert.Empty(ConfigHistory.Compare(Whole(), Unanswered()));
        Assert.Empty(ConfigHistory.Compare(Unanswered(), Whole()));
        Assert.Contains(ConfigHistory.Compare(Whole(), Whole(32)), c => c.Item == "RAM");
        var second = Whole();
        second.Disks.Add(new() { Model = "HDD", SizeBytes = 2_000_000_000_000 });
        Assert.Equal("HDD", Assert.Single(ConfigHistory.Compare(Whole(), second)).Item);
        Assert.Equal("HDD", Assert.Single(ConfigHistory.Compare(second, Whole())).Item);
    }

    [Fact]
    public void An_incomplete_reading_is_not_stored()
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "volt-unread-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var db = VoltDatabase.Open(dir))
            {
                Assert.True(db.AddConfigIfChanged(Whole()));
                Assert.False(db.AddConfigIfChanged(Unanswered()));
                Assert.False(db.AddConfigIfChanged(Whole()));
                Assert.True(db.AddConfigIfChanged(Whole(32)));
                Assert.Equal(2, db.ConfigHistory().Count);
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); System.IO.Directory.Delete(dir, recursive: true); }
    }
}
