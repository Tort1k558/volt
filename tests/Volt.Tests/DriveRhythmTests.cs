using Volt.Windows.Sources;

namespace Volt.Tests;

/// <summary>A program that watches the PC must not keep its drives awake.</summary>
public class DriveRhythmTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);
    private static DriveCount Used(uint requests) => new(0, 0, 0, 0, 0, requests, 0, 0);
    private static int Asked(DriveRhythm r, int seconds, Func<int, DriveCount?> count) => Enumerable.Range(0, seconds).Count(s => r.Due(S(s), count(s)));

    [Fact]
    public void An_unused_hard_disk_is_asked_once_and_then_left_alone()
    {
        var r = new DriveRhythm(rotating: true);
        Assert.Equal(1, Asked(r, 3600, _ => Used(7)));
        Assert.False(r.Outdated(S(200)));
        Assert.True(r.Outdated(S(3600))); // its temperature from an hour ago is no measurement any more
        Assert.True(r.Due(S(3601), Used(8))); // used again: asked at once
    }

    [Fact]
    public void A_hard_disk_at_work_is_asked_every_minute_and_an_ssd_every_ten_seconds()
    {
        Assert.Equal(10, Asked(new(rotating: true), 600, s => Used((uint)s)));
        Assert.Equal(60, Asked(new(rotating: false), 600, _ => Used(7)));
        // Without counters nobody knows whether it is used; then only the time decides.
        Assert.Equal(10, Asked(new(rotating: true), 600, _ => null));
    }

    [Fact]
    public void Speed_and_load_come_from_two_looks_at_the_counters()
    {
        var a = new DriveCount(1000, 500, 10, 20, 1_000_000, 1, 1, 50_000_000);
        var b = new DriveCount(1000 + 200_000_000, 500 + 100_000_000, 10 + 5_000_000, 20 + 25_000_000, 1_000_000 + 4_000_000, 9, 9, 70_000_000); // two seconds later
        var s = DriveSpeed.Between(a, b)!.Value;
        Assert.Equal((25d, 100d, 80d, 100e6, 50e6), (s.ReadPercent, s.WritePercent, s.BusyPercent, Math.Round(s.ReadBytes), Math.Round(s.WriteBytes)));
        Assert.Null(DriveSpeed.Between(b, a)); // counted anew
        Assert.Null(DriveSpeed.Between(a, a));
    }
}
