using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"Why does my computer take an abnormally long time to shut down?" (superuser.com/questions/787819, 345006, 1787914).</summary>
public class ShutdownTests
{
    private static readonly DateTime Day = new(2026, 12, 20, 20, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_notes_of_Windows_are_read()
    {
        const string ns = "xmlns='http://schemas.microsoft.com/win/2004/08/events/event'";
        var times = new List<(DateTime, double)>();
        var blamed = new List<(string, double, DateTime, string)>();
        ShutdownPerformance.Take(200, Day, BootPerformance.Data($"<Event {ns}><EventData><Data Name='ShutdownTime'>95400</Data><Data Name='ShutdownKernelTime'>1200</Data></EventData></Event>"), times, blamed);
        ShutdownPerformance.Take(203, Day, BootPerformance.Data($"<Event {ns}><EventData><Data Name='Name'>svc.exe</Data><Data Name='FriendlyName'>Backup Service</Data><Data Name='TotalTime'>70000</Data><Data Name='DegradationTime'>65000</Data></EventData></Event>"), times, blamed);
        ShutdownPerformance.Take(201, Day, BootPerformance.Data($"<Event {ns}><EventData><Data Name='Name'>tool.exe</Data><Data Name='FriendlyName'></Data><Data Name='DegradationTime'>3000</Data></EventData></Event>"), times, blamed);
        var r = ShutdownPerformance.Summarize(times, blamed);
        Assert.Equal((95.4, 1, true), (r.Seconds, r.Measured, r.Slow));
        Assert.Equal(["Backup Service", "tool.exe"], r.Culprits);
    }

    [Fact]
    public void The_last_five_count_and_one_bad_day_is_no_rule()
    {
        List<(DateTime, double)> Times(params double[] s) => [.. s.Select((x, i) => (Day.AddDays(-i), x))];
        Assert.False(ShutdownPerformance.Summarize(Times(12, 200, 11, 14, 13, 300, 300, 300), []).Slow);
        Assert.True(ShutdownPerformance.Summarize(Times(60, 70, 12, 65, 80), []).Slow);
        // Removed a month ago.
        Assert.Empty(ShutdownPerformance.Summarize(Times(60, 60, 60, 60, 60), [("Old tool", 50, Day.AddDays(-30), "")]).Culprits);
        Assert.False(ShutdownPerformance.Summarize([], [("x", 9, Day, "")]).Slow);
    }

    [Fact]
    public void One_cause_is_told()
    {
        static List<HealthItem> Of(ShutdownReport? r, bool wipes) { var l = new List<HealthItem>(); HealthCheck.Shutdown(l, r, wipes); return l; }
        Assert.Empty(Of(null, false));
        Assert.Empty(Of(new(14, 5, ["a"]), false));
        Assert.Equal("shutdown.slow", Assert.Single(Of(new(90, 5, ["a", "b"]), false)).Key);
        Assert.Equal("shutdown.unknown", Assert.Single(Of(new(90, 5, []), false)).Key);
        Assert.Equal(("shutdown.pagefile", HealthLevel.Warning), Assert.Single(Of(new(300, 5, ["a"]), true)) is var i ? (i.Key, i.Level) : default);
        Assert.Equal(HealthLevel.Info, Assert.Single(Of(null, true)).Level);
        foreach (string key in new[] { "slow", "unknown", "pagefile" }) foreach (string part in new[] { "title", "detail", "advice" }) Assert.NotEqual($"health.shutdown.{key}.{part}", Loc.F($"health.shutdown.{key}.{part}", "1", "2"));
    }

    [Fact]
    public void The_real_log_does_no_harm()
    {
        _ = ShutdownPerformance.Read();
        _ = ShutdownPerformance.WipesPageFile();
    }
}
