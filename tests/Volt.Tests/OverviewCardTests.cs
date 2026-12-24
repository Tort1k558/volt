using Volt.Desktop.ViewModels;

namespace Volt.Tests;

public class OverviewCardTests
{
    [Fact]
    public void A_drive_shows_its_temperature_unless_something_is_wrong_with_it()
    {
        Assert.Equal("46 °C", OverviewViewModel.DriveText(healthy: true, "Windows: healthy", "46 °C"));
        Assert.Equal("Windows: healthy", OverviewViewModel.DriveText(healthy: true, "Windows: healthy", null));
        Assert.Equal("Failing", OverviewViewModel.DriveText(healthy: false, "Failing", "46 °C")); // the warning must not hide behind a number
    }

    [Fact]
    public void Sensors_are_shown_in_units_people_read()
    {
        Assert.Equal((1024d, "GB"), SensorRow.Scale("MB", 24488));
        Assert.Equal((1d, "MB"), SensorRow.Scale("MB", 300));
        Assert.Equal((1e6, "MB/s"), SensorRow.Scale("B/s", 0)); // the unit does not jump while a drive rests
        Assert.Equal((1d, "MHz"), SensorRow.Scale("MHz", 4200));
    }

    [Fact]
    public void Stop_codes_stand_in_the_hint_and_not_in_the_sentence()
    {
        var line = CrashEvidenceLine.Of(new("corruption", 4, "PFN_LIST_CORRUPT"), System.Globalization.CultureInfo.InvariantCulture);
        Assert.DoesNotContain("PFN", line.Text);
        Assert.Contains("PFN_LIST_CORRUPT", line.Hint);
        Assert.Contains("4", line.Text);
        Assert.Null(CrashEvidenceLine.Of(new("mixedKits"), System.Globalization.CultureInfo.InvariantCulture).Hint);
    }

    /// <summary>Nobody may be asked to confirm a load without being told what will be loaded.</summary>
    [Fact]
    public void Every_check_names_what_it_loads()
    {
        foreach (var profile in new[] { new StabilityProfile("quick", "", TimeSpan.FromMinutes(5), true, true, true), new("cpu", "", TimeSpan.FromMinutes(5), true, false, false), new("gpu", "", TimeSpan.FromMinutes(5), false, false, true) })
        {
            Assert.NotEmpty(profile.Parts);
            Assert.False(profile.Line.TrimEnd().EndsWith('·'));
        }
    }
}
