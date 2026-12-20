using Volt.Core.Diagnostics;
using Volt.Core.Model;
using Volt.Core.Testing;

namespace Volt.Tests;

public class GpuPowerLimitTests
{
    private static SessionData Make(double[] power, double[] load, double[] clock)
    {
        var devices = new List<DeviceInfo> { new("gpu", DeviceKind.Gpu, "GPU") };
        var metrics = new List<MetricInfo>
        {
            new("gpu/power", "gpu", "GPU Package", MetricKind.Power, Units.Watt, "T", MetricRole.GpuPower),
            new("gpu/load", "gpu", "GPU Core", MetricKind.Load, Units.Percent, "T", MetricRole.GpuLoad),
            new("gpu/clock", "gpu", "GPU Core", MetricKind.Frequency, Units.Megahertz, "T", MetricRole.GpuFrequency),
        };
        var b = new SessionBuilder(devices, metrics);
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < power.Length; i++)
        {
            b.AddFrame(i * 1000L, start.AddSeconds(i));
            b.AddReading(0, i * 1000L, power[i], SampleStatus.Ok);
            b.AddReading(1, i * 1000L, load[i], SampleStatus.Ok);
            b.AddReading(2, i * 1000L, clock[i], SampleStatus.Ok);
        }
        return b.Build(new SessionInfo { Name = "t", StartedUtc = start, PeriodMs = 1000, Status = SessionStatus.Completed });
    }

    private static double[] R(double v, int n) => Enumerable.Repeat(v, n).ToArray();

    [Fact]
    public void Power_plateau_with_lower_clock_is_reported_as_information()
    {
        // 10 s at full clock and 150 W, then 15 s pinned at 186 W with the clock down to 2300 MHz.
        var data = Make([.. R(150, 10), .. R(186, 15)], R(99, 25), [.. R(2600, 10), .. R(2300, 15)]);
        var events = new List<SessionEvent>();
        Assert.True(new GpuPowerLimitRule().Evaluate(data, events));
        var ev = Assert.Single(events);
        Assert.Equal(Severity.Info, ev.Severity);
        Assert.Equal("186", ev.Facts["power"]);
        Assert.Equal("2300", ev.Facts["clock"]);
    }

    [Fact]
    public void Full_clock_at_max_power_is_not_reported()
    {
        var events = new List<SessionEvent>();
        new GpuPowerLimitRule().Evaluate(Make(R(186, 20), R(99, 20), R(2600, 20)), events);
        Assert.Empty(events);
    }
}
