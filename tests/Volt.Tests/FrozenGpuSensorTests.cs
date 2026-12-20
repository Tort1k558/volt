using Volt.Core.Diagnostics;
using Volt.Core.Model;
using Volt.Core.Testing;

namespace Volt.Tests;

public class FrozenGpuSensorTests
{
    [Fact]
    public void Idle_gpu_clock_does_not_follow_cpu_load()
    {
        var devices = new List<DeviceInfo> { new("cpu", DeviceKind.Cpu, "CPU"), new("gpu", DeviceKind.Gpu, "GPU") };
        var metrics = new List<MetricInfo>
        {
            new("cpu/load", "cpu", "CPU Total", MetricKind.Load, Units.Percent, "T", MetricRole.CpuLoadTotal),
            new("gpu/power", "gpu", "GPU Package", MetricKind.Power, Units.Watt, "T", MetricRole.GpuPower),
            new("gpu/load", "gpu", "GPU Core", MetricKind.Load, Units.Percent, "T", MetricRole.GpuLoad),
        };
        var b = new SessionBuilder(devices, metrics);
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 400; i++)
        {
            b.AddFrame(i * 1000L, start.AddSeconds(i));
            b.AddReading(0, i * 1000L, i % 60 < 30 ? 5 : 95, SampleStatus.Ok);
            b.AddReading(1, i * 1000L, 5, SampleStatus.Ok);
            b.AddReading(2, i * 1000L, 0, SampleStatus.Ok);
        }
        var data = b.Build(new SessionInfo { Name = "t", StartedUtc = start, PeriodMs = 1000, Status = SessionStatus.Completed });
        var events = new List<SessionEvent>();
        new FrozenSensorRule().Evaluate(data, events);
        Assert.Empty(events);
    }
}
