using Volt.Bench;
using Volt.Core.Model;
using Volt.Core.Sampling;

namespace Volt.Tests;

/// <summary>A temperature limit that no longer sees the temperature protects nothing.</summary>
public class TemperatureGuardTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    [Fact]
    public void A_sensor_that_falls_silent_ends_the_load()
    {
        var g = new TemperatureGuard(90, S(10));
        Assert.Equal(GuardAnswer.GoOn, g.Check(70, S(1)));
        Assert.Equal(GuardAnswer.GoOn, g.Check(null, S(9)));
        Assert.Equal(GuardAnswer.GoOn, g.Check(71, S(10))); // it was only a moment
        Assert.Equal(GuardAnswer.GoOn, g.Check(double.NaN, S(19)));
        Assert.Equal(GuardAnswer.SensorLost, g.Check(null, S(20)));
        Assert.Equal(GuardAnswer.TooHot, g.Check(90, S(21)));
    }

    [Fact]
    public void Without_any_sensor_the_load_goes_on() => Assert.Equal(GuardAnswer.GoOn, new TemperatureGuard(90, S(10)).Check(null, S(3600)));

    [Fact]
    public void The_processor_load_really_ends()
    {
        int asked = 0;
        using var test = new StressTest(new StressOptions { Threads = 1, Memory = false, SensorSilence = S(1), Duration = TimeSpan.FromMinutes(2) }, () => Interlocked.Increment(ref asked) < 3 ? 60 : null);
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        test.Start(0);
        Assert.True(done.Wait(TimeSpan.FromMinutes(1)));
        Assert.Equal(StressStopReason.SensorLost, test.Status().StopReason);
    }

    /// <summary>Until now a hanging poll left its last values "fresh" for ever, the temperature among them.</summary>
    [Fact]
    public void Values_get_old_when_the_poll_itself_hangs()
    {
        long now = 0;
        var store = new LiveStore { Clock = () => now };
        store.Configure([new MetricInfo("cpu/temperature", "cpu", "CPU", MetricKind.Temperature, "°C", "test", MetricRole.CpuTemperature)], 1000);
        store.Append(new Frame { Utc = DateTime.UtcNow, OffsetMs = 1000, Readings = [new Reading(0, 70, SampleStatus.Ok)] }, 1000);
        now = 4_000 * 10_000L;
        Assert.Equal((70, SampleStatus.Ok), (store.Snapshot()[0].Value, store.Snapshot()[0].Status));
        now = 6_000 * 10_000L;
        Assert.Equal(SampleStatus.Stale, store.Snapshot()[0].Status);
        Assert.True(double.IsNaN(store.Snapshot()[0].Value));
    }
}
