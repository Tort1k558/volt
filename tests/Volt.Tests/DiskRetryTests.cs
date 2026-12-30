using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"SSD freezing with event ID 153", "the IO operation was retried after Windows freezes" (superuser.com/questions/1225071, 1414762, 1607808).</summary>
public class DiskRetryTests
{
    private static readonly DateTime Day = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
    private static IEnumerable<DiskError> At(int drive, int count) => Enumerable.Range(0, count).Select(i => new DiskError(Day.AddHours(i), 153, drive));

    [Fact]
    public void A_built_in_drive_that_keeps_others_waiting_is_named()
    {
        DiskSeen[] seen = [new(Day.AddDays(-9), 0, "SATA SSD", 11), new(Day.AddDays(-9), 1, "NVMe", 17), new(Day.AddDays(-9), 2, "Stick", 7), new(Day.AddDays(-9), 3, "Virtual Disk", 15)];
        List<DiskError> retries = [.. At(0, 7), .. At(1, 2), .. At(2, 40), .. At(3, 40), .. At(9, 40)];
        var found = Assert.Single(DiskErrors.Retried(retries, seen, [new(0, "SATA SSD"), new(1, "NVMe"), new(2, "Stick"), new(3, "Virtual Disk")]));
        Assert.Equal(new DiskFault("SATA SSD", 7, Day.AddHours(6), 0), found);
        Assert.Empty(DiskErrors.Retried(retries, seen, [new(1, "NVMe")])); // not connected any more
        Assert.Empty(DiskErrors.Retried(retries, [], [new(0, "SATA SSD")])); // nobody knows which drive it was
    }

    [Fact]
    public void It_has_its_words_and_the_real_log_does_no_harm()
    {
        var items = new List<HealthItem>();
        HealthCheck.Retried(items, [new("SATA SSD", 7, Day)]);
        Assert.Equal(("disk.retried", HealthLevel.Warning), Assert.Single(items) is var i ? (i.Key, i.Level) : default);
        foreach (string part in new[] { "title", "detail", "advice" }) Assert.NotEqual($"health.disk.retried.{part}", Loc.F($"health.disk.retried.{part}", "a", "7", "b"));
        Assert.All(DiskErrors.ReadRetries(90), e => Assert.Equal(153, e.Id));
    }
}
