using Volt.Core.Diagnostics;
using Volt.Core.Model;
using static Volt.Tests.TestData;

namespace Volt.Tests;

public class NewRuleTests
{
    private static MetricInfo Limit() => new("cpu/limit", "cpu", "Performance limit", MetricKind.Load, Units.Percent, "Test", MetricRole.CpuPerformanceLimit);

    [Fact]
    public void Perf_limit_under_load_for_ten_seconds_triggers()
    {
        var limit = Repeat(100, 5).Concat(Repeat(70, 12)).Concat(Repeat(100, 5)).ToArray();
        var load = Repeat(80, 22);
        var data = Session([Limit(), Load()], Regular(22), [limit, load]);
        var events = new List<SessionEvent>();
        Assert.True(new PerfLimitRule().Evaluate(data, events));
        var ev = Assert.Single(events);
        Assert.Equal("70", ev.Facts["minLimit"]);
        Assert.Equal(5000, ev.StartMs);
    }

    [Fact]
    public void Perf_limit_at_idle_is_ignored_and_missing_data_is_not_checked()
    {
        var data = Session([Limit(), Load()], Regular(20), [Repeat(50, 20), Repeat(5, 20)]);
        var events = new List<SessionEvent>();
        Assert.True(new PerfLimitRule().Evaluate(data, events));
        Assert.Empty(events);
        Assert.False(new PerfLimitRule().Evaluate(Session([Load()], Regular(5), [Repeat(80, 5)]), []));
    }

    [Fact]
    public void Perf_limit_run_is_broken_by_a_gap()
    {
        var limit = Repeat(60, 20);
        limit[8] = null;
        var data = Session([Limit(), Load()], Regular(20), [limit, Repeat(90, 20)]);
        var events = new List<SessionEvent>();
        new PerfLimitRule().Evaluate(data, events);
        Assert.Single(events); // 9..19 = 10 s qualifies, 0..7 = 7 s does not
        Assert.Equal(9000, events[0].StartMs);
    }

    [Fact]
    public void High_temperature_reports_only_sustained_values()
    {
        var temp = Repeat(80, 5).Concat(Repeat(97, 11)).Concat(Repeat(80, 3)).Concat(Repeat(99, 4)).ToArray();
        var data = Session([Temp()], Regular(temp.Length), [temp]);
        var events = new List<SessionEvent>();
        Assert.True(new HighTemperatureRule().Evaluate(data, events));
        var ev = Assert.Single(events);
        Assert.Equal("97", ev.Facts["max"]);
        Assert.Equal("95", ev.Facts["threshold"]);
    }

    [Fact]
    public void Default_rules_produce_a_check_for_every_rule()
    {
        var data = Session([Temp(), Load()], Regular(5), [Repeat(50, 5), Repeat(10, 5)]);
        var (_, checks) = RuleEngine.Run(data);
        Assert.Equal(RuleEngine.DefaultRules.Count, checks.Count);
        Assert.Contains(checks, c => c.RuleId == RuleIds.NetworkLoss && c.State == CheckState.NotChecked);
        Assert.Contains(checks, c => c.RuleId == RuleIds.HighTemperature && c.State == CheckState.Passed);
    }
}
