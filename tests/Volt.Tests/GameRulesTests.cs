using Volt.Desktop.Services;

namespace Volt.Tests;

public class GameRulesTests
{
    private static readonly HashSet<string> Windows = new(StringComparer.OrdinalIgnoreCase) { @"E:\Red Dead Redemption 2\RDR2.exe", @"C:\Program Files\reWASD\Engine.exe", @"C:\Program Files\Google\chrome.exe" };
    private static WindowedProgram P(string path, bool large = true, bool front = false, int pid = 1) => new(pid, path, large, front);

    [Theory]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Brawlhalla\Brawlhalla.exe", false, true)]
    [InlineData(@"e:\red dead redemption 2\rdr2.exe", true, true)] // an ordinary folder, known to Windows
    [InlineData(@"E:\Red Dead Redemption 2\RDR2.exe", false, false)] // not yet: its window is still small
    [InlineData(@"C:\Program Files\reWASD\Engine.exe", false, false)] // on Windows' list, but works in the background
    [InlineData(@"C:\Program Files\Google\chrome.exe", true, false)]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\x\UnityCrashHandler64.exe", true, false)]
    [InlineData(@"C:\Tools\Editor.exe", true, false)]
    [InlineData(@"C:\My\Emulator.exe", false, true)] // the user has named it
    public void Games_are_recognised_by_folder_by_windows_and_by_the_user(string path, bool large, bool game) =>
        Assert.Equal(game, GameRules.IsGame(P(path, large), ["emulator"], Windows));

    [Fact]
    public void The_game_in_front_counts()
    {
        var a = P("a", pid: 1);
        var b = P("b", pid: 2);
        Assert.Equal(1, GameRules.Choose([a, b], null)?.Pid);
        Assert.Equal(2, GameRules.Choose([a, b], 2)?.Pid);
        Assert.Equal(1, GameRules.Choose([a with { Front = true }, b], 2)?.Pid);
        Assert.Null(GameRules.Choose([], 2));
    }

    [Fact]
    public void Paths_and_lists_of_this_pc_can_be_read()
    {
        Assert.Equal(Environment.ProcessPath, GameWatcher.PathOf(Environment.ProcessId), ignoreCase: true);
        Assert.Null(GameWatcher.PathOf(-5));
        Assert.All(GameWatcher.Programs(), p => Assert.True(Path.IsPathRooted(p.Path)));
        Assert.DoesNotContain("", GameRules.WindowsList());
    }

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\tModLoader\dotnet\dotnet.exe", "tModLoader")]
    [InlineData(@"E:\SteamLibrary\steamapps\common\Project Zomboid\jre64\bin\javaw.exe", "Project Zomboid")]
    [InlineData(@"C:\Users\Anna\AppData\Local\Packages\Microsoft.4297127D64EC6_8wekyb3d8bbwe\LocalCache\Local\runtime\java-runtime-delta\windows-x64\java-runtime-delta\bin\javaw.exe", "Minecraft")]
    [InlineData(@"C:\Users\Anna\AppData\Roaming\.minecraft\runtime\jre-legacy\bin\javaw.exe", "Minecraft")]
    [InlineData(@"C:\Users\Anna\Desktop\secret project\.venv\Scripts\python.exe", "")] // goes into reports: no folders of the user
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\Dota 2\game\bin\win64\dota2.exe", "")] // its own name is known everywhere
    [InlineData(@"C:\Program Files\dotnet\dotnet.exe", "")]
    [InlineData("", "")]
    public void A_game_inside_of_a_host_has_its_own_name(string path, string game) => Assert.Equal(game, Volt.Windows.ProgramNames.GameOf(path));

    [Fact]
    public void A_running_program_is_named_by_its_folder()
    {
        string root = Path.Combine(Path.GetTempPath(), "volt-names-" + Guid.NewGuid().ToString("N")), folder = Path.Combine(root, "steamapps", "common", "Test Game", "jre", "bin");
        Directory.CreateDirectory(folder);
        string exe = Path.Combine(folder, "javaw.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            Assert.Equal("Test Game", Volt.Windows.ProgramNames.Game(p.Id, "javaw"));
            Assert.Equal("Test Game (javaw)", Volt.Windows.ProgramNames.Shown(p.Id, "javaw"));
            Assert.Equal("ping", Volt.Windows.ProgramNames.Game(p.Id, "ping")); // no host: nothing is looked up
            using var others = new Volt.Windows.Frames.ActivitySampler(() => Environment.ProcessId);
            others.Sample();
            Assert.Contains("Test Game (javaw)", others.Names);
            Assert.Contains(Volt.Windows.Latency.FlightRecorder.Owners().Values, o => o.Process == p.Id && o.Name == "Test Game (javaw)");
            using var asGame = new Volt.Windows.Frames.ActivitySampler(() => p.Id);
            asGame.Sample();
            Assert.DoesNotContain("Test Game (javaw)", asGame.Names); // the game itself is never opened
            Assert.Contains("javaw.exe", asGame.Names, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            p.Kill();
            p.WaitForExit(5000);
            for (int i = 0; i < 20; i++) try { Directory.Delete(root, true); break; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    [Fact]
    public void Rules_made_under_the_old_name_still_count()
    {
        var s = new AppSettings { AutoRecordGames = true };
        s.GameProfiles["javaw"] = new GameProfile { Record = false };
        Assert.False(s.ShouldRecord("Minecraft", "javaw"));
        Assert.True(s.ShouldRecord("dota2", "dota2"));
        s.GameProfiles["Minecraft"] = new GameProfile { Record = true };
        Assert.True(s.ShouldRecord("Minecraft", "javaw"));
    }
}
