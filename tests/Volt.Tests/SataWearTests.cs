using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>The page of device statistics for flash memory, as the ATA standard lays it out. Real drives of this kind are on no server.</summary>
public class SataWearTests
{
    private static byte[] Page(byte used, byte flags, byte number = 7)
    {
        var page = new byte[512];
        (page[0], page[2], page[8], page[15]) = (1, number, used, flags);
        return page;
    }

    [Theory]
    [InlineData(31, 0xC0, 31)]
    [InlineData(0, 0xC0, 0)] // told by the drive, so it is real
    [InlineData(140, 0xC0, 140)] // more than the maker has promised
    [InlineData(31, 0xE0, 31)]
    [InlineData(31, 0x80, null)] // known to the drive but not filled in
    [InlineData(31, 0x00, null)]
    public void Only_a_value_the_drive_stands_by_counts(byte used, byte flags, int? expected) => Assert.Equal(expected, SataWear.Used(Page(used, flags)));

    [Fact]
    public void Other_answers_are_no_answer()
    {
        Assert.Null(SataWear.Used(Page(31, 0xC0, number: 1)));
        Assert.Null(SataWear.Used(new byte[512]));
        Assert.Null(SataWear.Used([]));
        var list = new byte[512];
        Assert.False(SataWear.Has(list));
        list[8] = 8; // pages 0 to 7
        Assert.True(SataWear.Has(list));
        list[8] = 6;
        Assert.False(SataWear.Has(list));
        Array.Fill(list, (byte)0xFF);
        Assert.False(SataWear.Has(list));
        Assert.Null(SataWear.Read(250)); // no such drive
    }
}
