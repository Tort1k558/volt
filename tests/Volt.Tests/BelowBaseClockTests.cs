using Volt.Core.Diagnostics;
using Volt.Core.Model;
using static Volt.Tests.TestData;

namespace Volt.Tests;

public class BelowBaseClockTests
{
    private static MetricInfo Freq() => new("cpu/freq", "cpu", "Effective frequency", MetricKind.Frequency, Units.Megahertz, "Test", MetricRole.CpuFrequency);

    private static SessionData Make(double?[] freq, double?[] load, int baseMhz)
    {
        var data = Session([Freq(), Load()], Regular(freq.Length), [freq, load]);
        data.Info.Snapshot = new ConfigSnapshot { Cpu = new CpuInfo { Name = "x", BaseMhz = baseMhz } };
        return data;
    }

    [Fact]
    public void Low_clock_under_load_triggers_once()
    {
        var freq = Repeat(4000, 5).Concat(Repeat(3000, 15)).Concat(Repeat(4000, 5)).ToArray();
        var events = new List<SessionEvent>();
        Assert.True(new BelowBaseClockRule().Evaluate(Make(freq, Repeat(100, 25), 3600), events));
        var ev = Assert.Single(events);
        Assert.Equal("3000", ev.Facts["avg"]);
        Assert.Equal("3600", ev.Facts["base"]);
    }

    [Fact]
    public void Low_clock_at_idle_or_within_margin_does_not_trigger()
    {
        var events = new List<SessionEvent>();
        new BelowBaseClockRule().Evaluate(Make(Repeat(2000, 20), Repeat(10, 20), 3600), events);
        new BelowBaseClockRule().Evaluate(Make(Repeat(3500, 20), Repeat(100, 20), 3600), events);
        Assert.Empty(events);
    }

    [Fact]
    public void Missing_base_clock_means_not_checked() =>
        Assert.False(new BelowBaseClockRule().Evaluate(Make(Repeat(3000, 20), Repeat(100, 20), 0), []));
}
