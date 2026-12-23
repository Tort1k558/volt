using Volt.Windows.Interop;
using Volt.Windows.Sources;

namespace Volt.Tests;

public class ProcessorTimesTests
{
    /// <summary>Asked group by group, Windows says the same as when asked for everything, as far as one group goes.</summary>
    [Fact]
    public unsafe void Times_by_group_agree_with_the_simple_call()
    {
        int n = WindowsNativeSource.ProcessorCount();
        Assert.True(n >= Environment.ProcessorCount);
        var groups = new Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[n];
        Assert.True(WindowsNativeSource.ReadProcessorTimes(groups));
        Assert.All(groups, g => Assert.True(g.KernelTime > 0));
        if (Native.GetActiveProcessorGroupCount() > 1) return;
        var all = new Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[n];
        fixed (void* p = all) Assert.Equal(0, Native.NtQuerySystemInformation(Native.SystemProcessorPerformanceInformation, p, (uint)(sizeof(Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION) * n), out _));
        for (int i = 0; i < n; i++) Assert.InRange(all[i].KernelTime - groups[i].KernelTime, 0, TimeSpan.TicksPerSecond * 5);
    }

    [Fact]
    public void A_list_of_the_wrong_length_is_refused() =>
        Assert.False(WindowsNativeSource.ReadProcessorTimes(new Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[WindowsNativeSource.ProcessorCount() + 1]));
}
