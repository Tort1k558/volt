using Volt.Core.Diagnostics;
using Volt.Core.Model;
using static Volt.Tests.TestData;

namespace Volt.Tests;

public class FrozenSensorTests
{
    private static MetricInfo Temp() => new("cpu/temp", "cpu", "Core", MetricKind.Temperature, Units.Celsius, "Test", MetricRole.CpuTemperature);

    private static double?[] Wave(int n) => Enumerable.Range(0, n).Select(i => (double?)(i % 60 < 30 ? 10 : 90)).ToArray();

    [Fact]
    public void Constant_temperature_under_changing_load_is_reported()
    {
        var events = new List<SessionEvent>();
        Assert.True(new FrozenSensorRule().Evaluate(Session([Temp(), Load()], Regular(400), [Repeat(55, 400), Wave(400)]), events));
        var ev = Assert.Single(events);
        Assert.Equal(Severity.Info, ev.Severity);
        Assert.Equal("55", ev.Facts["value"]);
    }

    [Fact]
    public void Constant_temperature_at_steady_idle_or_varying_values_are_fine()
    {
        var events = new List<SessionEvent>();
        new FrozenSensorRule().Evaluate(Session([Temp(), Load()], Regular(400), [Repeat(40, 400), Repeat(3, 400)]), events);
        var varying = Enumerable.Range(0, 400).Select(i => (double?)(50 + i % 3)).ToArray();
        new FrozenSensorRule().Evaluate(Session([Temp(), Load()], Regular(400), [varying, Wave(400)]), events);
        Assert.Empty(events);
    }
}
