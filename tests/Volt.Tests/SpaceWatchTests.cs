using Volt.Windows.Space;

namespace Volt.Tests;

public class SpaceWatchTests
{
    private const long Gb = 1L << 30;

    private static List<double> Warnings(long totalGb, params double[] freeGb)
    {
        var w = new SpaceWatch();
        return freeGb.Where(f => w.Look((long)(f * Gb), totalGb * Gb)).ToList();
    }

    [Fact]
    public void A_drive_that_fills_up_is_noticed_once() => Assert.Equal([7.5], Warnings(476, 45, 20, 9, 7.5, 6, 8.5, 7, 3));

    [Fact]
    public void After_clearing_up_it_may_be_said_again() => Assert.Equal([7, 5], Warnings(476, 45, 7, 11, 7, 13, 5));

    [Fact]
    public void A_drive_that_has_always_been_full_is_no_news() => Assert.Empty(Warnings(476, 6, 5, 7, 4));

    [Fact]
    public void Starting_close_to_the_limit_counts_as_above_it() => Assert.Equal([7], Warnings(476, 10, 9, 7, 9, 6));

    /// <summary>A small drive has its own measure: 5 free of 60 GB is little, 7 of 60 is daily life.</summary>
    [Fact]
    public void Small_drives_have_a_smaller_limit() => Assert.Equal([5.5], Warnings(60, 12, 7, 6.5, 5.5));

    [Theory]
    [InlineData(35226, 24488, true)] // the development PC with an AI model loaded
    [InlineData(19456, 24488, false)]
    [InlineData(4096, 0, false)]
    public void A_page_file_larger_than_the_memory_has_grown(double page, double ram, bool grown) => Assert.Equal(grown, SpaceWatch.PageFileHasGrown(page, ram));
}
