using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;

namespace Volt.Tests;

/// <summary>Seen on a real Windows 11 with an ARM processor: Volt sent its owner after a driver that cannot help there.</summary>
public class ArmTests
{
    [Fact]
    public void Nobody_is_sent_after_a_driver_that_cannot_help()
    {
        foreach (string key in new[] { "overview.access.nodriver", "overview.access.notelevated", "stress.tempMissing", "trouble.heat.partly.cpu" })
        {
            Assert.Contains("PawnIO", Loc.T(AppServices.AccessKey(key, arm: false)));
            Assert.DoesNotContain("PawnIO", Loc.T(AppServices.AccessKey(key, arm: true)));
        }
        Assert.DoesNotContain("PawnIO", Loc.T("health.temp.arm.detail"));
        Assert.Equal(System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64, AppServices.Arm);
    }
}
