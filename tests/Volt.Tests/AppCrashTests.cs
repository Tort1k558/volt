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

    private static string Meaning(string code, string module = "KERNELBASE.dll", string by = "", string net = "") => AppCrashes.KindOf(new AppCrash(DateTime.UtcNow, "a.exe", module, code, "", by, net));

    /// <summary>All of these were called "Windows module" or "the program's own module".</summary>
    [Theory]
    [InlineData("0xC0000409", "ucrtbase.dll", "itself")] // superuser.com/questions/1397010, 146 000 views
    [InlineData("c000001d", "lmstudiocore.dll", "instruction")] // lmstudio-bug-tracker 2515: a processor without AVX2
    [InlineData("c0000374", "ntdll.dll", "heap")]
    [InlineData("0xC0000006", "qbittorrent.exe", "read")] // qBittorrent 18838: the drive was pulled out
    [InlineData("c00000fd", "ntdll.dll", "stack")]
    [InlineData("e0434352", "KERNELBASE.dll", "net")]
    [InlineData("c0000005", "MSVCP140.dll", "runtime")]
    [InlineData("80000003", "nvgpucomp64.dll", "gpu")] // solidcraft 6523
    [InlineData("c0000005", "ntdll.dll", "system")]
    [InlineData("c0000005", "Game.exe", "app")]
    public void The_code_of_the_error_is_explained(string code, string module, string kind) => Assert.Equal(kind, Meaning(code, module));

    [Theory]
    [InlineData(@"D:\Games\Fallout\game.exe", "RTSSHooks64.dll", @"C:\Program Files (x86)\RivaTuner Statistics Server\RTSSHooks64.dll", "RivaTuner Statistics Server (MSI Afterburner)")] // NVForever 4958
    [InlineData(@"D:\Games\Fallout\game.exe", "RTSSHooks64.dll_unloaded", "RTSSHooks64.dll", "RivaTuner Statistics Server (MSI Afterburner)")] // Rubylight 361
    [InlineData(@"C:\Windows\explorer.exe", "NCOverlays.dll", @"C:\Program Files\Nextcloud\shellext\NCOverlays.dll", "Nextcloud")] // nextcloud/desktop 11738
    [InlineData(@"C:\Program Files\Nextcloud\nextcloud.exe", "NCOverlays.dll", @"C:\Program Files\Nextcloud\shellext\NCOverlays.dll", "")]
    [InlineData(@"C:\Users\Anna\app\tool.exe", "coreclr.dll", @"C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.0\coreclr.dll", "")] // shared by many
    [InlineData(@"C:\Windows\explorer.exe", "secret.dll", @"C:\Users\Anna\secret\secret.dll", "")] // never a private folder
    [InlineData(@"C:\Windows\explorer.exe", "ntdll.dll", @"C:\Windows\System32\ntdll.dll", "")]
    [InlineData("", "x.dll", @"C:\Program Files\Some\bin\x.dll", "")]
    public void A_library_of_another_program_is_named(string app, string module, string path, string by) => Assert.Equal(by, AppCrashes.StrangerIn(app, module, path));

    [Theory]
    [InlineData("Application: Rapr.exe\nFramework Version: v4.0.30319\nDescription: The process was terminated due to an unhandled exception.\nException Info: System.IO.FileLoadException\n   at Rapr.Program.Main()", "Rapr.exe", "System.IO.FileLoadException", "net.missing")]
    [InlineData("Приложение: Tool.exe\nСведения об исключении: System.Configuration.ConfigurationErrorsException: x\n", "Tool.exe", "System.Configuration.ConfigurationErrorsException", "net.settings")]
    [InlineData("Application: a.exe\nException Info: System.InvalidOperationException: Cannot read keys", "a.exe", "System.InvalidOperationException", "net.other")]
    public void The_error_of_a_net_program_is_found_in_any_language(string text, string app, string error, string kind)
    {
        Assert.Equal((app, error), AppCrashes.NetError(text));
        Assert.Equal(kind, Meaning("e0434352", net: error));
        Assert.Equal(kind == "net.other", Volt.Desktop.ViewModels.CrashesViewModel.MeaningOf(new("a.exe", "x", 1, DateTime.UtcNow, kind, Net: error)).Contains("InvalidOperationException", StringComparison.Ordinal));
    }

    private static AppCrash Hit(string app, string module, string place, string code = "c0000005", bool own = false) => new(DateTime.UtcNow, app, module, code) { Place = place, OwnBuild = own };

    /// <summary>Four programs, each time in another place: that is how damaged memory looks (superuser.com/questions/1541714).</summary>
    private static readonly AppCrash[] Damaged = [Hit("chrome.exe", "chrome.dll", "1a20"), Hit("chrome.exe", "ntdll.dll", "77f0"), Hit("Game.exe", "Game.exe", "9911"), Hit("explorer.exe", "ntdll.dll", "c0000374", "c0000374"), Hit("steam.exe", "tier0_s64.dll", "31b0")];

    [Fact]
    public void Damaged_data_in_unrelated_programs_leads_to_the_memory_test()
    {
        Assert.Equal(4, AppCrashes.Unrelated(Damaged).Count);
        Assert.Empty(AppCrashes.Unrelated(Damaged[..4])); // three programs
        Assert.Empty(AppCrashes.Unrelated(Damaged[1..])); // each only once: that may be four faults
        // One of them crashes in the same place again: that is a fault in the program.
        Assert.Empty(AppCrashes.Unrelated([.. Damaged, Hit("steam.exe", "tier0_s64.dll", "31b0")]));
    }

    /// <summary>The rule before counted all of these: programs being written, the hosts that run them, and one that stops itself.</summary>
    [Fact]
    public void The_pc_of_a_developer_is_left_alone()
    {
        AppCrash[] developer = [Hit("MyTool.exe", "MyTool.exe", "1010", own: true), Hit("MyTool.exe", "MyTool.exe", "2020", own: true), Hit("parser.exe", "ucrtbase.dll", "3030", own: true), Hit("node.exe", "addon.node", "44"), Hit("node.exe", "node.exe", "45"),
            Hit("python.exe", "torch_cpu.dll", "55"), Hit("testhost.exe", "coreclr.dll", "66"), Hit("devenv.exe", "ntdll.dll", "77"), Hit("script.exe", "Qt6Gui.dll", "5b9a0"), Hit("script.exe", "Qt6Gui.dll", "5b9a0"), Hit("app.exe", "KERNELBASE.dll", "88", "80000003")];
        Assert.Empty(AppCrashes.Unrelated(developer));
        Assert.True(developer.Where(c => AppCrashes.KindOf(c) is "app" or "system").Select(c => c.App).Distinct().Count() >= 4); // what sufficed before
    }

    [Theory]
    [InlineData(@"C:\Users\Anna\source\repos\Tool\bin\Debug\net10.0\Tool.exe", true)]
    [InlineData(@"D:\work\parser\target\release\parser.exe", true)]
    [InlineData(@"C:\Program Files\Steam\steam.exe", false)]
    [InlineData(@"C:\Games\Release.exe", false)]
    public void Programs_being_written_are_known_by_their_folder(string path, bool own) => Assert.Equal(own, AppCrashes.Built(path));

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
