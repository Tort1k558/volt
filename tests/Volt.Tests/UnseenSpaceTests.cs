using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>475 GB full, 127 found: 271 GB lay in a folder of the system that only an administrator sees (superuser.com/questions/1930565).</summary>
public class UnseenSpaceTests
{
    [Theory]
    [InlineData(475, 127, 7, 341)]
    [InlineData(200, 198, 0, 0)] // the tables of the file system
    [InlineData(1000, 975, 0, 0)]
    [InlineData(100, 89, 7, 4)]
    [InlineData(100, 104, 0, 0)] // changed meanwhile
    public void What_the_map_could_not_see_is_told(int used, int scanned, int reserved, int expected) => Assert.Equal((long)expected << 30, DiskUsage.Unseen((long)used << 30, (long)scanned << 30, (long)reserved << 30));
}
