using Volt.Windows.Inventory;

namespace Volt.Tests;

public class MemoryModuleTests
{
    [Theory]
    [InlineData("CT8G4DFRA266.M16FG", 2666)]
    [InlineData("CT16G4DFD832A.C16FE", 3200)]
    [InlineData("CT16G4DFRA32A.M16FR", 3200)]
    [InlineData("AX4U320016G16A-CBK20", 3200)]
    [InlineData("AD4U26668G19-SGN", 2666)]
    [InlineData("MTA8ATF1G64AZ-2G6E1", 2666)]
    [InlineData("M378A1K43DB2-CVF", 2933)]
    [InlineData("M378A1K43EB2-CWE", 3200)]
    [InlineData("HMA81GU6CJR8N-VK", 2666)]
    [InlineData("KF432C16BB/16", 3200)]
    [InlineData("HX432C16PB3K2/16", 3200)]
    [InlineData("KVR26N19S8/8", 2666)]
    [InlineData("CMK16GX4M2B3200C16", 3200)]
    [InlineData("CMH32GX5M2B5600C36", 5600)]
    [InlineData("F4-3600C16D-32GTZNC", 3600)]
    [InlineData("F5-6000J3038F16GX2-TZ5RK", 6000)]
    [InlineData("TF3D416G3200HC16F", 3200)]
    [InlineData("PVS416G320C6K", 3200)]
    public void Rated_speed_is_decoded(string part, int mts) => Assert.Equal(mts, MemoryModules.RatedSpeed(part).Mts);

    [Fact]
    public void Unknown_part_numbers_are_not_guessed() => Assert.Null(MemoryModules.RatedSpeed("9905701-017.A00G").Mts);

    [Fact]
    public void Above_and_below_rating()
    {
        var crucial = new MemoryModule("DIMM_B1", "Crucial", "CT8G4DFRA266", 8L << 30, 3200, 2666, "crucial", 4);
        Assert.True(crucial.AboveRating);
        Assert.False((crucial with { ConfiguredMts = 2666 }).AboveRating);
        Assert.True((crucial with { RatedMts = 3600, ConfiguredMts = 2133 }).BelowRating);
    }

    [Fact]
    public void Real_modules_are_read() => Assert.All(MemoryModules.Read(), m => Assert.True(m.CapacityBytes > 0));
}
