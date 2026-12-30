using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>"3 GB left, and I am afraid to delete the wrong thing."</summary>
public class SpaceHelperTests
{
    [Theory]
    [InlineData(@"C:\Windows\WinSxS", "winsxs")] // superuser.com/questions/1
    [InlineData(@"C:\Windows\WinSxS\amd64_something\file.dll", "winsxs")]
    [InlineData(@"C:\Windows\Installer\1a2b.msi", "installer")] // superuser.com/questions/1050417
    [InlineData(@"C:\ProgramData\Package Cache\{1}", "installer")]
    [InlineData(@"C:\Windows\System32\DriverStore\FileRepository", "drivers")]
    [InlineData(@"C:\Windows\SoftwareDistribution\Download", "updates")]
    [InlineData(@"c:\windows\system32\config", "windows")]
    [InlineData(@"C:\Windows.old\Users", "oldwindows")]
    [InlineData(@"C:\$WINDOWS.~BT", "setup")]
    [InlineData(@"C:\pagefile.sys", "pagefile")]
    [InlineData(@"C:\hiberfil.sys", "hibernation")]
    [InlineData(@"C:\Program Files (x86)\Game", "programs")]
    [InlineData(@"C:\Users\me\AppData\Local\Thing", "appdata")]
    [InlineData(@"D:\System Volume Information", "restore")] // superuser.com/questions/964820
    [InlineData(@"D:\$RECYCLE.BIN\S-1", "recycle")]
    [InlineData(@"D:\Windows\WinSxS", "")] // on another drive it may be anything
    [InlineData(@"C:\Users\me\Documents", "")]
    [InlineData(@"C:\WindowsApps", "")]
    [InlineData(@"C:\", "")]
    public void Well_known_folders_are_explained(string path, string key)
    {
        Assert.Equal(key, KnownPlaces.Of(path, @"C:\"));
        if (key.Length > 0) Assert.NotEqual("space.about." + key, Loc.T("space.about." + key));
    }

    /// <summary>Steam removes what it has installed; mods, saves and settings of the player stay behind, often with many gigabytes.</summary>
    [Fact]
    public void A_game_folder_Steam_no_longer_knows_is_found()
    {
        using var dir = new TempDir();
        string common = Path.Combine(dir.Path, "common");
        foreach (string game in new[] { "Portal 2", "Skyrim", "Rust" }) Directory.CreateDirectory(Path.Combine(common, game));
        File.WriteAllText(Path.Combine(dir.Path, "appmanifest_620.acf"), "\"AppState\"\n{\n\t\"appid\"\t\t\"620\"\n\t\"installdir\"\t\t\"portal 2\"\n}");
        File.WriteAllText(Path.Combine(dir.Path, "appmanifest_252490.acf"), "\"AppState\"\n{\n\t\"installdir\"\t\t\"Rust\"\n}");
        Assert.Equal(["Skyrim"], SpaceAdvisor.LeftGames(dir.Path).Select(Path.GetFileName));

        // As long as one list cannot be read, nobody knows which game it belongs to.
        using (File.Open(Path.Combine(dir.Path, "appmanifest_620.acf"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Empty(SpaceAdvisor.LeftGames(dir.Path));
        File.WriteAllText(Path.Combine(dir.Path, "appmanifest_620.acf"), "");
        Assert.Empty(SpaceAdvisor.LeftGames(dir.Path));
        Assert.Empty(SpaceAdvisor.LeftGames(Path.Combine(dir.Path, "missing")));
    }

    [Theory]
    [InlineData("cleanup", "ok")]
    [InlineData("hibernation", "ok")]
    [InlineData("docker", "shrink")]
    [InlineData("wsl", "shrink")]
    [InlineData("models", "move")]
    [InlineData("phone", "move")]
    [InlineData("steam", "move")]
    [InlineData("oldwindows", "look")]
    [InlineData("setup", "look")]
    [InlineData("restore", "look")]
    [InlineData("leftgame", "look")]
    [InlineData("downloads", "look")]
    public void Every_large_thing_says_whether_it_may_go(string kind, string verdict)
    {
        Assert.Equal(verdict, SpaceAdvice.VerdictOf(kind, null));
        Assert.NotEqual("space.verdict." + verdict, Loc.T("space.verdict." + verdict));
        Assert.NotEqual("space.kind." + kind, Loc.F("space.kind." + kind, "x"));
        Assert.NotEqual("space.text." + kind, Loc.T("space.text." + kind));
    }

    /// <summary>Without the file a laptop that runs empty loses whatever was open.</summary>
    [Fact]
    public void Hibernation_is_judged_by_whether_there_is_a_battery()
    {
        Assert.Equal("ok", SpaceAdvice.VerdictOf("hibernation", null, battery: false));
        Assert.Equal("look", SpaceAdvice.VerdictOf("hibernation", null, battery: true));
        Assert.Equal("ok", SpaceAdvice.VerdictOf("cleanup", null, battery: true));
        string desktop = SpaceAdvice.HibernationText(battery: false, elevated: true), laptop = SpaceAdvice.HibernationText(battery: true, elevated: true);
        Assert.Equal(Loc.T("space.text.hibernation"), desktop);
        Assert.Equal(Loc.T("space.text.hibernation.battery"), laptop);
        Assert.NotEqual(desktop, laptop);
        Assert.EndsWith(Loc.T("space.needsAdmin"), SpaceAdvice.HibernationText(battery: true, elevated: false));
        foreach (string l in Volt.Core.Localization.Localizer.Languages) // both say that Fast Startup goes too
            foreach (string key in new[] { "space.text.hibernation", "space.text.hibernation.battery" })
                Assert.Contains(l == "ru" ? "быстрого запуска" : "Fast Startup", Volt.Core.Localization.Localizer.Load(l)[key]);
    }

    [Theory]
    [InlineData(128, false)] // no battery
    [InlineData(0, true)] // neither high nor low
    [InlineData(1, true)]
    [InlineData(8, true)] // charging
    [InlineData(255, true)] // unknown: rather one warning too many
    public void A_battery_is_recognised(byte flag, bool there) => Assert.Equal(there, Volt.Windows.Inventory.InventoryService.HasBattery(flag));

    [Fact]
    public void The_page_file_may_shrink_only_when_it_is_larger_than_needed()
    {
        Assert.Equal("keep", SpaceAdvice.VerdictOf("pagefile", null));
        Assert.Equal("keep", SpaceAdvice.VerdictOf("pagefile", "needed"));
        Assert.Equal("shrink", SpaceAdvice.VerdictOf("pagefile", "spare"));
    }

    [Fact]
    public void The_real_drive_can_be_asked() => Assert.All(SpaceAdvisor.Find(default), f => Assert.True(f.Bytes >= SpaceAdvisor.Minimum));
}
