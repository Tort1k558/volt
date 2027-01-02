using Volt.Windows.Inventory;
using Volt.Windows.Sources;
using Volt.Core.Model;

namespace Volt.Tests;

/// <summary>
/// Numbers recorded from real drives (github.com/linuxhw/SMART, CC-BY-4.0), no serial numbers. All of them together are judged by
/// tools/dev/health/truth.sh.
/// </summary>
public class DriveTruthTests
{
    private static DiskDetail Disk(string model, string media, long gb, params SmartAttribute[] smart) => new() { Model = model, MediaType = media, Interface = "SATA", Health = "healthy", SizeBytes = gb * 1_000_000_000, Smart = [.. smart] };
    private static SmartAttribute A(int id, long raw, int value = 100, int limit = 0, bool prefail = false) => new(id, DiskDetails.AttributeName(id), value, value, limit, raw, prefail);
    private static HealthLevel Level(DiskDetail d) => DiskVerdict.Of(d).Level;

    [Theory]
    [InlineData("FUJITSU MHV2100BH", "HDD", 100, 5, 0x7D000000000, 0)]
    [InlineData("FUJITSU MHV2100BH", "HDD", 100, 196, 0x1A2A0000, 0)]
    [InlineData("FUJITSU MHV2100BH PL", "HDD", 100, 5, 0x7CF00010001, 1)]
    [InlineData("FUJITSU MHY2120BH", "HDD", 120, 197, 0x33BB62E50003, 3)]
    [InlineData("MAXTOR STM3160215AS", "HDD", 160, 197, 0xFFFFFFFD, 0)] // below zero
    [InlineData("TS120GSSD25D-M", "SSD", 120, 198, 10484707104, 0)]
    [InlineData("ST2000DM001", "HDD", 2000, 197, 1512, 1512)]
    [InlineData("MB0500EAMZD", "HDD", 500, 184, 854, 854)]
    [InlineData("Example SSD", "SSD", 120, 184, 854, 0)]
    public void Packed_numbers_are_no_errors_and_errors_are_found(string model, string media, long gb, int id, long raw, long errors)
    {
        var d = Disk(model, media, gb, A(id, raw));
        Assert.Equal(errors, DiskVerdict.Errors(d, d.Smart[0]));
        Assert.Equal(errors > 0 ? HealthLevel.Warning : HealthLevel.Ok, Level(d));
    }

    [Fact]
    public void A_limit_of_age_is_no_failure_and_a_limit_of_failure_is()
    {
        Assert.Equal(HealthLevel.Ok, Level(Disk("WDC WD2500JB", "HDD", 250, A(4, 90000, 1, 40))));
        Assert.Equal(HealthLevel.Problem, Level(Disk("WDC WD2500JB", "HDD", 250, A(5, 2000, 1, 140, prefail: true))));
        Assert.Equal(HealthLevel.Problem, Level(Disk("MB0500EAMZD", "HDD", 500, A(184, 854, 1, 99)))); // with real errors the limit counts whatever its mark
        Assert.Equal(HealthLevel.Warning, Level(Disk("Example SSD", "SSD", 120, A(202, 99, 1, 5))));
    }

    [Theory]
    [InlineData(0, 100, 100, HealthLevel.Ok)] // Kingston SA1000, and 230 others: new drives that were called failing
    [InlineData(0, 100, 10, HealthLevel.Ok)]
    [InlineData(0, 5, 10, HealthLevel.Warning)]
    [InlineData(1, 5, 10, HealthLevel.Problem)]
    [InlineData(4, 100, 100, HealthLevel.Problem)]
    public void Spare_blocks_of_an_NVMe_drive(int warning, int spare, int limit, HealthLevel level) =>
        Assert.Equal(level, Level(new DiskDetail { Model = "Example", MediaType = "SSD", Interface = "NVMe", Health = "healthy", Nvme = new((byte)warning, 40, spare, limit, 3, 1, 1, 1, 1, 1, 0, 0, 0, 0) }));

    [Theory]
    [InlineData(13155L, "WDC WD10EZEX", "HDD", 13155L)]
    [InlineData(51969780L, "FUJITSU MHV2100BH PL", "HDD", null)] // seconds
    [InlineData(60000L, "TOSHIBA MK1661GSYN", "HDD", null)] // minutes
    [InlineData(5124107417L, "KBG40ZNS256G TOSHIBA MEMORY", "SSD", null)]
    [InlineData(null, "Example", "SSD", null)]
    public void Hours_that_cannot_be_hours_are_not_shown(long? told, string model, string media, long? hours) => Assert.Equal(hours, DiskDetails.HoursOf(told, model, media));

    [Theory]
    [InlineData("None", "")]
    [InlineData("Default string", "")]
    [InlineData(" AM4 ", "AM4")]
    [InlineData("KF432C16BB/8", "KF432C16BB/8")]
    public void What_the_maker_left_empty_is_no_answer(string told, string shown) => Assert.Equal(shown, PcMaker.Told(told));

    [Theory]
    [InlineData(0)]
    [InlineData(-46)]
    [InlineData(127)]
    [InlineData(255)]
    public void What_is_no_temperature_is_not_shown(int told)
    {
        Assert.Null(DiskDetails.PlausibleHeat(told));
        Assert.False(LhmSource.IsPlausible(MetricKind.Temperature, told, false));
        Assert.Equal(41, DiskDetails.PlausibleHeat(41));
    }
}
