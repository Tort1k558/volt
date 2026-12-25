using System.Globalization;
using Volt.Core.Model;

namespace Volt.Core.Diagnostics;

/// <summary>Static description of a rule. Changing behaviour requires bumping <see cref="Version"/>.</summary>
public sealed record RuleDefinition(string Id, int Version, Severity Severity, MetricRole[] Required, long MinDurationMs);

public interface IRule
{
    RuleDefinition Definition { get; }

    /// <summary>Returns false when a required metric is missing, so the rule could not be checked.</summary>
    bool Evaluate(SessionData data, List<SessionEvent> events);
}

public static class RuleIds
{
    public const string ThermalThrottle = "thermal-throttle";
    public const string CommitHigh = "commit-high";
    public const string DiskHealth = "disk-health";
    public const string DataGap = "data-gap";
    public const string Marker = "marker";
    public const string PerfLimit = "cpu-perf-limit";
    public const string HighTemperature = "temp-high";
    public const string NetworkLoss = "network-loss";
    public const string BelowBaseClock = "below-base-clock";
    public const string GpuPowerLimit = "gpu-power-limit";
    public const string ImplausibleSensor = "implausible-sensor";
    public const string FrozenSensor = "frozen-sensor";
}

/// <summary>Deterministic rules only: the same recording always yields the same events.</summary>
public static class RuleEngine
{
    public static IReadOnlyList<IRule> DefaultRules { get; } =
        [new ThermalThrottleRule(), new PerfLimitRule(), new BelowBaseClockRule(), new HighTemperatureRule(), new GpuPowerLimitRule(), new ImplausibleSensorRule(), new FrozenSensorRule(), new CommitHighRule(), new DiskHealthRule(), new NetworkLossRule(), new DataGapRule()];

    /// <summary>
    /// The required roles that really have no valid data; when all of them do, the rule needed something else
    /// (for example the base clock from the configuration), reported as "Configuration".
    /// </summary>
    private static List<string> MissingInputs(SessionData data, RuleDefinition def)
    {
        var missing = def.Required
            .Where(r => data.FindByRole(r) is not { } s || !s.S.Any(x => x == SampleStatus.Ok))
            .Select(r => r.ToString()).ToList();
        return missing.Count > 0 || def.Required.Length == 0 ? missing : ["Configuration"];
    }

    public static (List<SessionEvent> Events, List<RuleCheck> Checks) Run(SessionData data, IEnumerable<IRule>? rules = null)
    {
        var all = new List<SessionEvent>();
        var checks = new List<RuleCheck>();
        foreach (var rule in rules ?? DefaultRules)
        {
            var found = new List<SessionEvent>();
            bool checkedOk = rule.Evaluate(data, found);
            var def = rule.Definition;
            checks.Add(new RuleCheck
            {
                RuleId = def.Id,
                RuleVersion = def.Version,
                State = !checkedOk ? CheckState.NotChecked : found.Count > 0 ? CheckState.Triggered : CheckState.Passed,
                Missing = checkedOk ? [] : MissingInputs(data, def),
            });
            if (checkedOk) all.AddRange(found);
        }
        all.Sort((x, y) => x.StartMs != y.StartMs ? x.StartMs.CompareTo(y.StartMs) : string.CompareOrdinal(x.RuleId, y.RuleId));
        return (all, checks);
    }
}

internal readonly record struct Hit(long Start, long End, int Samples);

internal static class RuleMath
{
    public static string Num(double value, string format = "0.#") => value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>
    /// Finds runs of consecutive samples that satisfy the predicate. A non-valid sample or a hole longer than
    /// <paramref name="maxGapMs"/> ends the run: a continuous condition never survives missing data.
    /// </summary>
    public static List<Hit> Runs(long[] t, Func<int, bool?> active, long maxGapMs)
    {
        var runs = new List<Hit>();
        int count = 0;
        long start = 0, last = 0;
        for (int i = 0; i < t.Length; i++)
        {
            bool? state = active(i);
            bool broken = count > 0 && t[i] - last > maxGapMs;
            if (state != true || broken)
            {
                if (count > 0) runs.Add(new Hit(start, last, count));
                count = 0;
                if (state != true) continue;
            }
            if (count == 0) start = t[i];
            last = t[i];
            count++;
        }
        if (count > 0) runs.Add(new Hit(start, last, count));
        return runs;
    }

    /// <summary>Joins neighbouring spans into one event when they are no further apart than <paramref name="joinMs"/>.</summary>
    public static List<Hit> Merge(List<Hit> spans, long joinMs)
    {
        var merged = new List<Hit>();
        foreach (var s in spans.OrderBy(s => s.Start))
        {
            if (merged.Count > 0 && s.Start - merged[^1].End <= joinMs)
                merged[^1] = new Hit(merged[^1].Start, Math.Max(merged[^1].End, s.End), merged[^1].Samples + s.Samples);
            else
                merged.Add(s);
        }
        return merged;
    }

    public static double MaxIn(Series? series, long from, long to)
    {
        if (series is null) return double.NaN;
        double max = double.NaN;
        for (int i = 0; i < series.Count; i++)
        {
            if (series.T[i] < from || series.T[i] > to || double.IsNaN(series.V[i])) continue;
            if (double.IsNaN(max) || series.V[i] > max) max = series.V[i];
        }
        return max;
    }
}

/// <summary>
/// The device itself reported thermal limiting in two consecutive polls.
/// Temperature alone is never treated as proof of throttling.
/// </summary>
public sealed class ThermalThrottleRule : IRule
{
    public RuleDefinition Definition { get; } =
        new(RuleIds.ThermalThrottle, 1, Severity.Warning, [MetricRole.ThermalThrottleFlag], 0);

    public const int MinConsecutiveSamples = 2;

    public bool Evaluate(SessionData data, List<SessionEvent> events)
    {
        bool anyData = false;
        foreach (var flag in data.Series.Where(s => s.Metric.Role == MetricRole.ThermalThrottleFlag))
        {
            if (!flag.S.Any(s => s == SampleStatus.Ok)) continue;
            anyData = true;
            long maxGap = flag.MaxGapMs(data.Info.PeriodMs);
            var runs = RuleMath.Runs(flag.T, i => flag.S[i] == SampleStatus.Ok ? flag.V[i] >= 0.5 : null, maxGap)
                .Where(r => r.Samples >= MinConsecutiveSamples).ToList();
            foreach (var run in RuleMath.Merge(runs, maxGap))
            {
                var ev = new SessionEvent
                {
                    Kind = EventKind.Rule, RuleId = Definition.Id, RuleVersion = Definition.Version, Severity = Definition.Severity,
                    DeviceKey = flag.Metric.DeviceKey, MetricKey = flag.Metric.Key, StartMs = run.Start, EndMs = run.End,
                };
                ev.Facts["samples"] = run.Samples.ToString(CultureInfo.InvariantCulture);
                ev.Facts["source"] = flag.Metric.Source;
                var temp = data.Series.FirstOrDefault(s => s.Metric.DeviceKey == flag.Metric.DeviceKey &&
                    s.Metric.Role is MetricRole.CpuTemperature or MetricRole.GpuTemperature);
                double maxTemp = RuleMath.MaxIn(temp, run.Start, run.End);
                if (!double.IsNaN(maxTemp)) ev.Facts["maxTemperature"] = RuleMath.Num(maxTemp);
                events.Add(ev);
            }
        }
        return anyData;
    }
}

/// <summary>Commit charge stayed at or above 90 % of the commit limit for at least 30 s without interruption.</summary>
public sealed class CommitHighRule : IRule
{
    /// <summary>A project heuristic, not a Windows constant.</summary>
    public const double Threshold = 0.90;
    public const long MinDuration = 30_000;

    public RuleDefinition Definition { get; } =
        new(RuleIds.CommitHigh, 1, Severity.Warning, [MetricRole.CommitUsed, MetricRole.CommitLimit], MinDuration);

    public bool Evaluate(SessionData data, List<SessionEvent> events)
    {
        var used = data.FindByRole(MetricRole.CommitUsed);
        var limit = data.FindByRole(MetricRole.CommitLimit);
        if (used is null || limit is null) return false;

        var limitAt = new Dictionary<long, double>(limit.Count);
        for (int i = 0; i < limit.Count; i++)
            if (limit.S[i] == SampleStatus.Ok && limit.V[i] > 0) limitAt[limit.T[i]] = limit.V[i];

        var ratio = new double[used.Count];
        bool any = false;
        for (int i = 0; i < used.Count; i++)
        {
            ratio[i] = used.S[i] == SampleStatus.Ok && limitAt.TryGetValue(used.T[i], out double l) ? used.V[i] / l : double.NaN;
            any |= !double.IsNaN(ratio[i]);
        }
        if (!any) return false;

        long maxGap = used.MaxGapMs(data.Info.PeriodMs);
        // Rounding guard: 0.9 computed from megabytes must not miss the threshold by one ulp.
        var runs = RuleMath.Runs(used.T, i => double.IsNaN(ratio[i]) ? null : ratio[i] >= Threshold - 1e-12, maxGap)
            .Where(r => r.End - r.Start >= MinDuration).ToList();
        foreach (var run in RuleMath.Merge(runs, maxGap))
        {
            double maxRatio = 0, maxUsed = 0, limitValue = 0;
            for (int i = 0; i < used.Count; i++)
            {
                if (used.T[i] < run.Start || used.T[i] > run.End || double.IsNaN(ratio[i])) continue;
                if (ratio[i] > maxRatio) { maxRatio = ratio[i]; maxUsed = used.V[i]; limitValue = limitAt[used.T[i]]; }
            }
            var ev = new SessionEvent
            {
                Kind = EventKind.Rule, RuleId = Definition.Id, RuleVersion = Definition.Version, Severity = Definition.Severity,
                DeviceKey = used.Metric.DeviceKey, MetricKey = used.Metric.Key, StartMs = run.Start, EndMs = run.End,
            };
            ev.Facts["maxPercent"] = RuleMath.Num(maxRatio * 100);
            ev.Facts["maxCommit"] = RuleMath.Num(maxUsed, "0");
            ev.Facts["limit"] = RuleMath.Num(limitValue, "0");
            ev.Facts["unit"] = used.Metric.Unit;
            ev.Facts["thresholdPercent"] = RuleMath.Num(Threshold * 100);
            events.Add(ev);
        }
        return true;
    }
}

/// <summary>The storage health source reported a warning or a critical state. No failure date is ever predicted.</summary>
public sealed class DiskHealthRule : IRule
{
    public RuleDefinition Definition { get; } =
        new(RuleIds.DiskHealth, 1, Severity.Critical, [MetricRole.DiskHealth], 0);

    public bool Evaluate(SessionData data, List<SessionEvent> events)
    {
        bool anyData = false;
        foreach (var health in data.Series.Where(s => s.Metric.Role == MetricRole.DiskHealth))
        {
            if (!health.S.Any(s => s == SampleStatus.Ok)) continue;
            anyData = true;
            long maxGap = health.MaxGapMs(data.Info.PeriodMs);
            Add(health, DiskHealthValue.Critical, Severity.Critical, "critical");
            Add(health, DiskHealthValue.Warning, Severity.Warning, "warning");

            void Add(Series s, double level, Severity severity, string status)
            {
                var runs = RuleMath.Runs(s.T, i => s.S[i] == SampleStatus.Ok ? Math.Abs(s.V[i] - level) < 0.5 : null, maxGap);
                foreach (var run in RuleMath.Merge(runs, maxGap))
                {
                    var ev = new SessionEvent
                    {
                        Kind = EventKind.Rule, RuleId = Definition.Id, RuleVersion = Definition.Version, Severity = severity,
                        DeviceKey = s.Metric.DeviceKey, MetricKey = s.Metric.Key, StartMs = run.Start, EndMs = run.End,
                    };
                    ev.Facts["status"] = status;
                    ev.Facts["source"] = s.Metric.Source;
                    events.Add(ev);
                }
            }
        }
        return anyData;
    }
}

/// <summary>No fresh data for more than three polling periods. This says nothing about the device being broken.</summary>
public sealed class DataGapRule : IRule
{
    public const int Periods = 3;

    public RuleDefinition Definition { get; } = new(RuleIds.DataGap, 1, Severity.Warning, [], 0);

    public bool Evaluate(SessionData data, List<SessionEvent> events)
    {
        var frames = data.FrameOffsetsMs;
        if (frames.Length == 0) return false;
        long period = data.Info.PeriodMs;
        long limit = Periods * period;

        // 1. Whole frames are missing: sleep, a hang of the collector, a stalled disk.
        var frameGaps = new List<Hit>();
        for (int i = 1; i < frames.Length; i++)
            if (frames[i] - frames[i - 1] > limit) frameGaps.Add(new Hit(frames[i - 1], frames[i], 0));
        foreach (var gap in frameGaps)
        {
            var ev = NewEvent(null, gap);
            ev.Facts["scope"] = "all";
            events.Add(ev);
        }

        // 2. A metric that worked during the session stopped delivering valid values.
        long end = frames[^1];
        // Frame rate and ping only report while a game presents frames or a host is set: their silence is normal.
        var eventDriven = data.Devices.Where(d => d.Kind is DeviceKind.Frames or DeviceKind.Network).Select(d => d.Key).ToHashSet();
        foreach (var group in data.Series.Where(s => !eventDriven.Contains(s.Metric.DeviceKey)).GroupBy(s => s.Metric.DeviceKey))
        {
            var spans = new List<(Hit Hit, string Metric, SampleStatus Status)>();
            foreach (var s in group)
            {
                long maxGap = s.MaxGapMs((int)period);
                long lastOk = long.MinValue;
                var worst = SampleStatus.Ok;
                bool everOk = false;
                for (int i = 0; i < s.Count; i++)
                {
                    if (s.S[i] != SampleStatus.Ok || double.IsNaN(s.V[i]))
                    {
                        if (worst == SampleStatus.Ok) worst = s.S[i] == SampleStatus.Ok ? SampleStatus.ReadError : s.S[i];
                        continue;
                    }
                    if (everOk && s.T[i] - lastOk > maxGap) spans.Add((new Hit(lastOk, s.T[i], 0), s.Metric.Name, worst));
                    everOk = true;
                    lastOk = s.T[i];
                    worst = SampleStatus.Ok;
                }
                if (everOk && end - lastOk > maxGap) spans.Add((new Hit(lastOk, end, 0), s.Metric.Name, worst));
            }

            // Holes already explained by missing frames are not reported a second time.
            spans.RemoveAll(x => frameGaps.Any(g => x.Hit.Start >= g.Start && x.Hit.End <= g.End));
            if (spans.Count == 0) continue;

            foreach (var merged in RuleMath.Merge(spans.Select(x => x.Hit).ToList(), 0))
            {
                var inside = spans.Where(x => x.Hit.Start >= merged.Start && x.Hit.End <= merged.End).ToList();
                var ev = NewEvent(group.Key, merged);
                ev.Facts["scope"] = "device";
                ev.Facts["metrics"] = inside.Select(x => x.Metric).Distinct().Count().ToString(CultureInfo.InvariantCulture);
                ev.Facts["example"] = string.Join(", ", inside.Select(x => x.Metric).Distinct().Take(3));
                var status = inside.Select(x => x.Status).FirstOrDefault(s => s != SampleStatus.Ok);
                ev.Facts["status"] = status == SampleStatus.Ok ? "Missing" : status.ToString();
                events.Add(ev);
            }
        }
        return true;

        SessionEvent NewEvent(string? deviceKey, Hit span)
        {
            var ev = new SessionEvent
            {
                Kind = EventKind.Rule, RuleId = Definition.Id, RuleVersion = Definition.Version, Severity = Definition.Severity,
                DeviceKey = deviceKey, StartMs = span.Start, EndMs = span.End,
            };
            ev.Facts["missingSeconds"] = RuleMath.Num((span.End - span.Start) / 1000.0, "0");
            return ev;
        }
    }
}

/// <summary>Shared helper: a run of samples of one series where a predicate holds for at least a minimum time.</summary>
internal static class SeriesRuns
{
    public static List<Hit> Find(SessionData data, Series series, Func<double, bool> condition, long minDurationMs)
    {
        long maxGap = series.MaxGapMs(data.Info.PeriodMs);
        var runs = RuleMath.Runs(series.T, i => series.S[i] == SampleStatus.Ok ? condition(series.V[i]) : null, maxGap)
            .Where(r => r.End - r.Start >= minDurationMs).ToList();
        return RuleMath.Merge(runs, maxGap);
    }

    /// <summary>Value of another series at the same poll, or NaN.</summary>
    public static double At(Series? series, long t)
    {
        if (series is null) return double.NaN;
        int i = Array.BinarySearch(series.T, t);
        return i >= 0 && series.S[i] == SampleStatus.Ok ? series.V[i] : double.NaN;
    }
}

/// <summary>
/// Windows reported that the processor was held below its maximum performance ("% Performance Limit" below 90 %)
/// for at least 10 s while total CPU load was at least 50 %. The counter is filled by Windows from the firmware's
/// performance limit reasons (power, thermal, platform); the rule reports the limit, not its cause.
/// </summary>
public sealed class PerfLimitRule : IRule
{
    public const double LimitBelow = 90, MinLoad = 50;
    public const long MinDuration = 10_000;

    public RuleDefinition Definition { get; } =
        new(RuleIds.PerfLimit, 1, Severity.Warning, [MetricRole.CpuPerformanceLimit, MetricRole.CpuLoadTotal], MinDuration);

    public bool Evaluate(SessionData data, List<SessionEvent> events)
    {
        var limit = data.FindByRole(MetricRole.CpuPerformanceLimit);
        var load = data.FindByRole(MetricRole.CpuLoadTotal);
        if (limit is null || load is null || !limit.S.Any(s => s == SampleStatus.Ok)) return false;
        long maxGap = limit.MaxGapMs(data.Info.PeriodMs);
        var runs = RuleMath.Runs(limit.T, i =>
        {
            if (limit.S[i] != SampleStatus.Ok) return null;
            double l = SeriesRuns.At(load, limit.T[i]);
            if (double.IsNaN(l)) return null;
            return limit.V[i] < LimitBelow && l >= MinLoad;
        }, maxGap).Where(r => r.End - r.Start >= MinDuration).ToList();
        foreach (var run in RuleMath.Merge(runs, maxGap))
        {
            double min = double.NaN;
            for (int i = 0; i < limit.Count; i++)
                if (limit.T[i] >= run.Start && limit.T[i] <= run.End && limit.S[i] == SampleStatus.Ok && (double.IsNaN(min) || limit.V[i] < min)) min = limit.V[i];
            var ev = new SessionEvent
            {
                Kind = EventKind.Rule, RuleId = Definition.Id, RuleVersion = Definition.Version, Severity = Definition.Severity,
                DeviceKey = limit.Metric.DeviceKey, MetricKey = limit.Metric.Key, StartMs = run.Start, EndMs = run.End,
            };
            ev.Facts["minLimit"] = RuleMath.Num(min, "0");
            ev.Facts["seconds"] = RuleMath.Num((run.End - run.Start) / 1000.0, "0");
            events.Add(ev);
        }
        return true;
    }
}

/// <summary>
/// A temperature stayed at or above a high level for at least 10 s: CPU 95 °C, GPU hot spot 105 °C, GPU edge 90 °C,
/// drive 70 °C unless it tells its own limit. These are project thresholds near typical vendor limits. The rule states the temperature only and
/// never claims that throttling happened.
/// </summary>
public sealed class HighTemperatureRule : IRule
{
    public const long MinDuration = 10_000;

    public static double ThresholdFor(MetricRole role) => role switch
    {
        MetricRole.CpuTemperature => 95, MetricRole.GpuHotspot => 105, MetricRole.GpuTemperature => 90, MetricRole.DiskTemperature => 70, _ => double.NaN,
    };

    public RuleDefinition Definition { get; } = new(RuleIds.HighTemperature, 1, Severity.Warning, [MetricRole.CpuTemperature], MinDuration);

    public bool Evaluate(SessionData data, List<SessionEvent> events)
    {
        var temps = data.Series.Where(s => !double.IsNaN(ThresholdFor(s.Metric.Role)) && s.S.Any(x => x == SampleStatus.Ok)).ToList();
        if (temps.Count == 0) return false;
        foreach (var s in temps)
        {
            double threshold = ThresholdFor(s.Metric.Role);
            if (s.Metric.Role == MetricRole.DiskTemperature && data.Series.FirstOrDefault(x => x.Metric.DeviceKey == s.Metric.DeviceKey && x.Metric.Name == DriveHeat.LimitSensor) is { } own)
                for (int i = 0; i < own.Count; i++) if (own.S[i] == SampleStatus.Ok && DriveHeat.Limit(own.V[i]) is var told && !double.IsNaN(told)) { threshold = told; break; }
            foreach (var run in SeriesRuns.Find(data, s, v => v >= threshold, MinDuration))
            {
                var ev = new SessionEvent
                {
                    Kind = EventKind.Rule, RuleId = Definition.Id, RuleVersion = Definition.Version, Severity = Definition.Severity,
                    DeviceKey = s.Metric.DeviceKey, MetricKey = s.Metric.Key, StartMs = run.Start, EndMs = run.End,
                };
                ev.Facts["sensor"] = s.Metric.Name;
                ev.Facts["max"] = RuleMath.Num(RuleMath.MaxIn(s, run.Start, run.End), "0");
                ev.Facts["threshold"] = RuleMath.Num(threshold, "0");
                ev.Facts["seconds"] = RuleMath.Num((run.End - run.Start) / 1000.0, "0");
                events.Add(ev);
            }
        }
        return true;
    }
}

/// <summary>Packet loss to the ping host (last 30 probes) stayed at or above 5 % for at least 10 s.</summary>
public sealed class NetworkLossRule : IRule
{
    public const double Threshold = 5;
    public const long MinDuration = 10_000;

    public RuleDefinition Definition { get; } = new(RuleIds.NetworkLoss, 1, Severity.Warning, [MetricRole.PacketLoss], MinDuration);

    public bool Evaluate(SessionData data, List<SessionEvent> events)
    {
        var loss = data.FindByRole(MetricRole.PacketLoss);
        if (loss is null || !loss.S.Any(s => s == SampleStatus.Ok)) return false;
        var ping = data.FindByRole(MetricRole.PingMs);
        foreach (var run in SeriesRuns.Find(data, loss, v => v >= Threshold, MinDuration))
        {
            var ev = new SessionEvent
            {
                Kind = EventKind.Rule, RuleId = Definition.Id, RuleVersion = Definition.Version, Severity = Definition.Severity,
                DeviceKey = loss.Metric.DeviceKey, MetricKey = loss.Metric.Key, StartMs = run.Start, EndMs = run.End,
            };
            ev.Facts["maxLoss"] = RuleMath.Num(RuleMath.MaxIn(loss, run.Start, run.End), "0");
            double maxPing = RuleMath.MaxIn(ping, run.Start, run.End);
            ev.Facts["maxPing"] = double.IsNaN(maxPing) ? "?" : RuleMath.Num(maxPing, "0");
            events.Add(ev);
        }
        return true;
    }
}
﻿
/// <summary>
/// The average effective CPU clock stayed more than 5 % below the processor's rated base clock for at least 10 s while
/// total load was at least 80 %. Under load a CPU runs at or above its base clock unless it is held back by
/// temperature, a power or current limit, a power-saving plan or firmware. Needs the base clock from the configuration.
/// </summary>
public sealed class BelowBaseClockRule : IRule
{
    public const double MinLoad = 80, Margin = 0.95;
    public const long MinDuration = 10_000;

    public RuleDefinition Definition { get; } =
        new(RuleIds.BelowBaseClock, 1, Severity.Warning, [MetricRole.CpuFrequency, MetricRole.CpuLoadTotal], MinDuration);

    public bool Evaluate(SessionData data, List<SessionEvent> events)
    {
        int baseMhz = data.Info.Snapshot?.Cpu.BaseMhz ?? 0;
        var freq = data.FindByRole(MetricRole.CpuFrequency);
        var load = data.FindByRole(MetricRole.CpuLoadTotal);
        if (baseMhz <= 0 || freq is null || load is null || !freq.S.Any(s => s == SampleStatus.Ok)) return false;
        double limit = baseMhz * Margin;
        long maxGap = freq.MaxGapMs(data.Info.PeriodMs);
        var runs = RuleMath.Runs(freq.T, i =>
        {
            if (freq.S[i] != SampleStatus.Ok) return null;
            double l = SeriesRuns.At(load, freq.T[i]);
            if (double.IsNaN(l)) return null;
            return l >= MinLoad && freq.V[i] < limit;
        }, maxGap).Where(r => r.End - r.Start >= MinDuration).ToList();
        foreach (var run in RuleMath.Merge(runs, maxGap))
        {
            double min = double.NaN, sum = 0;
            int n = 0;
            for (int i = 0; i < freq.Count; i++)
            {
                if (freq.T[i] < run.Start || freq.T[i] > run.End || freq.S[i] != SampleStatus.Ok) continue;
                min = double.IsNaN(min) ? freq.V[i] : Math.Min(min, freq.V[i]);
                sum += freq.V[i];
                n++;
            }
            var ev = new SessionEvent
            {
                Kind = EventKind.Rule, RuleId = Definition.Id, RuleVersion = Definition.Version, Severity = Definition.Severity,
                DeviceKey = freq.Metric.DeviceKey, MetricKey = freq.Metric.Key, StartMs = run.Start, EndMs = run.End,
            };
            ev.Facts["base"] = RuleMath.Num(baseMhz, "0");
            ev.Facts["avg"] = RuleMath.Num(n > 0 ? sum / n : double.NaN, "0");
            ev.Facts["min"] = RuleMath.Num(min, "0");
            ev.Facts["seconds"] = RuleMath.Num((run.End - run.Start) / 1000.0, "0");
            events.Add(ev);
        }
        return true;
    }
}

/// <summary>
/// The graphics card ran at its power ceiling: load at least 90 %, board power within 3 % of the highest value in the
/// session and the core clock at least 10 % below the highest clock in the session, for at least 10 s. This is normal
/// behaviour of modern GPUs under heavy load; it explains lower clocks, it is not a fault.
/// </summary>
public sealed class GpuPowerLimitRule : IRule
{
    public const double MinLoad = 90, PowerShare = 0.97, ClockShare = 0.90;
    public const long MinDuration = 10_000;

    public RuleDefinition Definition { get; } =
        new(RuleIds.GpuPowerLimit, 1, Severity.Info, [MetricRole.GpuPower, MetricRole.GpuLoad, MetricRole.GpuFrequency], MinDuration);

    private static double Max(Series s)
    {
        double max = double.NaN;
        for (int i = 0; i < s.Count; i++) if (s.S[i] == SampleStatus.Ok && (double.IsNaN(max) || s.V[i] > max)) max = s.V[i];
        return max;
    }

    public bool Evaluate(SessionData data, List<SessionEvent> events)
    {
        var power = data.FindByRole(MetricRole.GpuPower);
        var load = data.FindByRole(MetricRole.GpuLoad);
        var clock = data.FindByRole(MetricRole.GpuFrequency);
        if (power is null || load is null || clock is null) return false;
        double maxPower = Max(power), maxClock = Max(clock);
        if (double.IsNaN(maxPower) || double.IsNaN(maxClock) || maxPower <= 0 || maxClock <= 0) return false;
        long maxGap = power.MaxGapMs(data.Info.PeriodMs);
        var runs = RuleMath.Runs(power.T, i =>
        {
            if (power.S[i] != SampleStatus.Ok) return null;
            double l = SeriesRuns.At(load, power.T[i]), c = SeriesRuns.At(clock, power.T[i]);
            if (double.IsNaN(l) || double.IsNaN(c)) return null;
            return l >= MinLoad && power.V[i] >= maxPower * PowerShare && c <= maxClock * ClockShare;
        }, maxGap).Where(r => r.End - r.Start >= MinDuration).ToList();
        foreach (var run in RuleMath.Merge(runs, maxGap))
        {
            var ev = new SessionEvent
            {
                Kind = EventKind.Rule, RuleId = Definition.Id, RuleVersion = Definition.Version, Severity = Definition.Severity,
                DeviceKey = power.Metric.DeviceKey, MetricKey = power.Metric.Key, StartMs = run.Start, EndMs = run.End,
            };
            ev.Facts["power"] = RuleMath.Num(maxPower, "0");
            double sum = 0; int n = 0;
            for (int i = 0; i < clock.Count; i++)
                if (clock.T[i] >= run.Start && clock.T[i] <= run.End && clock.S[i] == SampleStatus.Ok) { sum += clock.V[i]; n++; }
            ev.Facts["clock"] = RuleMath.Num(n > 0 ? sum / n : double.NaN, "0");
            ev.Facts["maxClock"] = RuleMath.Num(maxClock, "0");
            ev.Facts["seconds"] = RuleMath.Num((run.End - run.Start) / 1000.0, "0");
            events.Add(ev);
        }
        return true;
    }
}

/// <summary>
/// A sensor reported values outside what the physical quantity can be on a working PC (for example 255 °C, -40 °C or
/// 60 000 RPM). Such readings come from misread or disconnected sensors; other rules may be wrong for this metric.
/// </summary>
public sealed class ImplausibleSensorRule : IRule
{
    public RuleDefinition Definition { get; } = new(RuleIds.ImplausibleSensor, 1, Severity.Warning, [], 0);

    /// <summary>Plausible range per kind and unit; null when the kind is not checked.</summary>
    public static (double Min, double Max)? Range(MetricKind kind, string unit) => kind switch
    {
        MetricKind.Temperature => (-10, 125),
        MetricKind.FanSpeed => (0, 12_000),
        MetricKind.Load when unit == Units.Percent => (0, 100.5),
        MetricKind.Voltage => (0, 15),
        MetricKind.Frequency when unit == Units.Megahertz => (0, 10_000),
        MetricKind.Power when unit == Units.Watt => (0, 1_500),
        _ => null,
    };

    public bool Evaluate(SessionData data, List<SessionEvent> events)
    {
        foreach (var s in data.Series)
        {
            if (Range(s.Metric.Kind, s.Metric.Unit) is not { } range) continue;
            int bad = 0, total = 0;
            double worst = double.NaN;
            long first = -1, last = -1;
            for (int i = 0; i < s.Count; i++)
            {
                if (s.S[i] != SampleStatus.Ok || double.IsNaN(s.V[i])) continue;
                total++;
                double v = s.V[i];
                if (v >= range.Min && v <= range.Max) continue;
                bad++;
                if (first < 0) first = s.T[i];
                last = s.T[i];
                double distance = v > range.Max ? v - range.Max : range.Min - v;
                double worstDistance = double.IsNaN(worst) ? -1 : worst > range.Max ? worst - range.Max : range.Min - worst;
                if (distance > worstDistance) worst = v;
            }
            if (bad == 0) continue;
            var ev = new SessionEvent
            {
                Kind = EventKind.Rule, RuleId = Definition.Id, RuleVersion = Definition.Version, Severity = Definition.Severity,
                DeviceKey = s.Metric.DeviceKey, MetricKey = s.Metric.Key, StartMs = first, EndMs = last,
            };
            ev.Facts["metric"] = s.Metric.Name;
            ev.Facts["value"] = RuleMath.Num(worst, "0.#");
            ev.Facts["unit"] = s.Metric.Unit;
            ev.Facts["count"] = bad.ToString(CultureInfo.InvariantCulture);
            ev.Facts["total"] = total.ToString(CultureInfo.InvariantCulture);
            ev.Facts["min"] = RuleMath.Num(range.Min, "0.#");
            ev.Facts["max"] = RuleMath.Num(range.Max, "0.#");
            events.Add(ev);
        }
        return true;
    }
}

/// <summary>
/// A temperature, clock or power metric kept exactly the same value for at least five minutes while CPU load moved by
/// 30 points or more. Real sensors fluctuate under changing load; an unchanged value usually means a stale or cached
/// reading. Information only: the metric may still be right.
/// </summary>
public sealed class FrozenSensorRule : IRule
{
    public const long MinDuration = 300_000;
    public const double MinLoadSwing = 30;

    public RuleDefinition Definition { get; } = new(RuleIds.FrozenSensor, 1, Severity.Info, [MetricRole.CpuLoadTotal], MinDuration);

    public bool Evaluate(SessionData data, List<SessionEvent> events)
    {
        var cpuLoad = data.FindByRole(MetricRole.CpuLoadTotal);
        if (cpuLoad is null || !cpuLoad.S.Any(s => s == SampleStatus.Ok)) return false;
        var gpuDevices = data.Devices.Where(d => d.Kind == DeviceKind.Gpu).Select(d => d.Key).ToHashSet();
        // Only processors and graphics cards: their sensors follow load directly. Disks, boards and thresholds do not.
        var checkedDevices = data.Devices.Where(d => d.Kind is DeviceKind.Cpu or DeviceKind.Gpu).Select(d => d.Key).ToHashSet();
        foreach (var s in data.Series)
        {
            if (s.Metric.Kind is not (MetricKind.Temperature or MetricKind.Frequency or MetricKind.Power)) continue;
            if (!checkedDevices.Contains(s.Metric.DeviceKey) || IsThreshold(s.Metric.Name)) continue;
            // A graphics card is compared with its own load; an idle GPU legitimately sits at a fixed clock or power.
            var load = gpuDevices.Contains(s.Metric.DeviceKey)
                ? data.Series.FirstOrDefault(x => x.Metric.DeviceKey == s.Metric.DeviceKey && x.Metric.Role == MetricRole.GpuLoad)
                : cpuLoad;
            if (load is null) continue;
            int start = -1;
            for (int i = 0; i <= s.Count; i++)
            {
                bool same = i < s.Count && s.S[i] == SampleStatus.Ok && start >= 0 && s.V[i] == s.V[start];
                if (same) continue;
                if (start >= 0 && i - 1 > start)
                {
                    long from = s.T[start], to = s.T[i - 1];
                    if (to - from >= MinDuration && s.V[start] != 0 && LoadSwing(load, from, to) >= MinLoadSwing)
                    {
                        var ev = new SessionEvent
                        {
                            Kind = EventKind.Rule, RuleId = Definition.Id, RuleVersion = Definition.Version, Severity = Definition.Severity,
                            DeviceKey = s.Metric.DeviceKey, MetricKey = s.Metric.Key, StartMs = from, EndMs = to,
                        };
                        ev.Facts["metric"] = s.Metric.Name;
                        ev.Facts["value"] = RuleMath.Num(s.V[start], "0.##");
                        ev.Facts["unit"] = s.Metric.Unit;
                        ev.Facts["minutes"] = RuleMath.Num((to - from) / 60_000.0, "0");
                        events.Add(ev);
                    }
                }
                start = i < s.Count && s.S[i] == SampleStatus.Ok && !double.IsNaN(s.V[i]) ? i : -1;
            }
        }
        return true;
    }

    /// <summary>Limits such as "Warning Temperature", "Critical", "Max" or "TjMax" are constants by definition.</summary>
    internal static bool IsThreshold(string name) =>
        new[] { "warning", "critical", "limit", "max", "tjmax", "target" }.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static double LoadSwing(Series load, long from, long to)
    {
        double min = double.MaxValue, max = double.MinValue;
        for (int i = 0; i < load.Count; i++)
        {
            if (load.T[i] < from || load.T[i] > to || load.S[i] != SampleStatus.Ok) continue;
            min = Math.Min(min, load.V[i]);
            max = Math.Max(max, load.V[i]);
        }
        return max >= min ? max - min : 0;
    }
}
