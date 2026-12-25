using Volt.Gpu;
using Xunit.Abstractions;

namespace Volt.Tests;

/// <summary>The test of video memory must not take the memory of the PC away from everything else.</summary>
public class SharedMemoryTests(ITestOutputHelper output)
{
    private const long GB = 1L << 30;

    [Theory]
    [InlineData(12, 0.7, false, 3, 24, 8.4)] // a card with its own memory: the memory of the PC does not matter
    [InlineData(8, 0.7, true, 12, 16, 5.6)] // integrated, plenty free
    [InlineData(8, 0.7, true, 4, 16, 2.4)] // integrated, 4 GB free: until now it took 5.6
    [InlineData(4, 0.7, true, 1, 8, 0)]
    public void Integrated_graphics_leave_memory_for_the_programs(double promised, double share, bool shared, double free, double total, double expected) =>
        Assert.Equal(expected, SharedMemory.Target((long)(promised * GB), share, shared, (long)(free * GB), (long)(total * GB)) / (double)GB, 1);

    [Fact]
    public void The_memory_of_this_pc_is_known()
    {
        var (free, total) = SharedMemory.Now();
        Assert.InRange(free, 1, total * 4);
        using var gpu = GpuDevice.Create(GpuDevice.SoftwareAdapter()!);
        long promised = gpu.AvailableVideoMemory();
        output.WriteLine($"promised {promised / (double)GB:0.0} GB, free {free / (double)GB:0.0} of {total / (double)GB:0.0} GB, before {promised * 0.7 / GB:0.0} GB, now {SharedMemory.Target(promised, 0.7, true, free, total) / (double)GB:0.0} GB");
    }
}
