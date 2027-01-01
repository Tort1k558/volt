using Volt.Desktop.Services;

namespace Volt.Tests;

public class SettingsFileTests
{
    private static (AppSettings Settings, string File) Saved(TempDir dir, params int[] minutes)
    {
        string file = Path.Combine(dir.Path, "settings.json");
        var s = new AppSettings();
        foreach (int m in minutes) { s.BackgroundMinutes = m; s.Save(file); }
        return (s, file);
    }

    [Theory]
    [InlineData("zeros")]
    [InlineData("empty")]
    [InlineData("half")]
    [InlineData("null")]
    public void After_a_power_cut_the_copy_is_used_and_survives_the_next_save(string damage)
    {
        using var dir = new TempDir();
        var (_, file) = Saved(dir, 45, 60);
        byte[] good = File.ReadAllBytes(file);
        File.WriteAllBytes(file, damage switch { "zeros" => new byte[good.Length], "empty" => [], "half" => good[..(good.Length / 2)], _ => "null"u8.ToArray() });
        var s = AppSettings.Load(file);
        Assert.Equal((45, "backup"), (s.BackgroundMinutes, s.Damage));
        s.Save(file);
        Assert.Equal((45, ""), (AppSettings.Load(file).BackgroundMinutes, AppSettings.Load(file).Damage));
        Assert.True(File.Exists(file + ".damaged"));
        // The good copy has not been replaced by the damaged file.
        File.Delete(file);
        Assert.Equal(45, AppSettings.Load(file).BackgroundMinutes);
    }

    [Fact]
    public void Without_a_copy_the_loss_is_admitted_and_the_file_kept()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(file, "{ \"BackgroundMinutes\": 6");
        Assert.Equal("lost", AppSettings.Load(file).Damage);
        Assert.Equal("{ \"BackgroundMinutes\": 6", File.ReadAllText(file + ".damaged"));
    }

    [Fact]
    public void A_file_of_an_older_version_gets_its_copy_at_the_first_start()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(file, "{ \"BackgroundMinutes\": 45, \"GoneLongAgo\": true }");
        AppSettings.Load(file);
        File.WriteAllText(file, "");
        Assert.Equal((45, "backup"), (AppSettings.Load(file) is var s ? s.BackgroundMinutes : 0, s.Damage));
    }

    [Fact]
    public void A_first_start_and_a_sound_file_say_nothing()
    {
        using var dir = new TempDir();
        Assert.Equal("", AppSettings.Load(Path.Combine(dir.Path, "settings.json")).Damage);
        var (_, file) = Saved(dir, 45, 60);
        Assert.Equal((60, ""), (AppSettings.Load(file).BackgroundMinutes, AppSettings.Load(file).Damage));
        Assert.DoesNotContain("Damage", File.ReadAllText(file));
    }

    [Fact]
    public void A_file_held_by_another_program_for_a_moment_is_waited_for()
    {
        using var dir = new TempDir();
        var (_, file) = Saved(dir, 45, 60);
        var hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        // A thread of its own: the shared ones may all be busy with other tests.
        new Thread(() => { Thread.Sleep(150); hold.Dispose(); }) { IsBackground = true }.Start();
        Assert.Equal((60, ""), (AppSettings.Load(file) is var s ? s.BackgroundMinutes : 0, s.Damage));
    }

    [Fact]
    public void A_file_that_stays_held_is_not_called_damaged_and_stays_where_it_is()
    {
        using var dir = new TempDir();
        var (_, file) = Saved(dir, 45, 60);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Equal((45, "held"), (AppSettings.Load(file) is var s ? s.BackgroundMinutes : 0, s.Damage));
        Assert.False(File.Exists(file + ".damaged"));
        Assert.Equal(60, AppSettings.Load(file).BackgroundMinutes);
    }

    /// <summary>Rows were taken out of the page Settings. What they had stored still counts, and is shown where it can be changed.</summary>
    [Fact]
    public void Choices_of_older_versions_survive_a_shorter_page()
    {
        using var dir = new TempDir();
        string file = System.IO.Path.Combine(dir.Path, "settings.json");
        System.IO.File.WriteAllText(file, """{"ExtraGames":["mygame"],"NotGames":["editor"],"PingHost":"1.1.1.1","AlertCpuTemperature":85,"AlertGpuTemperature":90,"AlertHardwareErrors":false,"PanelInTray":true,"KeepSessionsDays":90}""");
        Volt.Desktop.Services.AppSettings.Load(file).Save(file);
        var s = Volt.Desktop.Services.AppSettings.Load(file);
        Assert.Equal(("mygame", "editor", "1.1.1.1", 85.0, 90.0, false, true, 90), (s.ExtraGames[0], s.NotGames[0], s.PingHost, s.AlertCpuTemperature, s.AlertGpuTemperature, s.AlertHardwareErrors, s.PanelInTray, s.KeepSessionsDays));
        Assert.True(Volt.Desktop.ViewModels.SettingsViewModel.PanelUsed(s));
        Assert.False(Volt.Desktop.ViewModels.SettingsViewModel.PanelUsed(new()));
    }
}
