using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;
using static Volt.Windows.Inventory.ExtendedInventory;

namespace Volt.Tests;

/// <summary>What batteries and monitors tell of themselves, also when it is nonsense. All monitors of a public collection: tools/dev/pc/edid.sh.</summary>
public class BatteryAndMonitorTests
{
    private static readonly Dictionary<string, long> None = [];
    private static BatteryInfo One(long designed, long full, long cycles = 0, long capabilities = 0) =>
        Assert.Single(BatteriesOf([new("a", "Primary", designed, capabilities)], new Dictionary<string, long> { ["a"] = full }, new Dictionary<string, long> { ["a"] = cycles }, None, [("Primary", 63)]));

    [Theory]
    [InlineData(47520, 27380, 0, 42)] // three real laptops, kamranliaquatali-sys/real-laptop-battery-reports, CC BY 4.0
    [InlineData(99470, 24800, 0, 75)]
    [InlineData(53015, 39189, 454, 26)]
    [InlineData(50000, 51800, 3, 0)] // a new one often holds a little more
    [InlineData(uint.MaxValue, 40000, 10, null)] // "not known" was 100 % worn
    [InlineData(50000, uint.MaxValue, 10, null)]
    [InlineData(0, 40000, 10, null)]
    [InlineData(50000, 0, 10, null)]
    [InlineData(4400, 48000, 10, null)] // mAh against mWh
    [InlineData(50000, 50000, 640, null)] // repeats the plan for ever
    [InlineData(50000, 50000, 2, 0)]
    public void Wear_is_told_only_when_the_battery_tells_it(long designed, long full, long cycles, int? wear)
    {
        var b = One(designed, full, cycles);
        Assert.Equal(wear, double.IsFinite(b.WearPercent) ? (int)Math.Round(b.WearPercent) : null);
        var items = new List<HealthItem>();
        HealthCheck.Battery(items, [b], null);
        Assert.Equal(wear >= 40, items.Exists(i => i.Rule == "battery.worn"));
        Assert.DoesNotContain("NaN", string.Join(" ", BatterySection.Of([b], null, null).Rows.Select(r => r.Value)));
        Assert.DoesNotContain("4,294", string.Join(" ", BatterySection.Of([b], null, null).Rows.Select(r => r.Value)));
    }

    [Fact]
    public void Two_batteries_keep_their_own_numbers()
    {
        // The first does not count its charges, and Windows lists them the other way round.
        var two = BatteriesOf([new("int", "Internal", 24000, 0), new("ext", "Removable", 48000, 0)], new Dictionary<string, long> { ["ext"] = 20000, ["int"] = 23000 }, new Dictionary<string, long> { ["ext"] = 700 }, new Dictionary<string, long> { ["ext"] = 10000, ["int"] = 23000 }, [("Removable", 50), ("Internal", 100)]);
        Assert.Equal([("Internal", (int?)null, (int?)100, 4), ("Removable", 700, 50, 58)], two.Select(b => (b.Name, b.Cycles, b.ChargePercent, (int)Math.Round(b.WearPercent))));
    }

    [Fact]
    public void A_power_supply_with_units_of_its_own_shows_no_mWh()
    {
        var b = One(100, 80, capabilities: 0x40000000);
        Assert.Equal(20, b.WearPercent, 3);
        Assert.DoesNotContain("mWh", BatterySection.Capacity(b));
        Assert.Equal(63, Assert.Single(BatteriesOf([], None, None, None, [("UPS", 63)])).ChargePercent);
    }

    private static byte[] Edid(params byte[] range) { var d = new byte[128]; new byte[] { 0, 0, 0, 0xfd }.Concat(range).ToArray().CopyTo(d, 72); return d; }

    [Theory]
    [InlineData(0, 48, 144, 30, 222, "48–144 Hz · 30–222 kHz")]
    [InlineData(2, 48, 25, 30, 200, "48–280 Hz · 30–200 kHz")] // 280 Hz does not fit into a byte
    [InlineData(14, 48, 25, 160, 160, "48–280 Hz · 415–415 kHz")]
    [InlineData(8, 48, 180, 255, 16, "48–180 Hz · 255–271 kHz")]
    [InlineData(1, 48, 180, 30, 200, null)]
    [InlineData(0, 0, 0, 0, 0, null)]
    public void Fast_monitors_have_a_range_too(byte marks, byte low, byte high, byte slow, byte fast, string? range) =>
        Assert.Equal(range is null ? [] : [range], HardwareDetails.RangesOf(Edid(marks, low, high, slow, fast)));

    [Fact]
    public void A_shape_is_no_size()
    {
        Assert.Null(HardwareDetails.SizeOf(16, 9));
        Assert.Null(HardwareDetails.SizeOf(160, 90));
        Assert.Null(HardwareDetails.SizeOf(0, 34));
        Assert.Equal((60, 34), HardwareDetails.SizeOf(60, 34));
    }
}
