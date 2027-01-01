using Volt.Core.Analysis;
using Xunit;

namespace Volt.Tests;

/// <summary>Recordings keep these as numbers. A new one in the middle would give every older recording other causes, so it belongs at the end.</summary>
public class StoredKindsTests
{
    [Fact]
    public void Kinds_keep_their_numbers()
    {
        Assert.Equal(["Cpu", "Queue", "Disk", "Device", "Idle", "Unknown", "DiskBusy", "Driver"], Enum.GetNames<ChainKind>());
        Assert.Equal(["Gpu", "VideoMemory", "GpuClock", "Loading", "Paging", "Background", "CpuClock", "CpuFull", "Game", "Wait", "Unknown", "Driver"], Enum.GetNames<StutterCause>());
    }
}
