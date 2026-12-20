using Volt.Desktop.Services;

namespace Volt.Tests;

public class GameProfileTests
{
    [Fact]
    public void Per_game_choice_overrides_the_global_setting()
    {
        var s = new AppSettings { AutoRecordGames = false, OverlayOnGame = true };
        s.GameProfiles["cs2"] = new GameProfile { Record = true, Overlay = false };
        Assert.True(s.ShouldRecord("CS2"));          // case-insensitive
        Assert.False(s.ShouldShowOverlay("cs2"));
        Assert.False(s.ShouldRecord("other"));
        Assert.True(s.ShouldShowOverlay("other"));
        s.GameProfiles["half"] = new GameProfile { Record = null };
        Assert.False(s.ShouldRecord("half"));
    }

    [Fact]
    public void Profiles_survive_json_round_trip_with_case_insensitive_keys()
    {
        var s = new AppSettings();
        s.GameProfiles["Game"] = new GameProfile { Overlay = true, Note = "DX12" };
        var json = System.Text.Json.JsonSerializer.Serialize(s);
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.True(back.ShouldShowOverlay("game"));
    }
}
