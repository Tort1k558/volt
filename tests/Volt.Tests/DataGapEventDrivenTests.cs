using Volt.Core.Diagnostics;
using Volt.Core.Model;

namespace Volt.Tests;

public class DataGapEventDrivenTests
{
    [Fact]
    public void Silent_frame_rate_metrics_are_not_reported_as_gaps()
    {
        var devices = new List<DeviceInfo> { new("frames", DeviceKind.Frames, "Frames"), new("cpu", DeviceKind.Cpu, "CPU") };
        var metrics = new List<MetricInfo>
        {
            new("frames/fps", "frames", "Frame rate", MetricKind.Other, Units.Fps, "PresentMon", MetricRole.Fps),
            new("cpu/load", "cpu", "CPU Total", MetricKind.Load, Units.Percent, "Test", MetricRole.CpuLoadTotal),
        };
        var b = new Volt.Core.Testing.SessionBuilder(devices, metrics);
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 30; i++)
        {
            b.AddFrame(i * 1000L, start.AddSeconds(i));
            b.AddReading(1, i * 1000L, 50, SampleStatus.Ok);
            if (i < 5) b.AddReading(0, i * 1000L, 144, SampleStatus.Ok); // game closed after 5 s
        }
        var data = b.Build(new SessionInfo { Name = "t", StartedUtc = start, PeriodMs = 1000, Status = SessionStatus.Completed });
        var events = new List<SessionEvent>();
        Assert.True(new DataGapRule().Evaluate(data, events));
        Assert.Empty(events);
    }
}
