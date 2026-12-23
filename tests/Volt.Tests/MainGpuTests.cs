using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Storage;

namespace Volt.Tests;

/// <summary>A laptop with a graphics unit in the processor, listed first, and a fast card.</summary>
public class MainGpuTests
{
    private static MetricInfo M(string device, MetricRole role) => new($"{device}/{role}", device, role.ToString(), MetricKind.Other, "", "T", role);
    private static readonly MetricInfo[] Metrics =
        [M("inside", MetricRole.GpuLoad), M("inside", MetricRole.GpuTemperature), M("fast", MetricRole.GpuLoad), M("fast", MetricRole.GpuTemperature), M("fast", MetricRole.GpuMemoryTotal)];
    private static string? Now(params double?[] values) => MainGpu.Now(Metrics, i => values[i]);

    [Fact]
    public void The_fast_card_counts_unless_only_the_other_one_works()
    {
        Assert.Equal("fast", Now(12, 50, 97, 80, 8192));
        Assert.Equal("fast", Now(12, 50, 0, 40, 8192)); // nothing special is going on
        Assert.Equal("inside", Now(85, 70, 0, 40, 8192)); // the game runs on the slow one
        Assert.Equal("inside", Now(12, 50, null, null, null)); // the fast one sleeps
        Assert.Null(Now(null, null, null, null, null));
    }

    private static Series S(string device, MetricRole role, params double[] v) =>
        new() { Metric = M(device, role), T = v.Select((_, i) => i * 1000L).ToArray(), V = v, S = v.Select(_ => SampleStatus.Ok).ToArray() };

    [Fact]
    public void A_recording_uses_the_card_the_game_ran_on()
    {
        var data = new SessionData
        {
            Info = new(), Devices = [], FrameOffsetsMs = [0, 1000], FrameUtcMs = [0, 1000],
            Series = [S("inside", MetricRole.GpuLoad, 10, 14), S("inside", MetricRole.GpuFrequency, 400, 400), S("fast", MetricRole.GpuLoad, 96, 98), S("fast", MetricRole.GpuTemperature, 80, 81), S("cpu", MetricRole.CpuLoadTotal, 1, 1)],
        };
        Assert.Equal("fast", data.FindByRole(MetricRole.GpuLoad)!.Metric.DeviceKey);
        Assert.Equal("fast", data.FindByRole(MetricRole.GpuTemperature)!.Metric.DeviceKey);
        Assert.Null(data.FindByRole(MetricRole.GpuFrequency)); // the clock of the other card would be a wrong answer
        Assert.Equal("inside", data.FindByRole(MetricRole.GpuLoad, "inside")!.Metric.DeviceKey);
        Assert.Equal("cpu", data.FindByRole(MetricRole.CpuLoadTotal)!.Metric.DeviceKey);
    }

    [Fact]
    public void Averages_do_not_mix_two_cards()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        using var recorder = new SessionRecorder(db);
        long id = recorder.Start(new SessionInfo { Name = "x", StartedUtc = DateTime.UtcNow, PeriodMs = 1000 }, [new("inside", DeviceKind.Gpu, "I"), new("fast", DeviceKind.Gpu, "F")],
            [M("inside", MetricRole.GpuLoad), M("inside", MetricRole.GpuFrequency), M("fast", MetricRole.GpuLoad), M("fast", MetricRole.GpuFrequency)]);
        for (int i = 0; i < 3; i++) recorder.OnFrame(new Frame { Utc = DateTime.UtcNow, OffsetMs = i * 1000, Readings = [new(0, 20, SampleStatus.Ok), new(1, 2200, SampleStatus.Ok), new(2, 95, SampleStatus.Ok), new(3, 1500, SampleStatus.Ok)] });
        recorder.Stop();
        var averages = db.RoleAverages(id);
        Assert.Equal((95d, 1500d), (averages[MetricRole.GpuLoad], averages[MetricRole.GpuFrequency]));
    }

    [Fact]
    public void The_card_with_the_most_memory_is_named_in_the_configuration() =>
        Assert.Equal("Fast", new ConfigSnapshot { Gpus = [new() { Name = "Inside", DedicatedMemoryBytes = 128 << 20 }, new() { Name = "Fast", DedicatedMemoryBytes = 8L << 30 }] }.LargestGpu()?.Name);
}
