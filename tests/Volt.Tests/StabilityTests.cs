using Volt.Bench;
using Volt.Desktop.ViewModels;
using Volt.Gpu;

namespace Volt.Tests;

public class StabilityTests
{
    [Fact]
    public void MemoryTestRequiresAtLeastOneBlock()
    {
        using var test = new StressTest(new StressOptions { Cpu = false, Memory = true });
        Assert.Throws<OutOfMemoryException>(() => test.Start(0));
        Assert.False(test.IsRunning);
    }

    [Theory]
    [InlineData(StressStopReason.TimeLimit, GpuStressStop.TimeLimit, 0, 0, "ok")]
    [InlineData(StressStopReason.TimeLimit, GpuStressStop.None, 0, 0, "partial")]
    [InlineData(StressStopReason.TimeLimit, GpuStressStop.Failed, 0, 0, "partial")]
    [InlineData(StressStopReason.Error, GpuStressStop.User, 0, 0, "partial")]
    [InlineData(StressStopReason.User, GpuStressStop.DeviceLost, 0, 0, "driver")]
    [InlineData(StressStopReason.Temperature, GpuStressStop.User, 0, 0, "hot")]
    [InlineData(StressStopReason.User, GpuStressStop.Temperature, 0, 0, "hot")]
    [InlineData(StressStopReason.OutOfMemory, GpuStressStop.User, 0, 0, "memory")]
    [InlineData(StressStopReason.SensorLost, GpuStressStop.User, 0, 0, "sensor")]
    [InlineData(StressStopReason.User, GpuStressStop.SensorLost, 0, 0, "sensor")]
    [InlineData(StressStopReason.User, GpuStressStop.User, 0, 0, "stopped")]
    [InlineData(StressStopReason.TimeLimit, GpuStressStop.TimeLimit, 1, 0, "cpuErrors")]
    [InlineData(StressStopReason.TimeLimit, GpuStressStop.TimeLimit, 0, 1, "gpuErrors")]
    public void CombinedResult(StressStopReason cpu, GpuStressStop gpu, long cpuErrors, long gpuErrors, string expected)
    {
        var profile = new StabilityProfile("full", "", TimeSpan.FromMinutes(15), true, true, true);
        Assert.Equal(expected, profile.Evaluate(cpu, cpuErrors, gpu, gpuErrors).Key);
    }

    [Fact]
    public void IndividualTestsIgnoreOtherComponentsPreviousResult()
    {
        var ram = new StabilityProfile("memory", "", TimeSpan.FromMinutes(30), false, true, false);
        var gpu = new StabilityProfile("gpu", "", TimeSpan.FromMinutes(15), false, false, true);
        Assert.Equal("ok", ram.Evaluate(StressStopReason.TimeLimit, 0, GpuStressStop.DeviceLost, 9).Kind);
        Assert.Equal("ok", gpu.Evaluate(StressStopReason.Temperature, 2, GpuStressStop.TimeLimit, 0).Kind);
    }
}
