using Volt.Windows.Inventory;

namespace Volt.Tests;

public class FileDatesTests
{
    private const long Now = 1_000L * TimeSpan.TicksPerDay, Day = TimeSpan.TicksPerDay;

    [Theory]
    [InlineData(100, 300, 200, 300)]
    [InlineData(100, 2000, 200, 200)] // saved while the clock was wrong
    [InlineData(2000, 2000, 2000, 1000)] // nothing else is known: used now
    [InlineData(0, 0, 0, 0)]
    [InlineData(0, 1000, 5, 1000)]
    public void A_date_from_the_future_is_not_believed(int created, int written, int read, int expected) =>
        Assert.Equal(expected * Day, FileDates.Newest(created * Day, written * Day, read * Day, Now));
}
