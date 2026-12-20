using Volt.Windows.Crashes;

namespace Volt.Tests;

public class AppCrashTests
{
    [Theory]
    [InlineData("amdxx64.dll", "gpu")]
    [InlineData("nvwgf2umx.dll", "gpu")]
    [InlineData("KERNELBASE.dll", "system")]
    [InlineData("UnityPlayer.dll", "app")]
    public void Module_kind(string module, string kind) => Assert.Equal(kind, AppCrashes.KindOf(module));

    [Fact]
    public void Crashes_group_by_program_and_module_case_insensitively()
    {
        var t = DateTime.UtcNow;
        var g = AppCrashes.Group([new(t, "Game.exe", "amdxx64.dll", "0xC0000005"), new(t.AddHours(1), "game.exe", "AMDXX64.dll", "0xC0000005"), new(t, "Other.exe", "ntdll.dll", "")]);
        Assert.Equal(2, g[0].Count);
        Assert.Equal("gpu", g[0].ModuleKind);
        Assert.Equal(t.AddHours(1), g[0].LastUtc);
    }

    [Fact]
    public void Real_log_can_be_read() => Assert.NotNull(AppCrashes.Read(30));
}
