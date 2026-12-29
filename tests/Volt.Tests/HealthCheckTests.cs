using Volt.Core.Model;
using Volt.Windows.Inventory;

namespace Volt.Tests;

public class HealthCheckTests
{
    [Theory]
    [InlineData("F4-3600C16-8GVKC", 3600)]
    [InlineData("CMK16GX4M2B3200C16", 3200)]
    [InlineData("AX4U320016G16A-CBK20", 3200)]
    [InlineData("CT8G4DFRA266.M16FG", 2666)]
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
    public void Mixed_kits_above_one_module_rating_are_not_reported_as_stock()
    {
        var items = new List<HealthItem>();
        HealthCheck.Memory(Snapshot(
            new RamModule { Slot = "DIMM_A1", PartNumber = "AX4U320016G16A-CBK20", CapacityBytes = 16L << 30, ConfiguredSpeed = 3200 },
            new RamModule { Slot = "DIMM_B1", PartNumber = "CT8G4DFRA266.M16FG", CapacityBytes = 8L << 30, ConfiguredSpeed = 3200 }), items);
        var above = Assert.Single(items, i => i.Key == "ram.above");
        Assert.Equal(["DIMM_B1", "3200", "2666"], above.Args);
        Assert.DoesNotContain(items, i => i.Key == "ram.speed");
        Assert.Contains(items, i => i.Key == "ram.mixed");
        Assert.DoesNotContain(items, i => i.Key == "ram.slow");
    }

    [Fact]
    public void Matching_modules_at_stock_speed_are_reported_as_such()
    {
        var items = new List<HealthItem>();
        HealthCheck.Memory(Snapshot(new RamModule { PartNumber = "KF436C17BB/8", ConfiguredSpeed = 3600 }), items);
        Assert.Contains(items, i => i.Key == "ram.speed" && i.Level == HealthLevel.Ok);
    }

    [Fact]
    public void Firmware_accepts_text_and_utf16_but_not_binary_noise()
    {
        Assert.Equal("113-X01", HardwareDetails.DecodeFirmware(System.Text.Encoding.Unicode.GetBytes("113-X01\0")));
        Assert.Equal("ABC", HardwareDetails.DecodeFirmware("ABC"));
        Assert.Null(HardwareDetails.DecodeFirmware(new byte[] { 1, 3, 5 }));
    }

    [Fact]
    public void Audio_format_validates_header_and_uses_valid_bit_depth()
    {
        var data = new byte[48];
        data[0] = 65;
        data[8] = 254;
        data[9] = 255;
        data[10] = 2;
        BitConverter.GetBytes(48000).CopyTo(data, 12);
        data[22] = 32;
        data[26] = 24;
        Assert.Equal("48000 Hz \u00b7 24 bit \u00b7 2 ch", HardwareDetails.AudioFormat(data));
        Assert.Null(HardwareDetails.AudioFormat(data[..12]));
        data[0] = 0;
        Assert.Null(HardwareDetails.AudioFormat(data));
    }

    [Fact]
    public void Usb_descriptor_version_is_not_the_negotiated_speed()
    {
        byte[] response = new byte[35];
        response[4] = 18;
        response[5] = 1;
        response[7] = 3;
        response[23] = 2;
        Assert.Equal("USB 3.00 \u00b7 High Speed", UsbLink.Describe(response, 0));
        Assert.Equal("USB 3.00 \u00b7 SuperSpeed+", UsbLink.Describe(response, 5));
        Assert.Null(UsbLink.Describe(response.AsSpan(0, 20), 0));
    }

    /// <summary>"USB 3.0 devices not using SuperSpeed" (superuser.com/questions/1664018).</summary>
    [Fact]
    public void A_USB_3_drive_in_an_old_port_is_told()
    {
        var info = new byte[35];
        info[23] = 2; // High Speed
        Assert.True(UsbLink.Held(info, 2));   // can do SuperSpeed and does not
        Assert.True(UsbLink.Held(info, 10));  // can do even more
        Assert.False(UsbLink.Held(info, 0));  // an old stick can do no more
        Assert.False(UsbLink.Held(info, 3));  // as it should be
        info[23] = 1;
        Assert.False(UsbLink.Held(info, 2));  // slower than USB 2.0: something else is wrong
        Assert.False(UsbLink.Held([], 2));
        var items = new List<HealthItem>();
        HealthCheck.SlowUsb(items, ["SanDisk Extreme"]);
        var item = Assert.Single(items);
        Assert.Contains("SanDisk Extreme", Volt.Desktop.Infrastructure.Loc.F("health.usb.slow.title", item.Args));
        Assert.Contains("USB 2.0", Volt.Desktop.ViewModels.DiskSpeedViewModel.Cause("unknown", null, false, oldUsb: true));
        Assert.Equal("", Volt.Desktop.ViewModels.DiskSpeedViewModel.Cause("unknown", null, false));
        Assert.NotNull(UsbLink.SlowDrives()); // asks the real PC
    }

    [Fact]
    public void Real_machine_check_runs_without_throwing()
    {
        var items = HealthCheck.Run(InventoryService.Capture(kernelDriverAvailable: false));
        Assert.NotEmpty(items);
        Assert.Contains(items, i => i.Area == "storage");
    }

    [Theory]
    [InlineData(0, "ram.above", HealthLevel.Info)]
    [InlineData(1, "ram.above", HealthLevel.Info)]
    [InlineData(5, "ram.aboveCrashes", HealthLevel.Warning)]
    public void Memory_beyond_its_rating_matters_on_a_pc_that_crashes(int blueScreens, string key, HealthLevel level)
    {
        var items = new List<HealthItem>();
        HealthCheck.Memory(Snapshot(new RamModule { Slot = "DIMM_B1", PartNumber = "CT8G4DFRA266.M16FG", CapacityBytes = 8L << 30, ConfiguredSpeed = 3200 }), items, blueScreens);
        Assert.Equal(level, Assert.Single(items, i => i.Key.StartsWith("ram.above", StringComparison.Ordinal) && i.Key == key).Level);
    }

    [Theory]
    [InlineData(45, 476, 1)] // the development PC: one page said "almost full", the other "in order"
    [InlineData(20, 476, 2)]
    [InlineData(5, 20, 2)]
    [InlineData(180, 2000, 0)]
    [InlineData(45, 120, 0)]
    public void Free_space_is_judged_the_same_everywhere(long freeGb, long totalGb, int level)
    {
        Assert.Equal(level, HealthCheck.SpaceLevel(freeGb << 30, totalGb << 30));
        Assert.Equal(level == 2, HealthCheck.LowSpace(freeGb << 30, totalGb << 30));
    }

    [Fact]
    public void Faulty_devices_are_named_and_leftovers_are_no_fault()
    {
        static DriverEntry D(string name, int code) => new(name, "System", "", "", "", true, code);
        var items = new List<HealthItem>();
        HealthCheck.Devices(items, [D(@"ROOT\AMDTOOLS64", 19), D("Good", 0)]);
        Assert.Contains(items, i => i is { Key: "devices.ok", Level: HealthLevel.Ok });
        Assert.Equal([@"ROOT\AMDTOOLS64"], Assert.Single(items, i => i.Key == "devices.leftover").Args);
        items.Clear();
        // A real device without a driver is a fault, and so is a software device that fails while running.
        HealthCheck.Devices(items, [D("Wi-Fi", 28), D(@"ROOT\THING", 43)]);
        Assert.Equal(["2", @"Wi-Fi, ROOT\THING"], Assert.Single(items, i => i.Key == "devices.problems").Args);
        Assert.DoesNotContain(items, i => i.Key is "devices.leftover" or "devices.ok");
    }
}
