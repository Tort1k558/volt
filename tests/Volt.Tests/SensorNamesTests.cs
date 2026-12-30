using System.Runtime.CompilerServices;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>Finding one sensor among two hundred: plain names, a search that knows both names, and nothing that measures nothing.</summary>
public class SensorNamesTests
{
    private static MetricInfo M(string name, MetricKind kind, MetricRole role = MetricRole.None) => new("k", "d", name, kind, "", "LibreHardwareMonitor", role);

    [Fact]
    public void Every_name_has_words_in_both_languages()
    {
        foreach (string language in Localizer.Languages)
        {
            var loc = new Localizer(language);
            Assert.All(SensorNames.Known, k => Assert.True(loc.Has("sname." + k.Key), $"{language} {k.Key}"));
            // A name with a number has to show it, or eight cores would all be called the same.
            Assert.All(SensorNames.Known, k => Assert.Equal(k.Name.Contains('*'), loc["sname." + k.Key].Contains("{0}")));
            foreach (var d in Enum.GetValues<SensorDoubt>().Where(d => d != SensorDoubt.None))
            {
                Assert.True(loc.Has("sensors.why." + d));
                Assert.Contains("{0}", loc["sensors.hidden." + d]);
            }
        }
    }

    [Theory]
    [InlineData(DeviceKind.Cpu, MetricKind.Temperature, "CCD1 (Tdie)", "ccd", "1")]
    [InlineData(DeviceKind.Cpu, MetricKind.Temperature, "P-Core #12 Distance to TjMax", "distanceP", "12")]
    [InlineData(DeviceKind.Cpu, MetricKind.Voltage, "Core (SVI2 TFN)", "coreVoltage", "")] // the 2 is part of the name
    [InlineData(DeviceKind.Cpu, MetricKind.Voltage, "Core #3 VID", "vid", "3")]
    [InlineData(DeviceKind.Gpu, MetricKind.Temperature, "GPU Memory Junction", "vramHeat", "")]
    [InlineData(DeviceKind.Motherboard, MetricKind.Temperature, "Temperature #3", "unnamedHeat", "3")]
    public void Names_of_the_library_become_plain(DeviceKind device, MetricKind kind, string name, string key, string number) =>
        Assert.Equal(Volt.Desktop.Infrastructure.Loc.F("sname." + key, number), SensorNames.Of(M(name, kind), device));

    [Theory]
    [InlineData(DeviceKind.Motherboard, MetricKind.Temperature, "VRM MOS")]
    [InlineData(DeviceKind.Motherboard, MetricKind.Voltage, "+12V")]
    [InlineData(DeviceKind.Gpu, MetricKind.Voltage, "GPU Hot Spot")] // another kind of value is another sensor
    [InlineData(DeviceKind.Cpu, MetricKind.Temperature, "Core 1 of 8")]
    public void An_unknown_name_stays_as_it_is(DeviceKind device, MetricKind kind, string name) => Assert.Equal(name, SensorNames.Of(M(name, kind), device));

    private static LiveValue Seen(double min, double max, long count = 60) => new(max, SampleStatus.Ok, true, min, max, max, count, DateTime.UtcNow);
    private static LiveValue Never(SampleStatus status) => new(double.NaN, status, true, double.NaN, double.NaN, double.NaN, 0, default);

    [Fact]
    public void Open_connectors_of_the_board_are_recognised()
    {
        static SensorDoubt Heat(LiveValue v, DeviceKind d = DeviceKind.Motherboard) => SensorNames.Doubt(M("Temperature #3", MetricKind.Temperature), d, v);
        static SensorDoubt Fan(LiveValue v, string name = "Fan #3", DeviceKind d = DeviceKind.Motherboard) => SensorNames.Doubt(M(name, MetricKind.FanSpeed), d, v);
        Assert.Equal(SensorDoubt.NoSensor, Heat(Seen(127, 127)));
        Assert.Equal(SensorDoubt.NoSensor, Heat(Never(SampleStatus.ReadError))); // −55 and 0 are no values at all
        Assert.Equal(SensorDoubt.NoSensor, Heat(Seen(0.5, 1)));
        Assert.Equal(SensorDoubt.None, Heat(Seen(127, 127, count: 1))); // one moment proves nothing
        Assert.Equal(SensorDoubt.None, Heat(Seen(38, 127))); // it has worked, so something is wrong now
        Assert.Equal(SensorDoubt.None, Heat(Seen(82, 88))); // hot, and nobody knows whether that is true
        Assert.Equal(SensorDoubt.None, Heat(Seen(112, 118), DeviceKind.Gpu)); // a card this hot must be seen
        Assert.Equal(SensorDoubt.FanStill, Fan(Seen(0, 0)));
        Assert.Equal(SensorDoubt.None, Fan(Seen(0, 900))); // it stops now and then
        Assert.Equal(SensorDoubt.None, Fan(Seen(0, 0), "CPU Fan")); // a dead one would be the most important line of all
        Assert.Equal(SensorDoubt.None, Fan(Seen(0, 0), "GPU Fan 1", DeviceKind.Gpu)); // cards stop their fans when they are cool
        Assert.Equal(SensorDoubt.Access, Heat(Never(SampleStatus.AccessDenied)));
        Assert.Equal(SensorDoubt.Unsupported, Heat(Never(SampleStatus.NotSupported)));
    }

    [Theory]
    [InlineData("board temp", true)]
    [InlineData("temperature 3", true)]
    [InlineData("temperature 4", false)]
    [InlineData("Temperature #3", true)]
    [InlineData("tuf", true)]
    [InlineData("temperatur", true)]
    [InlineData("fan", false)]
    [InlineData("  ", true)]
    [InlineData("#", true)]
    [InlineData("?", false)]
    public void The_search_knows_both_names_and_any_order(string query, bool found) =>
        Assert.Equal(found, SensorNames.Matches(query, "Board: temperature 3, place unknown", "Temperature #3", "ASUS TUF B550", "temperature"));

    private static SensorsViewModel Page(bool access = true)
    {
        // The sensors of the window have not started; the page shows a made-up PC instead.
        var page = new SensorsViewModel((MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel)));
        page.ShowExample(access);
        return page;
    }
    private static List<string> Seen(SensorsViewModel page) => page.View.Cast<SensorRow>().Select(r => r.Metric.Name).ToList();

    [Fact]
    public void The_list_leaves_out_what_measures_nothing_and_says_so()
    {
        var page = Page();
        var all = Seen(page);
        Assert.DoesNotContain("Temperature #3", all);
        Assert.DoesNotContain("Temperature #5", all);
        Assert.Contains("Temperature #4", all);
        Assert.Equal(["CPU Fan", "Fan #2", "GPU Fan 1"], all.Where(n => n.Contains("Fan")).Order(StringComparer.Ordinal));
        Assert.Contains("2", page.HiddenText);
        Assert.Contains("3", page.HiddenText);
        Assert.False(page.HiddenNeedsAccess);
        page.KindIndex = 3; // power: nothing is hidden there
        Assert.Equal("", page.HiddenText);
        Assert.All(page.View.Cast<SensorRow>(), r => Assert.Equal(MetricKind.Power, r.Metric.Kind));
        page.KindIndex = 0;
        page.ShowHiddenCommand.Execute(null);
        Assert.Contains("Temperature #3", Seen(page));
        Assert.Equal("", page.HiddenText);
    }

    [Fact]
    public void A_missing_sensor_is_explained_where_it_is_looked_for()
    {
        var page = Page(access: false);
        page.Search = "tctl";
        Assert.Empty(Seen(page));
        Assert.True(page.HiddenNeedsAccess);
        Assert.Contains("1", page.HiddenText);
        page.Search = "hot spot";
        Assert.Equal(["GPU Hot Spot"], Seen(page));
        Assert.False(page.HiddenNeedsAccess); // this one needs no rights
    }

    [Fact]
    public void The_distance_to_the_limit_stands_with_the_value()
    {
        var rows = Page().View.Cast<SensorRow>().ToList();
        var cpu = rows.Single(r => r.Metric.Role == MetricRole.CpuTemperature);
        Assert.True(cpu.NearLimit); // 87 of 90
        Assert.Contains("90", cpu.About);
        var card = rows.Single(r => r.Metric.Role == MetricRole.GpuTemperature);
        Assert.False(card.NearLimit); // 66 of 93
        Assert.Contains("27", card.About);
        var other = rows.Single(r => r.Metric.Name == "Temperature #4");
        Assert.Equal((false, other.Device), (other.NearLimit, other.About)); // 82 °C, but of what?
    }
}
