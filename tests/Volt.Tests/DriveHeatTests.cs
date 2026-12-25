using Volt.Core.Diagnostics;
using Volt.Core.Model;
using static Volt.Tests.TestData;

namespace Volt.Tests;

public class DriveHeatTests
{
    private static MetricInfo Sensor(string name, MetricRole role) => new("disk/" + name, "disk", name, MetricKind.Temperature, Units.Celsius, "test", role);

    /// <summary>76 °C is what a drive on a server of GitHub calls hot; Volt called it hot from 70 on.</summary>
    [Theory]
    [InlineData(76, 74, false)]
    [InlineData(76, 77, true)]
    [InlineData(65, 67, true)]
    [InlineData(0, 72, true)] // tells nothing: the usual limit of 70
    [InlineData(0, 68, false)]
    public void Recordings_are_judged_by_the_limit_of_the_drive_itself(double limit, double temperature, bool hot)
    {
        int n = 30;
        var data = Session([Sensor("Composite Temperature", MetricRole.DiskTemperature), Sensor(DriveHeat.LimitSensor, MetricRole.None)], Regular(n),
            [Enumerable.Repeat<double?>(temperature, n).ToArray(), Enumerable.Repeat<double?>(limit, n).ToArray()]);
        var (events, _) = RuleEngine.Run(data, [new HighTemperatureRule()]);
        Assert.Equal(hot, events.Count == 1);
    }

    [Theory]
    [InlineData(76, 76)]
    [InlineData(0, double.NaN)]
    [InlineData(-273, double.NaN)]
    [InlineData(255, double.NaN)]
    public void Nonsense_is_no_limit(double told, double expected) => Assert.Equal(expected, DriveHeat.Limit(told));

    [Theory]
    [InlineData("Warning Temperature", true)]
    [InlineData("Critical Temperature", true)]
    [InlineData("Composite Temperature", false)]
    [InlineData("Temperature #1", false)]
    public void A_limit_is_no_temperature(string name, bool limit) => Assert.Equal(limit, DriveHeat.IsLimit(name));
}
