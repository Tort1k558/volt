using Volt.Core.Diagnostics;
using Volt.Core.Model;
using static Volt.Tests.TestData;

namespace Volt.Tests;

public class ImplausibleSensorTests
{
    private static MetricInfo Temp() => new("board/t1", "cpu", "Temperature #3", MetricKind.Temperature, Units.Celsius, "Test", MetricRole.None);

    [Fact]
    public void Out_of_range_temperature_is_reported_with_the_worst_value()
    {
        double?[] t = [40, 41, 255, 42, -60, 43];
        var data = Session([Temp(), Load()], Regular(6), [t, Repeat(50, 6)]);
        var events = new List<SessionEvent>();
        Assert.True(new ImplausibleSensorRule().Evaluate(data, events));
        var ev = Assert.Single(events);
        Assert.Equal("255", ev.Facts["value"]);
        Assert.Equal("2", ev.Facts["count"]);
        Assert.Equal("6", ev.Facts["total"]);
    }

    [Fact]
    public void Normal_values_and_unchecked_kinds_are_fine()
    {
        var data = Session([Temp(), Load()], Regular(5), [Repeat(70, 5), Repeat(100, 5)]);
        var events = new List<SessionEvent>();
        new ImplausibleSensorRule().Evaluate(data, events);
        Assert.Empty(events);
        Assert.Null(ImplausibleSensorRule.Range(MetricKind.Data, Units.Megabyte));
    }
}
