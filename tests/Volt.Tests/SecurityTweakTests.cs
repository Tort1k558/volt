using Volt.Windows.Optimization;

namespace Volt.Tests;

public class SecurityTweakTests
{
    [Fact]
    public void Security_tweaks_are_never_recommended_and_need_admin()
    {
        var security = TweakCatalog.Create().Where(t => t.Category == "security").ToList();
        Assert.Equal(["defender", "memintegrity", "vbs", "smartscreen", "uacprompt", "wupause"], security.Select(t => t.Id));
        Assert.All(security, t => { Assert.False(t.Recommended); Assert.True(t.NeedsAdmin); Assert.NotEqual(TweakRisk.Safe, t.Risk); });
    }

    [Fact]
    public void State_queries_never_throw()
    {
        _ = DefenderTweak.TamperProtected();
        _ = DefenderTweak.ServiceInactive();
        _ = DeviceGuardState.Read();
        _ = UpdatePauseTweak.PausedUntil();
        foreach (var t in TweakCatalog.Create().Where(t => t.Category == "security")) _ = t.Read();
    }
}
