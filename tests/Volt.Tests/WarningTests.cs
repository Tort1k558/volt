using Volt.Core.Localization;
using Volt.Core.Sampling;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>What Volt says from the notification area: at the right time, not again and again, and with a way to the answer.</summary>
public class WarningTests
{
    private static readonly DateTime Start = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(94, 100, false)]  // an Intel processor at work
    [InlineData(95, 100, false)]  // was told before, for nothing
    [InlineData(99, 100, true)]
    [InlineData(89, 90, true)]    // Ryzen 7 5800X: was never told, it cannot get to 95
    [InlineData(94, null, false)]
    [InlineData(95, null, true)]  // not known: the number from the settings
    public void Heat_is_told_at_the_limit_of_the_processor(double celsius, int? own, bool hit) => Assert.Equal(hit, AlertPolicy.TooHot(celsius, own, 95).Hit);

    [Fact]
    public void Touching_the_own_limit_for_a_moment_is_no_news()
    {
        var p = new AlertPolicy();
        List<int> Told(Func<int, double> celsius) => Enumerable.Range(0, 1200).Where(s => { var (hit, lasting) = AlertPolicy.TooHot(celsius(s), 90, 95); return p.Lasts("cpu", hit, Start.AddSeconds(s), lasting); }).ToList();
        Assert.Empty(Told(s => s % 60 < 40 ? 90 : 75)); // every compiled file touches it
        p = new();
        Assert.Equal([60], Told(_ => 90));
        Assert.False(AlertPolicy.TooHot(null, 90, 95).Hit);
        Assert.False(AlertPolicy.TooHot(null, null, 95).Hit);
    }

    /// <summary>An alert of the user on a value that simply stays there was repeated every ten minutes, all day.</summary>
    [Fact]
    public void An_own_alert_is_told_once_and_not_every_ten_minutes()
    {
        var p = new AlertPolicy();
        Assert.Equal([0, 7200], Enumerable.Range(0, 8000).Where(s => p.Lasts("custom:x", true, Start.AddSeconds(s), TimeSpan.Zero)));
    }

    [Theory]
    [InlineData("cpu", "", "sensors")]
    [InlineData("gpu", "", "sensors")]
    [InlineData("fan:lhm/board/fan/2", "Board: fan 2", "sensors")]
    [InlineData("custom:lhm/x/True80", "My sensor", "sensors")]
    [InlineData("disk:disk/wdc", "WDC", "disks")]
    [InlineData("event:disk-hard:WDC", "WDC", "health")]
    [InlineData("event:winlog.disk-error:WDC", "WDC", "health")]
    [InlineData("event:winlog.whea-corrected", "", "crashes")]
    [InlineData("event:winlog.display-reset", "", "crashes")]
    [InlineData("memory", "", "crashes")]
    [InlineData("space", "", "space")]
    public void Every_warning_has_a_name_and_a_page(string key, string subject, string page)
    {
        Assert.Equal(page, Warning.PageOf(key));
        string name = Warning.NameOf(key, subject);
        Assert.DoesNotContain("warn.", name);
        Assert.DoesNotContain("winlog.", name);
        Assert.EndsWith(subject, name);
        foreach (string language in Localizer.Languages) Assert.True(new Localizer(language).Has(key.StartsWith("event:winlog.w", StringComparison.Ordinal) || key.Contains("display") ? key.Split(':')[1] + ".title" : "warn." + key.Split(':')[0]));
    }

    [Fact]
    public void Drives_are_silenced_one_by_one()
    {
        var a = TrayService.DiskWarning("disk/a", "A");
        var b = TrayService.DiskWarning("disk/b", "B");
        Assert.NotEqual(a.Key, b.Key);
        Assert.Contains("A", a.Text);
        Assert.Contains("A", a.Name);
    }

    [Fact]
    public void A_temperature_the_user_has_chosen_still_counts()
    {
        Assert.True(new AppSettings().UsesOwnLimits);
        Assert.False(new AppSettings { AlertCpuTemperature = 80 }.UsesOwnLimits); // from an older version
        Assert.True(new AppSettings { AlertCpuTemperature = 80, AlertOwnLimits = true }.UsesOwnLimits);
        Assert.False(new AppSettings { AlertOwnLimits = false }.UsesOwnLimits);
        string text = SettingsViewModel.LimitsText(new(90, new Dictionary<string, double>()));
        Assert.Contains("90", text);
        Assert.Contains(Volt.Desktop.Infrastructure.Loc.T("settings.ownLimits.unknown"), text);
    }

    [Fact]
    public void What_is_silenced_survives_a_restart()
    {
        using var dir = new TempDir();
        string path = Path.Combine(dir.Path, "settings.json");
        new AppSettings { SilencedAlerts = { ["disk:disk/a"] = "A" } }.Save(path);
        Assert.Equal("A", AppSettings.Load(path).SilencedAlerts["disk:disk/a"]);
        File.WriteAllText(path, "{}"); // settings of an older version
        Assert.Empty(AppSettings.Load(path).SilencedAlerts);
    }

    /// <summary>One look a second at a fan; returns the seconds at which it is told that it has stopped.</summary>
    private static List<int> Stopped(int seconds, Func<int, double?> rpm, Func<int, double?> heat, Func<int, double?>? second = null)
    {
        var watch = new FanWatch();
        return Enumerable.Range(0, seconds).Where(s =>
        {
            List<FanReading> all = [new("a", "board", rpm(s), heat(s))];
            if (second is not null) all.Add(new("b", "board", second(s), heat(s)));
            return watch.Look(all, Start.AddSeconds(s)).Contains("a");
        }).ToList();
    }

    /// <summary>"One fan had a cable stuck in the blades and I didn't know" (github.com/Rem0o/FanControl.Releases/issues/807).</summary>
    [Fact]
    public void A_fan_that_stops_in_the_heat_is_told_once() => Assert.Equal([1030], Stopped(4000, s => s < 1000 ? 900 : 0, s => s < 1000 ? 45 : 75));

    [Fact]
    public void Fans_that_rest_on_purpose_are_left_alone()
    {
        Assert.Empty(Stopped(4000, s => s < 1000 ? 900 : 0, _ => 45));                                  // cool: it may rest
        Assert.Empty(Stopped(4000, s => s % 800 < 400 ? 900 : 0, s => s % 800 < 400 ? 66 : 58));         // starts and stops by the heat
        Assert.Empty(Stopped(4000, s => s % 800 < 400 ? 900 : 0, s => s % 800 < 400 ? 70 : 64));         // the same in a warm case
        Assert.Empty(Stopped(4000, _ => 0, _ => 80));                                                    // an empty connector has never turned
        Assert.Empty(Stopped(4000, s => s < 60 ? 900 : 0, _ => 80));                                     // one minute tells nothing about it
        Assert.Empty(Stopped(4000, s => s < 1000 ? 900 : s % 20 < 15 ? 0 : 300, s => s < 1000 ? 45 : 75)); // turns after all, slowly
        Assert.Empty(Stopped(4000, s => s < 1000 ? 900 : null, s => s < 1000 ? 45 : 75));                // no value is not zero
        Assert.Empty(Stopped(4000, s => s < 1000 ? 900 : 0, s => s < 1000 ? 45 : null));                 // nobody knows how hot it is
    }

    [Fact]
    public void All_fans_at_once_are_a_silent_chip_and_not_broken_fans()
    {
        Assert.Empty(Stopped(4000, s => s < 1000 ? 900 : 0, s => s < 1000 ? 45 : 75, s => s < 1000 ? 1200 : 0));
        Assert.Equal([1030], Stopped(4000, s => s < 1000 ? 900 : 0, s => s < 1000 ? 45 : 75, _ => 1200));
    }

    [Fact]
    public void A_fan_that_stops_again_is_told_again() => Assert.Equal([1030, 2030], Stopped(4000, s => s is < 1000 or >= 1500 and < 2000 ? 900 : 0, s => s is < 1000 or >= 1500 and < 2000 ? 45 : 75));
}
