using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Windows.Crashes;
using Broken = Volt.Windows.Crashes.StopHistory.Broken;

namespace Volt.Tests;

public class SuddenStopTests
{
    private static readonly DateTime Day = new(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc);
    private static DateTime At(double hours) => Day.AddHours(hours);

    [Theory]
    [InlineData("59", "0", "0", null)]
    [InlineData("0", "134408692985075284", "0", "button")]
    [InlineData("0", "0", "6", "transition")]
    [InlineData("0", "0", "0", "power")]
    public void Windows_tells_how_a_pc_went_down(string code, string button, string sleep, string? kind) =>
        Assert.Equal(kind, StopHistory.Classify(Day, new Dictionary<string, string> { ["BugcheckCode"] = code, ["PowerButtonTimestamp"] = button, ["SleepInProgress"] = sleep, ["LongPowerButtonPressDetected"] = "false" })?.Kind);

    /// <summary>Seen seven times on the development PC, and taken for a PC that went dark: it had been hibernated.</summary>
    [Theory]
    [InlineData("6", "3221225684", "wake")]
    [InlineData("6", "0", "transition")]
    [InlineData("0", "3221225684", "power")]
    public void A_pc_that_cannot_wake_up_did_not_go_down_by_itself(string sleep, string loader, string kind) =>
        Assert.Equal(kind, StopHistory.Classify(Day, new Dictionary<string, string> { ["BugcheckCode"] = "0", ["PowerButtonTimestamp"] = "0", ["SleepInProgress"] = sleep, ["BootAppStatus"] = loader })?.Kind);

    private static readonly StopHistory History = new([At(8), At(20), At(23)], []);
    private static Broken? Find(double noted, double lastSign, params Broken[] recordings) => History.RecordingBefore(At(noted), recordings, _ => At(lastSign));

    [Fact]
    public void The_recording_of_the_run_before_belongs_to_the_crash()
    {
        // The PC died at 14:00 and was switched on again at 20:00; only then Windows noted the blue screen.
        Assert.Equal(1, Find(20.01, 13.99, new Broken(1, At(13), At(14)), new Broken(2, At(6), At(7)), new Broken(3, At(20.5), At(21)))?.Id);
    }

    [Fact]
    public void A_recording_is_not_used_when_the_pc_lived_on() => Assert.Null(Find(20.01, lastSign: 17, new Broken(1, At(13), At(14))));

    [Fact]
    public void Of_two_recordings_the_one_that_ran_to_the_end_counts() => Assert.Equal(2, Find(20.01, 14, new Broken(1, At(13), At(13.5)), new Broken(2, At(13.8), At(14)))?.Id);

    [Fact]
    public void Without_the_start_in_the_log_nothing_is_claimed()
    {
        Assert.Null(Find(7, 6, new Broken(1, At(5), At(6))));
        Assert.Null(Find(30, 29, new Broken(1, At(28), At(29)))); // the last known start is far away
    }

    [Theory]
    [InlineData("power", 19, "restart")] // seen on the development PC: running again after 19 seconds
    [InlineData("power", 624, "power")]
    [InlineData("button", 19, "button")]
    [InlineData("transition", 30, "transition")]
    public void A_pc_that_is_back_at_once_had_no_power_failure(string kind, int seconds, string expected)
    {
        var s = StopHistory.WithDark(new(At(10), kind), At(10), At(10).AddSeconds(-seconds));
        Assert.Equal((expected, TimeSpan.FromSeconds(seconds)), (s.Kind, s.Dark));
        Assert.Equal(new SuddenStop(At(10), kind), StopHistory.WithDark(new(At(10), kind), At(10), null));
    }

    [Fact]
    public void Ends_soon_after_each_other_are_a_series()
    {
        (DateTime, DateTime?) E(double boot, double alive) => (At(boot), At(alive));
        // Three within an hour, a single one a day later, two more with a boot in between that ended properly.
        var series = StopHistory.FindSeries([E(10, 9.9), E(10.3, 10.2), E(10.8, 10.7), E(34, 33.9), E(60, 59.9), E(63, 62.9)]);
        Assert.Equal(new StopSeries(At(9.9), At(10.7), 3), Assert.Single(series));
        Assert.Empty(StopHistory.FindSeries([(At(5), null), (At(5.1), null)]));
    }

    [Fact]
    public void The_last_minute_mark_of_windows_is_read()
    {
        // Event 6008 of the development PC: 19:30:50 local, 15:30:50 UTC.
        var data = Convert.FromHexString("EA070C000300170013001E0032005202EA070C00030017000F001E0032005202" + "3C000000");
        Assert.Equal(new DateTime(2026, 12, 23, 15, 30, 50, DateTimeKind.Utc), StopHistory.Heartbeat(data));
        Assert.Null(StopHistory.Heartbeat(new byte[64]));
        Assert.Null(StopHistory.Heartbeat([]));
    }

    [Fact]
    public void Real_log_can_be_read()
    {
        var h = StopHistory.Read(30);
        Assert.NotNull(h.Stops);
        if (h.BootsUtc.Count > 0) Assert.True(StopHistory.LastSignOfLife(h.BootsUtc[^1]) is not { } t || t < h.BootsUtc[^1].AddSeconds(1));
    }

    private static SessionData Data(double[] cpu, double[] commit, bool temperatures = true)
    {
        long[] t = Enumerable.Range(0, cpu.Length).Select(i => i * 1000L).ToArray();
        Series S(MetricRole role, double[] v) => new() { Metric = new($"m{role}", "d", "", MetricKind.Other, "", "T", role), T = t, V = v, S = v.Select(x => double.IsNaN(x) ? SampleStatus.ReadError : SampleStatus.Ok).ToArray() };
        double[] C(double v) => Enumerable.Repeat(v, t.Length).ToArray();
        return new() { Info = new(), Devices = [], FrameOffsetsMs = t, FrameUtcMs = t, Series = [.. temperatures ? new[] { S(MetricRole.CpuTemperature, cpu) } : [], S(MetricRole.CommitPercent, commit), S(MetricRole.RamUsed, C(12)), S(MetricRole.RamTotal, C(16))] };
    }
    private static double[] R(double v, int n) => Enumerable.Repeat(v, n).ToArray();

    [Fact]
    public void The_last_minute_is_judged_and_not_the_time_before()
    {
        Assert.Equal("calm", LastMoments.Of(Data([.. R(99, 100), .. R(60, 100)], R(50, 200)))!.Verdict);
        Assert.Equal("hot", LastMoments.Of(Data([.. R(60, 150), .. R(97, 50)], R(50, 200)))!.Verdict);
        Assert.Equal("memory", LastMoments.Of(Data(R(60, 200), [.. R(60, 190), .. R(99, 10)]))!.Verdict);
    }

    [Fact]
    public void Missing_temperatures_are_not_called_calm()
    {
        var m = LastMoments.Of(Data(R(60, 100), R(50, 100), temperatures: false))!;
        Assert.Equal("unknown", m.Verdict);
        Assert.True(double.IsNaN(m.CpuTemp));
        Assert.Equal(75, m.Memory);
    }

    private static SessionData Drawing(IReadOnlyList<double> cpu, IReadOnlyList<double> gpu, int silentAtEnd = 0)
    {
        long[] at = Enumerable.Range(0, cpu.Count).Select(i => i * 1000L).ToArray();
        Series S(MetricRole role, IReadOnlyList<double> v) => new()
        {
            Metric = new(role.ToString(), "d", role.ToString(), MetricKind.Power, "W", "T", role), T = at, V = v.ToArray(),
            S = v.Select((_, i) => i < v.Count - silentAtEnd ? SampleStatus.Ok : SampleStatus.ReadError).ToArray(),
        };
        return new() { Info = new(), Devices = [], FrameOffsetsMs = at, FrameUtcMs = at, Series = [S(MetricRole.CpuPower, cpu), S(MetricRole.GpuPower, gpu)] };
    }

    [Fact]
    public void The_power_at_the_end_tells_a_peak_from_an_idle_desktop()
    {
        var peak = LastMoments.Of(Drawing([.. R(60, 300), .. R(90, 30)], [.. R(20, 300), .. R(200, 30)]))!;
        Assert.Equal((290d, 290d, "load"), (peak.PowerEnd, peak.PowerPeak, peak.PowerVerdict));
        var idle = LastMoments.Of(Drawing([.. R(90, 300), .. R(60, 30)], [.. R(200, 300), .. R(10, 30)]))!;
        Assert.Equal((70d, 290d, "calm"), (idle.PowerEnd, idle.PowerPeak, idle.PowerVerdict));
        Assert.Equal("middle", LastMoments.Of(Drawing([.. R(90, 300), .. R(80, 30)], [.. R(300, 300), .. R(110, 30)]))!.PowerVerdict);
    }

    [Fact]
    public void Power_that_was_not_measured_at_the_end_is_not_judged()
    {
        Assert.Equal("", LastMoments.Of(Drawing(R(90, 100), R(200, 100), silentAtEnd: 30))!.PowerVerdict);
        Assert.Equal("", LastMoments.Of(Data(R(60, 100), R(50, 100)))!.PowerVerdict);
        // One jumping value is no peak.
        Assert.Equal(116, LastMoments.Of(Drawing([.. R(60, 50), 340, .. R(60, 50)], R(0, 101)))!.PowerPeak);
    }

    [Fact]
    public void Only_a_fresh_crash_stands_at_the_top()
    {
        static Volt.Desktop.ViewModels.StopRow Row(int daysAgo) => new("", "", null!, true, Day.AddDays(-daysAgo));
        Assert.Equal(Day.AddDays(-1), Volt.Desktop.ViewModels.StopRow.Latest([Row(5), Row(1), Row(3)], Day)!.TimeUtc);
        Assert.Null(Volt.Desktop.ViewModels.StopRow.Latest([Row(8), Row(30)], Day));
        Assert.Null(Volt.Desktop.ViewModels.StopRow.Latest([], Day));
    }
}
