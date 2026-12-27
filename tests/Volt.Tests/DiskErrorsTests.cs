using Volt.Windows.Inventory;

namespace Volt.Tests;

public class DiskErrorsTests
{
    private static DateTime Day(int month, int day) => new(2026, month, day, 12, 0, 0, DateTimeKind.Utc);
    // Numbers of one real PC: disk 2 was an old hard disk in July and is the system drive since autumn; disk 3 was a mounted image.
    private static readonly List<DiskSeen> Seen = [new(Day(7, 8), 2, "ST3500413AS", 11), new(Day(10, 27), 2, "ARDOR NVME", 17), new(Day(12, 23), 3, "Virtual Disk", 15)];

    [Fact]
    public void An_error_belongs_to_the_drive_that_had_the_number_then()
    {
        Assert.Equal("ST3500413AS", DiskErrors.Which(Seen, 2, Day(7, 29))!.Value.Model);
        Assert.Equal("ARDOR NVME", DiskErrors.Which(Seen, 2, Day(12, 21))!.Value.Model);
        Assert.Null(DiskErrors.Which(Seen, 2, Day(7, 1)));
        Assert.Null(DiskErrors.Which(Seen, 5, Day(12, 21)));
        Assert.Null(DiskErrors.Which([], 2, Day(12, 21))); // without administrator rights
    }

    [Fact]
    public void Only_errors_of_the_hardware_of_connected_drives_count()
    {
        List<DiskError> errors = [new(Day(7, 29), 154, 2), new(Day(11, 3), 154, 2), new(Day(12, 21), 154, 2), new(Day(12, 22), 51, 2), new(Day(12, 24), 154, 3)];
        var found = Assert.Single(DiskErrors.OfConnected(errors, Seen, ["ARDOR NVME ", "Virtual Disk", "HGST"]));
        Assert.Equal(("ARDOR NVME", 2, Day(12, 21)), found);
        Assert.Empty(DiskErrors.OfConnected(errors, [], ["ARDOR NVME"]));
    }

    [Fact]
    public void One_error_is_not_enough_for_a_warning()
    {
        var items = new List<HealthItem>();
        HealthCheck.Logged(items, [("A", 1, Day(12, 1)), ("B", 3, Day(12, 23))]);
        var i = Assert.Single(items);
        Assert.Equal(("disk.logged", HealthLevel.Warning, "B", "3"), (i.Key, i.Level, i.Args[0], i.Args[1]));
    }
}
