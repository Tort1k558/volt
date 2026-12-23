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
}
