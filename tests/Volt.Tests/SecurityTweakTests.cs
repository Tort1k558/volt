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

    /// <summary>The text promised it, but only the value in the registry was looked at.</summary>
    [Theory]
    [InlineData(false, TweakState.Applied)]
    [InlineData(true, TweakState.NotApplied)]
    public void A_setting_windows_does_not_follow_is_not_called_done(bool refused, TweakState expected)
    {
        string path = @"Software\Volt.Tests\" + Guid.NewGuid().ToString("N");
        try
        {
            var tweak = new RegistryTweak { Id = "x", Category = "test", Values = [new(Microsoft.Win32.RegistryHive.CurrentUser, path, "a", 0)], Refused = () => refused };
            Assert.Equal(TweakState.NotApplied, tweak.Read());
            tweak.Apply();
            Assert.Equal(expected, tweak.Read());
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path)!;
            Assert.InRange(DeviceGuardState.LastWrite(key)!.Value, DateTime.UtcNow.AddMinutes(-2), DateTime.UtcNow.AddMinutes(1));
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
    }

    [Fact]
    public void Keys_of_the_running_windows_are_older_than_its_start_or_not() // never throws, whatever is there
    {
        Assert.False(DeviceGuardState.RestartedSince(@"SOFTWARE\Volt.Tests\missing"));
        _ = DeviceGuardState.RestartedSince(@"SYSTEM\CurrentControlSet\Control\DeviceGuard");
    }

    /// <summary>Found on a server: undoing switched a protection on that somebody else had switched off before.</summary>
    [Fact]
    public void What_an_older_Volt_has_kept_can_still_be_undone()
    {
        const string old = "[{\"Hive\":-2147483646,\"Path\":\"x\",\"Name\":\"y\",\"Existed\":false,\"Kind\":4,\"Data\":null}]";
        Assert.Equal((old, false), DefenderTweak.Understand(old) is var b ? (b.Policies, b.WasOff) : default);
        string now = System.Text.Json.JsonSerializer.Serialize(new DefenderTweak.Before(old, true));
        Assert.Equal((old, true), DefenderTweak.Understand(now) is var n ? (n.Policies, n.WasOff) : default);
    }

    [Fact]
    public void Hibernation_is_not_offered_where_the_PC_cannot_do_it()
    {
        var t = new HibernationTweak { Id = "hibernate", Category = "power" };
        if (!HibernationTweak.Supported() && HibernationTweak.HiberfilBytes() == 0) Assert.Equal(TweakState.NotApplicable, t.Read());
        else Assert.NotEqual(TweakState.NotApplicable, t.Read());
    }
}
