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

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\tModLoader\dotnet\dotnet.exe", "tModLoader")]
    [InlineData(@"D:\Games\Some Game\jre\bin\javaw.exe", "Some Game")]
    [InlineData(@"C:\Users\Anna\Desktop\my-bot\.venv\Scripts\python.exe", "my-bot")]
    [InlineData(@"C:\Users\Anna\AppData\Local\Programs\Python\Python312\python.exe", "")]
    [InlineData(@"C:\Program Files\dotnet\dotnet.exe", "")]
    [InlineData(@"C:\Users\Anna\python.exe", "")] // never the name of a user
    [InlineData(@"C:\Users\Anna\Desktop\python.exe", "")]
    [InlineData(@"C:\Games\Quake\quake.exe", "")] // its own name says it
    [InlineData("", "")]
    public void The_program_inside_of_a_host_is_named(string path, string owner) => Assert.Equal(owner, Volt.Windows.ProgramNames.OwnerOf(path));

    [Fact]
    public void Two_programs_in_the_same_host_stay_apart()
    {
        var t = new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc);
        var g = AppCrashes.Group([new(t, "dotnet.exe", "coreclr.dll", "c0000005", "tModLoader"), new(t, "dotnet.exe", "coreclr.dll", "c0000005", "tModLoader"), new(t, "dotnet.exe", "coreclr.dll", "c0000005")]);
        Assert.Equal(["tModLoader (dotnet.exe)", "dotnet.exe"], g.Select(x => x.Shown));
        Assert.All(g, x => Assert.Equal("dotnet.exe", x.App));
    }

    [Theory]
    [InlineData("c06d007e", "missing")]
    [InlineData("0xC06D007F", "missing")]
    [InlineData("c0000005", "system")]
    public void A_missing_library_is_told(string code, string kind) =>
        Assert.Equal(kind, Assert.Single(AppCrashes.Group([new(DateTime.UtcNow, "browser.exe", "KERNELBASE.dll", code)])).ModuleKind);

    /// <summary>"Windows Explorer not responding" (superuser.com/questions/1826711): Windows notes every case, and nobody showed them.</summary>
    [Fact]
    public void Programs_that_did_not_respond_are_counted_and_named()
    {
        var t = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var hangs = AppCrashes.Hangs([("game.exe", t), ("Explorer.EXE", t), ("explorer.exe", t.AddDays(2)), ("", t)]);
        Assert.Equal([("Explorer.EXE", 2, t.AddDays(2)), ("game.exe", 1, t)], hangs);
        string off = Volt.Desktop.ViewModels.FreezeViewModel.TextOf(hangs, watching: false), on = Volt.Desktop.ViewModels.FreezeViewModel.TextOf(hangs, watching: true);
        Assert.Contains(Volt.Desktop.Infrastructure.Loc.T("frz.name.explorer"), on);
        Assert.StartsWith(on, off);
        Assert.True(off.Length > on.Length);
        Assert.Equal("", Volt.Desktop.ViewModels.FreezeViewModel.TextOf([], watching: false));
    }
}
