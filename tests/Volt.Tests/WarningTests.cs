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

    /// <summary>
    /// A laptop whose card works at the highest temperature of its driver, with a loading screen every twenty minutes. By the ordinary
    /// rule that is told again after every pause.
    /// </summary>
    [Fact]
    public void A_part_that_is_built_to_work_at_its_limit_is_mentioned_once_a_day()
    {
        static bool Hit(int s) => AlertPolicy.TooHot(s % 1200 < 1080 ? 87 : 80, 87, double.PositiveInfinity).Hit;
        const int evening = 5 * 3600;
        var p = new AlertPolicy();
        Assert.True(Enumerable.Range(0, evening).Count(s => p.Lasts("gpu:own", Hit(s), Start.AddSeconds(s), AlertPolicy.AtOwnLimit)) > 10); // the rule before

        var told = new Dictionary<string, DateTime>();
        List<int> Evening(int day) { var fresh = new AlertPolicy(); return Enumerable.Range(0, evening).Where(s => fresh.AtLimit("gpu:own", Hit(s), Start.AddDays(day).AddSeconds(s), told)).ToList(); }
        Assert.Equal([60], Evening(0));
        Assert.Empty(Evening(0)); // Volt was started anew
        Assert.Single(Evening(1));
        Assert.True(new AlertPolicy().Now("cpu", TimeSpan.Zero, Start));
        var other = new AlertPolicy();
        Assert.Single(Enumerable.Range(0, 120), s => other.AtLimit("cpu", true, Start.AddSeconds(s), told)); // another part is news of its own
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
        var a = TrayService.DiskWarning("disk/a", "A", 1);
        var b = TrayService.DiskWarning("disk/b", "B", 1);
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
        new AppSettings { SilencedAlerts = { ["disk:disk/a"] = new() { Subject = "A", Level = 1, UntilUtc = Start } } }.Save(path);
        var kept = AppSettings.Load(path).SilencedAlerts["disk:disk/a"];
        Assert.Equal(("A", 1, Start), (kept.Subject, kept.Level, kept.UntilUtc));
        File.WriteAllText(path, "{}"); // settings of an older version
        Assert.Empty(AppSettings.Load(path).SilencedAlerts);
    }

    /// <summary>A drive that dies is not switched off for ever, and comes back at once when Windows gives it up.</summary>
    [Fact]
    public void Serious_warnings_are_put_off_for_a_week_or_until_it_gets_worse()
    {
        Warning drive = TrayService.DiskWarning("disk/a", "A", 1), broken = TrayService.DiskWarning("disk/a", "A", 2), heat = new("cpu", "hot");
        var silenced = new Dictionary<string, SilencedAlert> { [drive.Key] = drive.Silence(Start), [heat.Key] = heat.Silence(Start) };
        Assert.True(drive.IsSilenced(silenced, Start.AddDays(6)));
        Assert.False(drive.IsSilenced(silenced, Start.AddDays(8)));
        Assert.False(broken.IsSilenced(silenced, Start.AddMinutes(1)));
        Assert.NotEqual(drive.Text, broken.Text);
        silenced[broken.Key] = broken.Silence(Start);
        Assert.True(broken.IsSilenced(silenced, Start.AddDays(6)));
        Assert.True(drive.IsSilenced(silenced, Start.AddDays(6))); // better than it was
        Assert.True(heat.IsSilenced(silenced, Start.AddYears(1))); // a matter of taste stays off
        Assert.False(heat.IsSilenced(new Dictionary<string, SilencedAlert>(), Start));
        Assert.Contains("A", SettingsViewModel.TextOf(drive.Key, silenced[drive.Key]));
        Assert.Equal(heat.Name, SettingsViewModel.TextOf(heat.Key, silenced[heat.Key]));
    }

    [Theory]
    [InlineData("event:disk-hard:A", true)]
    [InlineData("event:winlog.whea-fatal", true)]
    [InlineData("event:winlog.whea-corrected", false)]
    [InlineData("event:winlog.disk-error:A", false)]
    [InlineData("fan:x", false)]
    [InlineData("space", false)]
    public void What_is_serious(string key, bool serious) => Assert.Equal(serious, new Warning(key, "").Serious);
}
