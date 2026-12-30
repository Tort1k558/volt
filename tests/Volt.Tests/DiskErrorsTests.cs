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
        var found = Assert.Single(DiskErrors.OfConnected(errors, Seen, [new(2, "ARDOR NVME "), new(3, "Virtual Disk"), new(0, "HGST")]));
        Assert.Equal(new DiskFault("ARDOR NVME", 2, Day(12, 21), 2), found);
        Assert.Empty(DiskErrors.OfConnected(errors, [], [new(2, "ARDOR NVME")]));
    }

    private static readonly Guid One = new("11111111-0000-0000-0000-000000000001"), Two = new("22222222-0000-0000-0000-000000000002");
    private static readonly List<DiskNow> Twins = [new(0, "WDC"), new(1, "WDC"), new(2, "Other")];

    /// <summary>Two drives of one model that have changed their numbers since: the healthy one was called failing.</summary>
    [Fact]
    public void Of_two_equal_drives_the_right_one_is_named()
    {
        // In November the bad one was disk 0; since December it is disk 1.
        List<DiskSeen> seen = [new(Day(11, 1), 0, "WDC", 11, One), new(Day(11, 1), 1, "WDC", 11, Two), new(Day(12, 1), 0, "WDC", 11, Two), new(Day(12, 1), 1, "WDC", 11, One)];
        List<DiskError> errors = [new(Day(11, 5), 154, 0), new(Day(11, 6), 7, 0), new(Day(12, 5), 154, 1)];
        var fault = Assert.Single(DiskErrors.OfConnected(errors, seen, Twins));
        Assert.Equal(new DiskFault("WDC", 3, Day(12, 5), 1, 2), fault);
        Assert.Equal((3, false), DiskErrors.OfDrive([fault], 1, "WDC"));
        Assert.Equal((0, false), DiskErrors.OfDrive([fault], 0, "WDC")); // the healthy one is not blamed
        List<DiskDetail> disks = [new() { Model = "WDC", DiskNumber = 0, Volumes = ["C:"] }, new() { Model = "WDC", DiskNumber = 1, Volumes = ["D:", "E:"] }];
        var items = new List<HealthItem>();
        HealthCheck.Logged(items, [fault], disks);
        Assert.Equal(("disk.logged", "WDC (D: E:)"), (items[0].Key, items[0].Args[0]));
        Assert.Equal("WDC (#1)", DiskErrors.NameOf(seen[^1], seen));
        Assert.Equal("ARDOR NVME", DiskErrors.NameOf(Seen[1], Seen));
    }

    [Fact]
    public void Equal_drives_that_cannot_be_told_apart_are_not_blamed_one_by_one()
    {
        List<DiskError> errors = [new(Day(12, 5), 154, 1), new(Day(12, 6), 154, 1)];
        List<List<DiskSeen>> unclear =
        [
            [new(Day(12, 1), 0, "WDC", 11), new(Day(12, 1), 1, "WDC", 11)],                                               // no identity in the log
            [new(Day(12, 1), 0, "WDC", 11, One), new(Day(12, 1), 1, "WDC", 11, One)],                                     // one is a copy of the other
            [new(Day(12, 1), 1, "WDC", 11, One), new(Day(12, 9), 0, "WDC", 11, Two), new(Day(12, 9), 1, "WDC", 11, new("33333333-0000-0000-0000-000000000003"))], // replaced or set up anew
        ];
        foreach (var seen in unclear)
        {
            var fault = Assert.Single(DiskErrors.OfConnected(errors, seen, Twins));
            Assert.True(fault.Unsure);
            Assert.Equal((2, true), DiskErrors.OfDrive([fault], 0, "WDC"));
            Assert.Equal((0, false), DiskErrors.OfDrive([fault], 2, "Other"));
            var items = new List<HealthItem>();
            HealthCheck.Logged(items, [fault]);
            Assert.Equal("disk.logged.alike", Assert.Single(items).Key);
        }
        foreach (string key in new[] { "disk.logged.alike", "disk.retried.alike" })
            foreach (string part in new[] { "title", "detail", "advice" }) Assert.True(Volt.Desktop.Infrastructure.Loc.Instance.Localizer.Has($"health.{key}.{part}"));
    }

    [Fact]
    public void One_error_is_not_enough_for_a_warning()
    {
        var items = new List<HealthItem>();
        HealthCheck.Logged(items, [new("A", 1, Day(12, 1)), new("B", 3, Day(12, 23))]);
        var i = Assert.Single(items);
        Assert.Equal(("disk.logged", HealthLevel.Warning, "B", "3"), (i.Key, i.Level, i.Args[0], i.Args[1]));
    }
}
