using Volt.Core.Diagnostics;
using Volt.Core.Model;
using static Volt.Tests.TestData;

namespace Volt.Tests;

public class MissingInputsTests
{
    [Fact]
    public void Missing_configuration_is_reported_instead_of_present_metrics()
    {
        var freq = new MetricInfo("cpu/freq", "cpu", "Freq", MetricKind.Frequency, Units.Megahertz, "T", MetricRole.CpuFrequency);
        var data = Session([freq, Load()], Regular(20), [Repeat(3000, 20), Repeat(100, 20)]);
        var (_, checks) = RuleEngine.Run(data, [new BelowBaseClockRule()]);
        Assert.Equal(CheckState.NotChecked, checks[0].State);
        Assert.Equal(["Configuration"], checks[0].Missing);
    }
}
