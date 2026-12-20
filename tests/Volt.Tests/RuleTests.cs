using Volt.Core.Diagnostics;
using Volt.Core.Model;
using static Volt.Tests.TestData;

namespace Volt.Tests;

/// <summary>Every rule is checked on a positive, a negative, a boundary and an incomplete data set.</summary>
public class ThermalThrottleRuleTests
{
    private static (List<SessionEvent> Events, RuleCheck Check) Run(SessionData data)
    {
        var (events, checks) = RuleEngine.Run(data, [new ThermalThrottleRule()]);
        return (events, checks.Single());
    }

    [Fact]
    public void Positive_flag_active_in_consecutive_polls_gives_one_event_with_facts()
    {
        var data = Session([Flag(), Temp()], Regular(8),
            [Values(0, 0, 1, 1, 1, 0, 0, 0), Values(60, 80, 94, 96, 95, 90, 70, 60)]);
        var (events, check) = Run(data);

        var ev = Assert.Single(events);
        Assert.Equal(CheckState.Triggered, check.State);
        Assert.Equal(2000, ev.StartMs);
        Assert.Equal(4000, ev.EndMs);
        Assert.Equal("cpu", ev.DeviceKey);
        Assert.Equal("3", ev.Facts["samples"]);
        Assert.Equal("96", ev.Facts["maxTemperature"]);
    }

    [Fact]
    public void Negative_high_temperature_without_flag_is_not_throttling()
    {
        var data = Session([Flag(), Temp()], Regular(6), [Repeat(0, 6), Repeat(99, 6)]);
        var (events, check) = Run(data);
        Assert.Empty(events);
        Assert.Equal(CheckState.Passed, check.State);
    }

    [Fact]
    public void Boundary_single_active_poll_is_not_enough_and_two_are()
    {
        var one = Session([Flag()], Regular(5), [Values(0, 1, 0, 0, 0)]);
        Assert.Empty(Run(one).Events);

        var two = Session([Flag()], Regular(5), [Values(0, 1, 1, 0, 0)]);
        Assert.Single(Run(two).Events);
    }

    [Fact]
    public void Boundary_missing_poll_between_active_polls_breaks_the_sequence()
    {
        // active, unreadable, active: the two active polls are not consecutive.
        var data = Session([Flag()], Regular(5), [Values(0, 1, null, 1, 0)]);
        Assert.Empty(Run(data).Events);
    }

    [Fact]
    public void Adjacent_runs_are_merged_into_one_event()
    {
        var data = Session([Flag()], Regular(9), [Values(0, 1, 1, 0, 1, 1, 0, 0, 0)]);
        var ev = Assert.Single(Run(data).Events);
        Assert.Equal(1000, ev.StartMs);
        Assert.Equal(5000, ev.EndMs);
    }

    [Fact]
    public void Incomplete_without_flag_metric_is_not_checked_never_healthy()
    {
        var noMetric = Session([Temp()], Regular(4), [Repeat(99, 4)]);
        var (events, check) = Run(noMetric);
        Assert.Empty(events);
        Assert.Equal(CheckState.NotChecked, check.State);
        Assert.Contains(nameof(MetricRole.ThermalThrottleFlag), check.Missing);

        var noAccess = Session([Flag()], Regular(4), [Repeat(null, 4)], missingStatus: SampleStatus.AccessDenied);
        Assert.Equal(CheckState.NotChecked, Run(noAccess).Check.State);
    }
}

public class CommitHighRuleTests
{
    private static (List<SessionEvent> Events, RuleCheck Check) Run(SessionData data)
    {
        var (events, checks) = RuleEngine.Run(data, [new CommitHighRule()]);
        return (events, checks.Single());
    }

    private static SessionData Commit(double?[] used, double?[]? limit = null) =>
        Session([CommitUsed(), CommitLimit()], Regular(used.Length), [used, limit ?? Repeat(10_000, used.Length)]);

    [Fact]
    public void Positive_ninety_five_percent_for_forty_seconds()
    {
        var used = Repeat(5000, 10).Concat(Repeat(9500, 41)).Concat(Repeat(5000, 10)).ToArray();
        var (events, check) = Run(Commit(used));
        var ev = Assert.Single(events);
        Assert.Equal(CheckState.Triggered, check.State);
        Assert.Equal(10_000, ev.StartMs);
        Assert.Equal(50_000, ev.EndMs);
        Assert.Equal("95", ev.Facts["maxPercent"]);
        Assert.Equal("10000", ev.Facts["limit"]);
    }

    [Fact]
    public void Negative_eighty_nine_percent_never_fires()
    {
        var (events, check) = Run(Commit(Repeat(8900, 120)));
        Assert.Empty(events);
        Assert.Equal(CheckState.Passed, check.State);
    }

    [Fact]
    public void Boundary_exactly_ninety_percent_for_exactly_thirty_seconds_fires()
    {
        // 31 samples one second apart span exactly 30 s.
        var used = Repeat(1000, 5).Concat(Repeat(9000, 31)).Concat(Repeat(1000, 5)).ToArray();
        var ev = Assert.Single(Run(Commit(used)).Events);
        Assert.Equal(30_000, ev.DurationMs);
    }

    [Fact]
    public void Boundary_twenty_nine_seconds_does_not_fire()
    {
        var used = Repeat(1000, 5).Concat(Repeat(9900, 30)).Concat(Repeat(1000, 5)).ToArray();
        Assert.Empty(Run(Commit(used)).Events);
    }

    [Fact]
    public void Incomplete_a_gap_in_the_middle_breaks_the_continuous_condition()
    {
        // 20 s high, one unreadable sample, 20 s high: neither part reaches 30 s.
        var used = Repeat(9500, 21).Append(null).Concat(Repeat(9500, 21)).ToArray();
        var (events, check) = Run(Commit(used));
        Assert.Empty(events);
        Assert.Equal(CheckState.Passed, check.State);
    }

    [Fact]
    public void Incomplete_without_limit_is_not_checked()
    {
        var data = Session([CommitUsed()], Regular(60), [Repeat(9900, 60)]);
        var (events, check) = Run(data);
        Assert.Empty(events);
        Assert.Equal(CheckState.NotChecked, check.State);

        var unreadableLimit = Commit(Repeat(9900, 60), Repeat(null, 60));
        Assert.Equal(CheckState.NotChecked, Run(unreadableLimit).Check.State);
    }
}

public class DiskHealthRuleTests
{
    private static (List<SessionEvent> Events, RuleCheck Check) Run(SessionData data)
    {
        var (events, checks) = RuleEngine.Run(data, [new DiskHealthRule()]);
        return (events, checks.Single());
    }

    private static SessionData Health(params double?[] states) =>
        Session([TestData.Health()], Regular(states.Length, 60_000), [states], periodMs: 1000);

    [Fact]
    public void Positive_critical_state_gives_a_critical_event_with_exact_status_and_source()
    {
        var (events, check) = Run(Health(0, 2, 2));
        var ev = Assert.Single(events);
        Assert.Equal(CheckState.Triggered, check.State);
        Assert.Equal(Severity.Critical, ev.Severity);
        Assert.Equal("critical", ev.Facts["status"]);
        Assert.Equal("Test", ev.Facts["source"]);
        Assert.Equal(60_000, ev.StartMs);
    }

    [Fact]
    public void Negative_healthy_disk_passes()
    {
        var (events, check) = Run(Health(0, 0, 0));
        Assert.Empty(events);
        Assert.Equal(CheckState.Passed, check.State);
    }

    [Fact]
    public void Boundary_warning_is_reported_with_lower_severity()
    {
        var ev = Assert.Single(Run(Health(0, 1, 0)).Events);
        Assert.Equal(Severity.Warning, ev.Severity);
        Assert.Equal("warning", ev.Facts["status"]);
    }

    [Fact]
    public void Incomplete_unknown_state_is_not_checked()
    {
        var unknown = Session([TestData.Health()], Regular(3, 60_000), [Repeat(null, 3)], missingStatus: SampleStatus.NotSupported);
        var (events, check) = Run(unknown);
        Assert.Empty(events);
        Assert.Equal(CheckState.NotChecked, check.State);
    }
}

public class DataGapRuleTests
{
    private static (List<SessionEvent> Events, RuleCheck Check) Run(SessionData data)
    {
        var (events, checks) = RuleEngine.Run(data, [new DataGapRule()]);
        return (events, checks.Single());
    }

    [Fact]
    public void Positive_missing_frames_give_one_gap_for_all_sources()
    {
        long[] offsets = [0, 1000, 2000, 12_000, 13_000];
        var data = Session([Load()], offsets, [Repeat(50, 5)]);
        var (events, check) = Run(data);
        var ev = Assert.Single(events);
        Assert.Equal(CheckState.Triggered, check.State);
        Assert.Null(ev.DeviceKey);
        Assert.Equal("all", ev.Facts["scope"]);
        Assert.Equal(2000, ev.StartMs);
        Assert.Equal(12_000, ev.EndMs);
        Assert.Equal("10", ev.Facts["missingSeconds"]);
    }

    [Fact]
    public void Negative_regular_polling_has_no_gaps()
    {
        var (events, check) = Run(Session([Load()], Regular(30), [Repeat(50, 30)]));
        Assert.Empty(events);
        Assert.Equal(CheckState.Passed, check.State);
    }

    [Fact]
    public void Boundary_exactly_three_periods_is_not_a_gap_but_longer_is()
    {
        var exact = Session([Load()], [0, 1000, 4000, 5000], [Repeat(50, 4)]);
        Assert.Empty(Run(exact).Events);

        var longer = Session([Load()], [0, 1000, 4001, 5001], [Repeat(50, 4)]);
        Assert.Single(Run(longer).Events);
    }

    [Fact]
    public void Incomplete_a_metric_that_stops_reporting_gives_a_device_gap()
    {
        var load = Repeat(50, 3).Concat(Repeat(null, 6)).Concat(Repeat(50, 3)).ToArray();
        var data = Session([Load(), Temp()], Regular(12), [load, Repeat(60, 12)]);
        var ev = Assert.Single(Run(data).Events);
        Assert.Equal("cpu", ev.DeviceKey);
        Assert.Equal("device", ev.Facts["scope"]);
        Assert.Equal("1", ev.Facts["metrics"]);
        Assert.Equal(nameof(SampleStatus.ReadError), ev.Facts["status"]);
        Assert.Equal(2000, ev.StartMs);
        Assert.Equal(9000, ev.EndMs);
    }

    [Fact]
    public void Incomplete_a_metric_that_never_worked_is_unavailable_not_a_gap()
    {
        var data = Session([Load(), Temp()], Regular(20), [Repeat(50, 20), Repeat(null, 20)], missingStatus: SampleStatus.AccessDenied);
        Assert.Empty(Run(data).Events);
    }

    [Fact]
    public void Slow_metric_is_judged_by_its_own_interval()
    {
        // Health is refreshed once a minute: a minute between samples is normal, not a gap.
        double?[] health = Enumerable.Range(0, 181).Select(i => i % 60 == 0 ? (double?)0 : Absent).ToArray();
        var data = Session([Load(), TestData.Health()], Regular(181), [Repeat(50, 181), health]);
        Assert.Empty(Run(data).Events);
    }

    [Fact]
    public void Empty_session_is_not_checked()
    {
        var data = Session([Load()], [], [[]]);
        Assert.Equal(CheckState.NotChecked, Run(data).Check.State);
    }
}

public class RuleEngineTests
{
    [Fact]
    public void Rules_are_deterministic_and_versioned()
    {
        var a = Volt.Core.Testing.DemoData.Create(hot: true);
        var b = Volt.Core.Testing.DemoData.Create(hot: true);
        Assert.Equal(a.Events.Select(e => (e.RuleId, e.StartMs, e.EndMs)), b.Events.Select(e => (e.RuleId, e.StartMs, e.EndMs)));
        Assert.All(RuleEngine.DefaultRules, r => Assert.True(r.Definition.Version >= 1 && r.Definition.Id.Length > 0));
        Assert.Equal(RuleEngine.DefaultRules.Count, RuleEngine.DefaultRules.Select(r => r.Definition.Id).Distinct().Count());
    }

    [Fact]
    public void Demo_hot_run_triggers_three_rules_and_calm_run_none()
    {
        var hot = Volt.Core.Testing.DemoData.Create(hot: true);
        Assert.Contains(hot.Events, e => e.RuleId == RuleIds.ThermalThrottle);
        Assert.Contains(hot.Events, e => e.RuleId == RuleIds.CommitHigh);
        Assert.Contains(hot.Events, e => e.RuleId == RuleIds.DataGap);
        Assert.DoesNotContain(hot.Events, e => e.RuleId == RuleIds.DiskHealth);

        var calm = Volt.Core.Testing.DemoData.Create(hot: false);
        Assert.Empty(calm.Events);
        // Demo data has no performance-limit counter, no ping host and no GPU power: those rules are honestly "not checked".
        Assert.All(calm.Checks.Where(c => c.RuleId is not (RuleIds.PerfLimit or RuleIds.NetworkLoss or RuleIds.GpuPowerLimit)), c => Assert.Equal(CheckState.Passed, c.State));
    }
}
