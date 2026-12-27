using Volt.Desktop.Services;

namespace Volt.Tests;

public class AlertPolicyTests
{
    private static readonly DateTime Start = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Asks once a second, as Volt does, and returns the seconds at which the user is told.</summary>
    private static List<int> Told(int seconds, Func<int, bool> hot)
    {
        var p = new AlertPolicy();
        return Enumerable.Range(0, seconds).Where(s => p.Lasts("cpu", hot(s), Start.AddSeconds(s))).ToList();
    }

    [Fact]
    public void A_moment_of_heat_is_no_news() => Assert.Empty(Told(3600, s => s % 20 < 5));

    [Fact]
    public void Lasting_heat_is_told_after_ten_seconds_and_not_every_ten_minutes() => Assert.Equal([110], Told(7000, s => s >= 100));

    [Fact]
    public void Heat_that_stays_for_hours_is_mentioned_again() => Assert.Equal([10, 7210], Told(8000, _ => true));

    [Fact]
    public void Heat_that_comes_back_after_a_quiet_time_is_new() => Assert.Equal([10, 1810], Told(2400, s => s < 60 || s >= 1800));

    /// <summary>Going a little below the limit and above it again is still the same heat.</summary>
    [Fact]
    public void Swinging_around_the_limit_is_one_story() => Assert.Equal([10], Told(3600, s => s % 45 < 30));

    [Fact]
    public void A_flood_of_corrected_errors_is_told_once_but_every_kind_of_event_for_itself()
    {
        var p = new AlertPolicy();
        int Count(string rule) => Enumerable.Range(0, 120).Count(m => p.Now(rule, AlertPolicy.EventsApart(rule), Start.AddMinutes(m)));
        Assert.Equal((1, 2, 12), (Count("winlog.whea-corrected"), Count("winlog.disk-error"), Count("winlog.display-reset")));
    }

    private static Volt.Core.Model.SessionEvent Disk(int id, string? drive, bool removable = false)
    {
        var e = new Volt.Core.Model.SessionEvent { Kind = Volt.Core.Model.EventKind.System, RuleId = "winlog.disk-error", RuleVersion = 1, Severity = Volt.Core.Model.Severity.Warning, StartMs = 0, EndMs = 0 };
        e.Facts["id"] = id.ToString();
        if (drive is not null) e.Facts["drive"] = drive;
        if (removable) e.Facts["removable"] = "1";
        return e;
    }

    [Fact]
    public void An_error_of_the_hardware_names_the_drive()
    {
        var told = Assert.Single(AlertPolicy.Of([Disk(154, "ARDOR"), Disk(154, "ARDOR")]));
        Assert.Contains("ARDOR", told.Text);
        Assert.NotEqual(told.Key, Assert.Single(AlertPolicy.Of([Disk(154, "WDC")])).Key); // another drive is news of its own
        Assert.NotEqual(told.Key, Assert.Single(AlertPolicy.Of([Disk(153, "ARDOR")])).Key); // a delay before must not silence the real error
        Assert.NotEmpty(Assert.Single(AlertPolicy.Of([Disk(7, null)])).Text); // without administrator rights
    }

    [Fact]
    public void A_stick_that_was_taken_out_is_no_alarm()
    {
        Assert.Empty(AlertPolicy.Of([Disk(51, "Flash Drive", removable: true), Disk(153, "Flash Drive", removable: true)]));
        Assert.Single(AlertPolicy.Of([Disk(154, "Flash Drive", removable: true)]));
    }
}
