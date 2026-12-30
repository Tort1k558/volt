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

    /// <summary>Written by version 1.0.0-beta.29, which knew neither the bank of a module nor the number of a drive.</summary>
    private const string Stored = """
        {"TakenUtc":"2026-12-01T10:00:00Z","Os":{"Name":"Windows 11","DisplayVersion":"25H2","Build":"26200.1","Architecture":"x64"},"Cpu":{"Name":"Ryzen","Cores":6,"Threads":12,"BaseMhz":3600},
        "Board":{"Manufacturer":"ASUS","Product":"B850","BiosVersion":"1","BiosDate":"2026-01-01"},
        "RamModules":[{"Slot":"DIMM 1","Manufacturer":"X","PartNumber":"P","CapacityBytes":17179869184,"ConfiguredSpeed":6000},{"Slot":"DIMM 1","Manufacturer":"X","PartNumber":"P","CapacityBytes":17179869184,"ConfiguredSpeed":6000}],
        "RamTotalBytes":34359738368,"Gpus":[{"Name":"Card","DriverVersion":"1","DriverDate":"2026-01-01","DedicatedMemoryBytes":8589934592,"BasicDriver":false}],
        "Disks":[{"Model":"First","SizeBytes":1000204886016,"Interface":"NVMe","MediaType":"SSD"},{"Model":"Second","SizeBytes":2000398934016,"Interface":"SATA","MediaType":"HDD"}],
        "Conditions":{"PowerPlan":"Balanced","OnAcPower":true,"DisplayWidth":2560,"DisplayHeight":1440,"DisplayRefreshHz":144,"Elevated":true,"KernelDriverAvailable":true},"Drivers":[]}
        """;

    private static ConfigSnapshot SamePcToday(int firstDrive, int secondDrive)
    {
        var s = System.Text.Json.JsonSerializer.Deserialize<ConfigSnapshot>(Stored)!;
        (s.RamModules[0].Bank, s.RamModules[1].Bank) = ("P0 CHANNEL A", "P0 CHANNEL B");
        (s.Disks[0].Number, s.Disks[1].Number) = (firstDrive, secondDrive);
        return s;
    }

    [Fact]
    public void New_knowledge_about_the_same_PC_is_no_change()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<ConfigSnapshot>(Stored)!;
        Assert.Equal(("", -1), (old.RamModules[0].Bank, old.Disks[0].Number));
        ConfigSnapshot now = SamePcToday(0, 1), renumbered = SamePcToday(1, 0);
        // Windows numbers drives anew at any start, and lists them in that order.
        renumbered.Disks.Reverse();
        Assert.Empty(ConfigHistory.Compare(old, now));
        Assert.Empty(ConfigHistory.Compare(now, old));
        Assert.Empty(ConfigHistory.Compare(now, renumbered));
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        Assert.True(db.AddConfigIfChanged(old));
        Assert.False(db.AddConfigIfChanged(now));
        Assert.False(db.AddConfigIfChanged(renumbered));
        Assert.Single(db.ConfigHistory());
        now.Disks[0].Model = "Third"; // a real change is still seen
        Assert.NotEmpty(ConfigHistory.Compare(old, now));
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
