using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"My PC" answers for every part whether it is all right and as fast as it can be. Slot names and links as real PCs report them.</summary>
public class PartNotesTests
{
    private static RamModule Module(string slot, string bank = "", int speed = 3600) => new() { Slot = slot, Bank = bank, PartNumber = "F4-3600C16-8GVKC", CapacityBytes = 8L << 30, ConfiguredSpeed = speed };
    private static List<HealthItem> Memory(params RamModule[] modules)
    {
        var items = new List<HealthItem>();
        HealthCheck.Memory(new ConfigSnapshot { RamModules = [.. modules] }, items);
        return items;
    }

    /// <summary>Intel since the 12th generation (github.com/xmrig/xmrig/issues/2754): this was called "one channel" and led to a warning.</summary>
    [Fact]
    public void The_channels_A_of_two_controllers_are_two_channels()
    {
        var items = Memory(Module("Controller0-ChannelA-DIMM1", "BANK 0"), Module("Controller1-ChannelA-DIMM1", "BANK 0"));
        Assert.DoesNotContain(items, i => i.Key == "ram.sameChannel");
        Assert.Equal(["2"], Assert.Single(items, i => i.Key == "ram.dual").Args);
    }

    /// <summary>AMD: every slot is called "DIMM 0" and only the bank tells the channel. Volt said nothing about channels there.</summary>
    [Theory]
    [InlineData("P0 CHANNEL A", "P0 CHANNEL B", "ram.dual")]
    [InlineData("P0 CHANNEL A", "P0 CHANNEL A", "ram.sameChannel")]
    [InlineData("P0 CHANNEL A", "P1 CHANNEL A", "ram.dual")] // two processors
    [InlineData("BANK 0", "BANK 1", "ram.channels")] // nobody tells
    [InlineData("P0 CHANNEL A", "", "ram.channels")] // half an answer is none
    [InlineData("CHANNEL 0", "CHANNEL 1", "ram.dual")] // "CHA" of the word itself is no channel A
    public void The_bank_tells_the_channel_where_the_slot_does_not(string first, string second, string key) =>
        Assert.Equal(key, Assert.Single(Memory(Module("DIMM 0", first), Module("DIMM 0", second)), i => i.Key is "ram.dual" or "ram.sameChannel" or "ram.channels").Key);

    [Theory]
    [InlineData("DIMM_A1", "A")]
    [InlineData("DIMMB2", "B")]
    [InlineData("ChannelB-DIMM0", "B")]
    [InlineData("CPU1_DIMM_A1", "1/A")]
    [InlineData("A1_DIMM0", "A")]
    [InlineData("DIMM 1", null)]
    [InlineData("SODIMM2", null)]
    [InlineData("DIMM_P0_A1", null)] // P is the processor and no channel
    [InlineData("", null)]
    public void Channels_are_read_and_not_guessed(string slot, string? channel) => Assert.Equal(channel, MemoryModules.Channel(slot, ""));

    [Theory]
    [InlineData("Any", 4, 4, 4, 4, LinkState.Full)]
    [InlineData("Any", 3, 4, 4, 4, LinkState.Slower)] // the development PC: a drive for PCIe 4.0 in a slot of 3.0
    [InlineData("Any", 4, 4, 2, 4, LinkState.Slower)]
    [InlineData("Any", 3, 3, 1, 4, LinkState.MuchSlower)]
    [InlineData("Any", 1, 5, 4, 4, LinkState.Resting)] // CrystalDiskInfo issue 230: "PCIe 1.0 x4" on a drive that is fast
    [InlineData("Samsung SSD 990 EVO Plus 1TB", 5, 5, 2, 4, LinkState.Full)] // CrystalDiskInfo issue 320
    [InlineData("Samsung SSD 990 EVO Plus 1TB", 4, 5, 4, 4, LinkState.Full)]
    [InlineData("Samsung SSD 990 EVO Plus 1TB", 3, 5, 4, 4, LinkState.Slower)]
    [InlineData("Samsung SSD 9100 PRO 1TB", 4, 5, 4, 4, LinkState.Slower)]
    public void The_link_of_a_drive_is_judged(string model, int speed, int maxSpeed, int width, int maxWidth, LinkState state) =>
        Assert.Equal(state, DriveLinks.Of(new(speed, maxSpeed, width, maxWidth), model)!.State);

    [Fact]
    public void What_a_drive_can_do_is_not_exaggerated()
    {
        Assert.Equal("PCIe 4.0 ×4", DriveLinks.Of(new(3, 5, 4, 4), "Samsung SSD 990 EVO 2TB")!.Can);
        Assert.Null(DriveLinks.Of(new(0, 4, 4, 4), "Any"));
        Assert.Null(DriveLinks.Of(new(4, 9, 4, 4), "Any"));
    }

    [Theory]
    [InlineData(0x000E, 0x0006, LinkState.Full, "SATA 6 Gbit/s")]
    [InlineData(0x850E, 0x0084, LinkState.Slower, "SATA 3 Gbit/s")] // other bits are set as well
    [InlineData(0x000E, 0x0002, LinkState.MuchSlower, "SATA 1.5 Gbit/s")]
    [InlineData(0x0006, 0x0004, LinkState.Full, "SATA 3 Gbit/s")] // an old drive that can do no more
    [InlineData(0x000E, 0x0000, null, "")] // does not tell the speed in use
    [InlineData(0x0000, 0x0006, null, "")]
    [InlineData(0xFFFF, 0xFFFF, null, "")]
    [InlineData(0x0006, 0x0006, null, "")] // faster than it can: nonsense
    public void The_port_of_a_SATA_drive_is_read(int known, int now, LinkState? state, string name)
    {
        var identity = new byte[512];
        BitConverter.GetBytes((ushort)known).CopyTo(identity, 152);
        BitConverter.GetBytes((ushort)now).CopyTo(identity, 154);
        var link = DriveLinks.OfIdentity(identity);
        Assert.Equal(state, link?.State);
        Assert.Equal(name, link?.Now ?? "");
        Assert.Null(DriveLinks.OfIdentity(identity.AsSpan(0, 100)));
    }

    [Theory]
    [InlineData(4, 16, false, "pcie.narrow", HealthLevel.Warning)]
    [InlineData(8, 16, false, "pcie.eight", HealthLevel.Info)] // usual in laptops
    [InlineData(8, 8, false, "pcie.ok", HealthLevel.Ok)]
    [InlineData(16, 16, true, "pcie.internal", HealthLevel.Info)]
    public void The_link_of_a_card_is_judged(int width, int maxWidth, bool inside, string key, HealthLevel level)
    {
        var item = HealthCheck.OfCard("Card", new(4, 4, width, maxWidth, inside));
        Assert.Equal((key, level), (item.Key, item.Level));
    }

    [Fact]
    public void Two_equal_drives_keep_their_own_lines()
    {
        static DiskDetail Disk(int number, DriveLink? link, bool read) => new() { Model = "Same", Health = "healthy", DiskNumber = number, Link = link, ReliabilityAvailable = read, PowerOnHours = read ? 5 : null };
        List<DiskDetail> disks = [Disk(0, DriveLinks.Of(new(4, 4, 1, 4), "Same"), true), Disk(1, null, false)];
        var items = disks.Select(HealthCheck.OfDrive).ToList();
        HealthCheck.Links(items, disks);
        Assert.Equal([HealthLevel.Warning, HealthLevel.Ok], PartNotes.For("disk:0", items).Select(n => n.Level));
        // Windows alone calls it healthy: that is no green tick.
        Assert.Equal(HealthLevel.NotChecked, Assert.Single(PartNotes.For("disk:1", items)).Level);
        Assert.Equal(2, PartNotes.Findings("storage", items).Count);
        Assert.Empty(PartNotes.For("disk:2", items)); // nothing is known, so nothing is said
        Assert.Empty(PartNotes.For("", items));
    }

    [Fact]
    public void Every_note_has_words_and_an_explanation()
    {
        // Every finding that can stand on a card. What is not all right needs a title and a detail or an advice on the page of its part.
        string[] fine = ["ram.speed", "ram.dual", "pcie.ok", "link.full", "display.ok", "disk.good"];
        string[] other = ["ram.slow", "ram.limited", "display.saving", "ram.speedUnknownRating", "ram.above", "ram.aboveCrashes", "ram.single", "ram.sameChannel", "ram.channels", "pcie.narrow", "pcie.eight", "pcie.idle", "pcie.internal",
            "gpudriver.none", "disk.failing", "disk.errors", "disk.grown", "disk.cable", "disk.settled", "disk.noCounters", "disk.unknown", "disk.unsure", "link.slow", "link.sata", "link.rest", "usb.slow", "display.lowRefresh", "display.chroma",
            "power.saver", "power.battery", "battery.weak", "battery.worn"];
        var loc = Loc.Instance.Localizer;
        foreach (string key in fine.Concat(other)) Assert.True(loc.Has("fit." + key), key);
        foreach (string key in other)
        {
            Assert.True(loc.Has($"health.{key}.title"), key);
            Assert.True(loc.Has($"health.{key}.detail") || loc.Has($"health.{key}.advice"), key);
            // Drives and monitors are told apart by their number, all others by the kind of the finding.
            if (key.Split('.')[0] is not ("disk" or "link" or "usb" or "display")) Assert.NotEqual("", PartNotes.PartOf(new HealthItem("", key, HealthLevel.Info, "a")));
        }
    }

    [Fact]
    public void The_short_text_tells_parts_and_what_is_wrong_with_them()
    {
        var items = Memory(Module("DIMM_A2", speed: 2133), Module("DIMM_B2", speed: 2133));
        string text = PartNotes.Brief([(new InfoRow("CPU", "Some CPU"), []), (new InfoRow("RAM", "16 GB"), PartNotes.For("ram", items))], "1.0");
        var lines = text.Split(Environment.NewLine);
        Assert.Equal(["CPU: Some CPU", $"RAM: 16 GB [{Loc.F("fit.ram.slow", "2133", "3600")}]", "Volt 1.0"], lines); // what is fine needs no words
    }

    [Fact]
    public void The_real_PC_is_judged_without_failing()
    {
        var snapshot = InventoryService.Capture(kernelDriverAvailable: false);
        var items = HealthCheck.OfParts(snapshot, Displays.Read()).Concat(HealthCheck.OfDrives(DiskDetails.Read())).ToList();
        Assert.DoesNotContain(items, i => i.Key == "failed");
        Assert.All(snapshot.Disks, d => Assert.NotEmpty(PartNotes.For($"disk:{d.Number}", items)));
        Assert.Null(SataWear.Identity(250)); // no such drive
    }
}
