using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Core.Testing;

namespace Volt.Tests;

public class BottleneckTests
{
    private static SessionData Make(Func<int, (double Gpu, double Cpu, double Thread, double Vram, double Commit)> at, int n = 60)
    {
        var devices = new List<DeviceInfo> { new("cpu", DeviceKind.Cpu, "CPU"), new("gpu", DeviceKind.Gpu, "GPU"), new("mem", DeviceKind.Memory, "RAM") };
        var metrics = new List<MetricInfo>
        {
            new("gpu/load", "gpu", "GPU Core", MetricKind.Load, Units.Percent, "T", MetricRole.GpuLoad),
            new("cpu/load", "cpu", "CPU Total", MetricKind.Load, Units.Percent, "T", MetricRole.CpuLoadTotal),
            new("cpu/t0", "cpu", "Logical processor #1", MetricKind.Load, Units.Percent, "T", MetricRole.CpuLoadCore),
            new("gpu/vu", "gpu", "VRAM used", MetricKind.Data, Units.Megabyte, "T", MetricRole.GpuMemoryUsed),
            new("gpu/vt", "gpu", "VRAM total", MetricKind.Data, Units.Megabyte, "T", MetricRole.GpuMemoryTotal),
            new("mem/c", "mem", "Commit %", MetricKind.Load, Units.Percent, "T", MetricRole.CommitPercent),
        };
        var b = new SessionBuilder(devices, metrics);
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < n; i++)
        {
            var v = at(i);
            b.AddFrame(i * 1000L, start.AddSeconds(i));
            b.AddReading(0, i * 1000L, v.Gpu, SampleStatus.Ok);
            b.AddReading(1, i * 1000L, v.Cpu, SampleStatus.Ok);
            b.AddReading(2, i * 1000L, v.Thread, SampleStatus.Ok);
            b.AddReading(3, i * 1000L, v.Vram * 120, SampleStatus.Ok);
            b.AddReading(4, i * 1000L, 12000, SampleStatus.Ok);
            b.AddReading(5, i * 1000L, v.Commit, SampleStatus.Ok);
        }
        return b.Build(new SessionInfo { Name = "t", StartedUtc = start, PeriodMs = 1000, Status = SessionStatus.Completed });
    }

    [Fact]
    public void Gpu_bound_game()
    {
        var r = BottleneckAnalyzer.Analyze(Make(_ => (99, 40, 70, 60, 50)));
        Assert.Equal(Limiter.Gpu, r.Main);
        Assert.Equal(1.0, r.Shares[Limiter.Gpu]);
    }

    [Fact]
    public void Single_thread_bound_game_and_idle_is_ignored()
    {
        var r = BottleneckAnalyzer.Analyze(Make(i => i < 20 ? (2, 3, 5, 10, 40) : (60, 35, 99, 50, 50)));
        Assert.Equal(Limiter.CpuThread, r.Main);
        Assert.Equal(40, r.Seconds);
    }

    [Fact]
    public void Full_video_memory_wins()
    {
        var r = BottleneckAnalyzer.Analyze(Make(_ => (99, 50, 60, 97, 50)));
        Assert.Equal(Limiter.VideoMemory, r.Main);
    }
}
