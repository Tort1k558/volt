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

    /// <summary>Seen on the development PC: "in 30 days" stood above crashes of two days, more the log did not hold.</summary>
    [Fact]
    public void The_period_is_only_as_long_as_the_log()
    {
        var now = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(now.AddDays(-2), AppCrashes.Since(now.AddDays(-2), now, 30));
        Assert.Null(AppCrashes.Since(now.AddDays(-31), now, 30));
        Assert.Null(AppCrashes.Since(null, now, 30));
    }

    [Theory]
    [InlineData(346, 157, "browser.exe")]
    [InlineData(5, 5, "")] // half is not most
    [InlineData(3, 1, "")] // so few that the list says it better
    public void The_program_behind_most_crashes_is_named(int browser, int script, string expected)
    {
        var t = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);
        // The same program in two modules counts as one.
        Assert.Equal(expected, AppCrashes.Mostly([new("script.exe", "a.dll", script, t, "app"), new("browser.exe", "b.dll", browser - 1, t, "app"), new("Browser.exe", "c.dll", 1, t, "app")]));
        Assert.Equal("", AppCrashes.Mostly([]));
    }
}
