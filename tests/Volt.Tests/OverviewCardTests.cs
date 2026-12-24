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

    [Fact]
    public void A_stick_that_is_pulled_out_leaves_the_card_and_a_new_one_gets_a_line()
    {
        var card = new OverviewCard { IsStorage = true };
        card.Rows.Add(new OverviewRow("", Volt.Core.Model.MetricRole.DiskHealth, "disk", "Some drive"));
        void Show(params (string, long, long)[] volumes) => OverviewViewModel.ShowRoom(card, volumes, "c:\\", System.Globalization.CultureInfo.InvariantCulture);
        const long gb = 1L << 30;
        Show(("C:\\", 25 * gb, 100 * gb), ("D:\\", 7 * gb, 50 * gb));
        Assert.Equal(75, card.Bar);
        Assert.Contains("25", card.Headline);
        Show(("C:\\", 25 * gb, 100 * gb), ("D:\\", 7 * gb, 50 * gb), ("F:\\", 3 * gb, 8 * gb));
        Assert.Equal(["7", "3"], card.Rows.Take(2).Select(r => r.Value.Split('.', ' ')[0]));
        Assert.Equal("Some drive", card.Rows[2].Label);
        Show(("C:\\", 25 * gb, 100 * gb), ("D:\\", 7 * gb, 50 * gb));
        Assert.Equal([true, false, true], card.Rows.Select(r => r.Visible));
        Show(("C:\\", 25 * gb, 100 * gb), ("D:\\", 7 * gb, 50 * gb), ("F:\\", 1 * gb, 8 * gb));
        Assert.Equal((3, true), (card.Rows.Count, card.Rows[1].Visible)); // the same line again, not a second one
    }

    /// <summary>Most PCs do not have the driver. After the restart as administrator the same button stood there, greyed out.</summary>
    [Fact]
    public void The_way_to_all_sensors_has_no_dead_end()
    {
        Assert.Equal("admin", OverviewViewModel.AccessStep(elevated: false, driverInstalled: false));
        Assert.Equal("admin", OverviewViewModel.AccessStep(elevated: false, driverInstalled: true));
        Assert.Equal("driver", OverviewViewModel.AccessStep(elevated: true, driverInstalled: false));
        Assert.Equal("again", OverviewViewModel.AccessStep(elevated: true, driverInstalled: true));
    }
}
