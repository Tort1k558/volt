using Volt.Desktop.Services;

namespace Volt.Tests;

public class SettingsOfNewerVersionTests
{
    [Fact]
    public void What_a_newer_version_has_added_survives_an_older_one()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(file, """{"PeriodMs":2000,"OfTheFuture":{"A":[1,2]},"GameProfiles":{"game.exe":{"Record":false}}}""");
        var settings = AppSettings.Load(file);
        Assert.Equal(2000, settings.PeriodMs);
        Assert.False(settings.ShouldRecord("GAME.exe"));
        settings.PeriodMs = 500;
        settings.Save(file);
        Assert.Contains("OfTheFuture", File.ReadAllText(file));
        Assert.Equal(500, AppSettings.Load(file).PeriodMs);
        Assert.Equal(2, AppSettings.Load(file).Unknown!["OfTheFuture"].GetProperty("A")[1].GetInt32());
    }
}
