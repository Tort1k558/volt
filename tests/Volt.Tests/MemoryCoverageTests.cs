using Volt.Bench;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

public class MemoryCoverageTests
{
    private const long GB = 1L << 30;

    [Theory]
    [InlineData(11, 24, true)]
    [InlineData(14, 24, true)]
    [InlineData(15, 24, false)]
    [InlineData(20, 24, false)]
    [InlineData(20, 0, false)] // an older test did not note it
    [InlineData(0, 24, false)]
    public void A_test_of_a_part_says_so(long tested, long total, bool partly) => Assert.Equal(partly, MemoryViewModel.Partly(tested * GB, total * GB));

    [Fact]
    public void Nothing_is_said_about_tests_that_did_not_note_it() => Assert.Empty(MemoryViewModel.Covered(20 * GB, 0));

    [Fact]
    public void What_is_announced_is_what_the_test_takes()
    {
        Assert.Equal(8 * GB, MemoryTest.Target(10 * GB, 20 * GB, 0.8));
        Assert.Equal(5 * GB, MemoryTest.Target(10 * GB, 5 * GB, 0.8));
        Assert.Equal(0, MemoryTest.Target(10 * GB, -1, 0.8));
        Assert.True(MemoryTest.Total() > MemoryTest.FreeNow().Memory);
    }
}
