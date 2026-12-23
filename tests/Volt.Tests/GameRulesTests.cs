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
}
