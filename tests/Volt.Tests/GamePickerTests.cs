using Volt.Core.Model;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>What is taken for a game, what the user says about it, and how the list of recordings follows.</summary>
public class GamePickerTests
{
    private static readonly HashSet<string> None = new(StringComparer.OrdinalIgnoreCase);
    private static WindowedProgram P(string path, bool large = true, int pid = 1, bool minimised = false) => new(pid, path, large, false, minimised);

    [Theory]
    // Launchers and tools lie in the folders of the libraries, too.
    [InlineData(@"D:\SteamLibrary\steamapps\common\Stellaris\Paradox Launcher.exe", false)]
    [InlineData(@"C:\Program Files\Epic Games\GTAV\GTAVLauncher.exe", false)]
    [InlineData(@"C:\Program Files\Rockstar Games\Launcher\Launcher.exe", false)]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\SteamVR\bin\win64\vrmonitor.exe", false)]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\Lossless Scaling\LosslessScaling.exe", false)]
    [InlineData(@"C:\Program Files\Epic Games\UE_5.4\Engine\Binaries\Win64\UnrealEditor.exe", false)]
    // Games no library folder and no list of Windows has told of.
    [InlineData(@"D:\Emulators\RPCS3\rpcs3.exe", true)]
    [InlineData(@"C:\Users\Anna\AppData\Roaming\.minecraft\runtime\jre-legacy\bin\javaw.exe", true)]
    [InlineData(@"C:\Users\Anna\AppData\Local\Roblox\Versions\version-1\RobloxPlayerBeta.exe", true)]
    [InlineData(@"C:\Program Files\Rockstar Games\Red Dead Redemption 2\RDR2.exe", true)]
    [InlineData(@"C:\Program Files\Java\bin\javaw.exe", false)]
    [InlineData(@"C:\Tools\Editor.exe", false)]
    public void Games_and_what_only_lies_beside_them(string path, bool game) => Assert.Equal(game, GameRules.IsGame(P(path), [], None));

    [Fact]
    public void An_emulator_in_the_background_is_no_game() => Assert.False(GameRules.IsGame(P(@"D:\RPCS3\rpcs3.exe", large: false), [], None));

    [Fact]
    public void What_the_user_says_counts_most()
    {
        const string tool = @"D:\SteamLibrary\steamapps\common\Some Tool\tool.exe", launcher = @"E:\My\MyLauncher.exe", minecraft = @"C:\Users\Anna\AppData\Roaming\.minecraft\runtime\bin\javaw.exe";
        Assert.True(GameRules.IsGame(P(tool), [], None));
        Assert.False(GameRules.IsGame(P(tool), [], None, ["TOOL"]));
        Assert.True(GameRules.IsGame(P(launcher), ["mylauncher"], None));
        Assert.False(GameRules.IsGame(P(minecraft), [], None, ["Minecraft"])); // refused by the name of its recordings

        var s = new AppSettings { AutoRecordGames = false };
        s.CallNoGame("tool");
        s.CallGame("tool", "tool");
        Assert.Equal((1, 0), (s.ExtraGames.Count, s.NotGames.Count));
        Assert.True(s.ShouldRecord("tool")); // although games in general are not recorded
        Assert.False(s.ShouldRecord("other"));
        s.CallNoGame("Tool");
        Assert.Empty(s.ExtraGames);
        Assert.Equal(["Tool"], s.NotGames);
    }

    [Fact]
    public void The_list_shows_what_can_be_a_game_and_what_it_counts_as()
    {
        List<WindowedProgram> programs =
        [
            P(@"C:\Windows\System32\mmc.exe", pid: 1), P(@"C:\Program Files\Google\chrome.exe", pid: 2), P(@"C:\Tools\tray.exe", large: false, pid: 3),
            P(@"E:\Old\adventure.exe", large: false, pid: 4, minimised: true), P(@"E:\Old\adventure.exe", pid: 5), P(@"E:\Tools\mods.exe", pid: 6),
            P(@"D:\RPCS3\rpcs3.exe", large: false, pid: 7, minimised: true), P(@"D:\steamapps\common\Racer\racer.exe", pid: 8),
        ];
        var rows = GamePickerViewModel.StatesOf(programs, [], ["mods"], None, now: 8, @"C:\Windows");
        Assert.Equal([("racer", "now"), ("rpcs3", "game"), ("adventure", ""), ("mods", "not")], rows.Select(r => (r.Name, r.State)));
    }

    [Fact]
    public void Recordings_can_be_narrowed_down_to_one_game()
    {
        SessionItem Item(string app, string name) => new(null!, new SessionInfo { Name = name, StartedUtc = DateTime.UtcNow }, app);
        SessionItem[] list = [Item("cs2", "cs2, 30.12.2026 16:00"), Item("", "Desktop"), Item("Minecraft", "after the update"), Item("CS2", "cs2, 29.12.2026")];
        var filters = SessionsViewModel.FiltersOf(list);
        Assert.Equal([null, "cs2", "Minecraft", ""], filters.Select(f => f.App));
        Assert.Contains("(2)", filters[1].Title);
        // The date stands below; a name somebody has given stays.
        Assert.Equal(["cs2", "Desktop", "after the update", "CS2"], list.Select(s => s.Title));
        Assert.True(SessionsViewModel.Matches(list[2], "minecraft", false));
        Assert.Equal("", list[0].FpsText); // not known yet is not zero
    }

    [Fact]
    public void A_game_that_closes_ends_the_run_with_its_last_frame()
    {
        var meter = new RunMeter();
        meter.Begin(1000);
        for (int i = 0; i < 1500; i++) meter.Frame(1000 + i * 10, 10);
        Assert.Equal((1000.0, 16_000.0), meter.EndWithLastFrame()!.Value); // and not when it was noticed, seconds later
        Assert.Equal(1500, meter.Take().Frames);

        meter.Begin(20_000);
        meter.Frame(20_000, 10);
        Assert.Null(meter.EndWithLastFrame()); // too short
        meter.Begin(30_000);
        Assert.Null(meter.EndWithLastFrame()); // no frame at all
        Assert.False(meter.Running);
    }
}
