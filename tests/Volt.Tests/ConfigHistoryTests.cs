using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Storage;

namespace Volt.Tests;

public class ConfigHistoryTests
{
    private static ConfigSnapshot Snap(string bios, string gpuDriver, int ramGb, params string[] drivers) => new()
    {
        Cpu = new CpuInfo { Name = "Ryzen" },
        Board = new BoardInfo { Manufacturer = "ASUS", Product = "B450", BiosVersion = bios, BiosDate = "2024" },
        RamTotalBytes = (long)ramGb << 30,
        RamModules = [new RamModule { Slot = "A1", CapacityBytes = (long)ramGb << 30, ConfiguredSpeed = 3200 }],
        Gpus = [new GpuInfo { Name = "RX 6700 XT", DriverVersion = gpuDriver, DedicatedMemoryBytes = 12L << 30 }],
        Os = new OsInfo { Name = "Windows 11", Build = "26100" },
        Drivers = drivers.ToList(),
    };

    [Fact]
    public void Bios_gpu_driver_memory_and_drivers_changes_are_found()
    {
        var a = Snap("4602", "31.0", 16, "Audio|Realtek|1", "Old|X|1");
        var b = Snap("4622", "32.0", 24, "Audio|Realtek|1", "New|Y|2");
        var changes = ConfigHistory.Compare(a, b);
        Assert.Contains(changes, c => c.Category == "bios" && c.Before.StartsWith("4602") && c.After.StartsWith("4622"));
        Assert.Contains(changes, c => c.Category == "gpudriver" && c.After.StartsWith("32.0"));
        Assert.Contains(changes, c => c.Category == "memory" && c.Item == "RAM" && c.After == "24 GB");
        Assert.Contains(changes, c => c.Category == "driver" && c.Item == "New" && c.Before == "");
        Assert.Contains(changes, c => c.Category == "driver" && c.Item == "Old" && c.After == "");
        Assert.DoesNotContain(changes, c => c.Item == "Audio");
        Assert.Equal("bios", changes[0].Category); // hardware/firmware first
    }

    [Fact]
    public void Missing_driver_lists_are_not_reported_as_removals()
    {
        var a = Snap("1", "1", 16, "Audio|Realtek|1");
        var b = Snap("1", "1", 16);
        Assert.Empty(ConfigHistory.Compare(a, b));
    }

    [Fact]
    public void Database_stores_only_changed_configurations()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        Assert.True(db.AddConfigIfChanged(Snap("1", "1", 16)));
        Assert.False(db.AddConfigIfChanged(Snap("1", "1", 16)));
        Assert.True(db.AddConfigIfChanged(Snap("2", "1", 16)));
        var history = db.ConfigHistory();
        Assert.Equal(2, history.Count);
        Assert.Equal("2", history[1].Snapshot.Board.BiosVersion);
    }
}
