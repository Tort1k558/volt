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

    /// <summary>A graphics card at 99 % is the limit, whatever its memory does: many games fill it just in case.</summary>
    [Fact]
    public void Full_video_memory_counts_only_when_nothing_else_is_at_its_limit()
    {
        Assert.Equal(Limiter.Gpu, BottleneckAnalyzer.Analyze(Make(_ => (99, 50, 60, 99, 50))).Main);
        Assert.Equal(Limiter.VideoMemory, BottleneckAnalyzer.Analyze(Make(_ => (60, 50, 60, 99, 50))).Main);
    }

    /// <summary>The page file may still grow, and a promise costs no time: 91 % was an ordinary evening on the development PC.</summary>
    [Fact]
    public void Memory_promised_to_programs_does_not_limit_the_frame_rate()
    {
        Assert.Equal(Limiter.Gpu, BottleneckAnalyzer.Analyze(Make(_ => (99, 50, 60, 50, 97))).Main);
        Assert.Equal(0, BottleneckAnalyzer.Analyze(Make(_ => (60, 50, 60, 50, 97))).Shares[Limiter.SystemMemory]);
    }

    private static List<ActivitySample> Game(double thread, int n = 60) => Enumerable.Range(0, n).Select(i => new ActivitySample(i * 1000, 1000, thread / 12, thread, 0, 0, 5, "x.exe", 2)).ToList();

    [Fact]
    public void The_games_own_thread_counts_and_not_that_of_another_program()
    {
        var data = Make(_ => (60, 35, 99, 50, 50)); // some processor is full
        Assert.Equal(Limiter.CpuThread, BottleneckAnalyzer.Analyze(data, [], Game(96)).Main);
        Assert.Equal(Limiter.Other, BottleneckAnalyzer.Analyze(data, [], Game(35)).Main);
    }

    private static List<FrameTiming> Frames(double frame, double cpu, double gpu, int seconds = 60)
    {
        var random = new Random(5);
        var list = new List<FrameTiming>();
        for (double t = 0; t < seconds * 1000;) { double k = 0.85 + random.NextDouble() * 0.3; list.Add(new(t, frame * k, cpu * k, gpu * k)); t += frame * k; }
        return list;
    }

    /// <summary>Seen on the development PC: the sensor showed 99 % because of an AI model, the frames of the game needed 2 %.</summary>
    [Fact]
    public void A_graphics_card_busy_with_something_else_is_not_the_limit_of_the_game()
    {
        var data = Make(_ => (99, 40, 50, 80, 50));
        Assert.Equal(Limiter.Gpu, BottleneckAnalyzer.Analyze(data, Frames(16, 6, 15.5), Game(40)).Main); // its own work: as before
        Assert.Equal(Limiter.GpuElsewhere, BottleneckAnalyzer.Analyze(data, Frames(16, 6, 4), Game(75)).Main);
        // The game holds its frame rate itself, so nothing else keeps it back.
        Assert.Equal(Limiter.Other, BottleneckAnalyzer.Analyze(data, Frames(9, 8.6, 0.2), Game(22)).Main);
        Assert.Equal(Limiter.Gpu, BottleneckAnalyzer.Analyze(data, Frames(16, double.NaN, double.NaN), Game(75)).Main); // not measured: the sensor counts
    }
}
