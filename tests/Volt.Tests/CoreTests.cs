using System.Text.RegularExpressions;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Core.Testing;
using static Volt.Tests.TestData;

namespace Volt.Tests;

public class AggregatorTests
{
    [Fact]
    public void Missing_samples_are_skipped_not_counted_as_zero()
    {
        var data = Session([Temp()], Regular(5), [Values(40, null, 60, null, 80)]);
        var stats = Aggregator.Compute(data.Series[0], TimeRange.Whole(data), 1000);
        Assert.Equal(3, stats.OkCount);
        Assert.Equal(40, stats.Min);
        Assert.Equal(60, stats.Avg);
        Assert.Equal(80, stats.Max);
        Assert.Equal(0.6, stats.Coverage, 3);
    }

    [Fact]
    public void Series_without_valid_data_has_no_numbers()
    {
        var data = Session([Temp()], Regular(4), [Repeat(null, 4)]);
        var stats = Aggregator.Compute(data.Series[0], TimeRange.Whole(data), 1000);
        Assert.False(stats.HasData);
        Assert.True(double.IsNaN(stats.Avg) && double.IsNaN(stats.Min) && double.IsNaN(stats.Max));
        Assert.Equal(0, stats.Coverage);
    }

    [Fact]
    public void Range_limits_the_samples()
    {
        var data = Session([Temp()], Regular(10), [Enumerable.Range(0, 10).Select(i => (double?)i).ToArray()]);
        var stats = Aggregator.Compute(data.Series[0], new TimeRange(2000, 5000), 1000);
        Assert.Equal(4, stats.OkCount);
        Assert.Equal(2, stats.Min);
        Assert.Equal(5, stats.Max);
        Assert.Equal(1.0, stats.Coverage, 3);
    }

    [Fact]
    public void Frame_coverage_reflects_missing_frames()
    {
        long[] offsets = [0, 1000, 2000, 8000, 9000];
        Assert.Equal(0.5, Aggregator.FrameCoverage(offsets, new TimeRange(0, 9000), 1000), 3);
        Assert.Equal(1.0, Aggregator.FrameCoverage(Regular(10), new TimeRange(0, 9000), 1000), 3);
    }
}

public class DecimatorTests
{
    [Fact]
    public void Keeps_extremes_of_a_long_series()
    {
        int n = 36_000;
        var t = Regular(n);
        var v = Enumerable.Range(0, n).Select(i => 50 + 10 * Math.Sin(i / 300.0)).ToArray();
        v[12_345] = 250;   // a one-sample spike
        v[23_456] = -40;   // a one-sample dip
        var (xs, ys) = Decimator.MinMax(t, v, 0, t[^1], 400, 3000);

        Assert.True(xs.Length <= 400 * 4 + 8, $"too many points: {xs.Length}");
        Assert.Equal(250, ys.Max());
        Assert.Equal(-40, ys.Min());
        Assert.Contains(12_345_000d, xs);
        Assert.DoesNotContain(ys, double.IsNaN);
        Assert.True(xs.Zip(xs.Skip(1)).All(p => p.First < p.Second), "points must stay ordered by time");
    }

    [Fact]
    public void Breaks_the_line_at_invalid_samples_and_at_long_holes()
    {
        long[] t = [0, 1000, 2000, 3000, 20_000, 21_000];
        double[] v = [1, 2, double.NaN, 4, 5, 6];
        var (_, ys) = Decimator.MinMax(t, v, 0, 21_000, 1000, 3000);
        // 1,2 | break (NaN sample) | 4 | break (17 s hole) | 5,6
        Assert.Equal(2, ys.Count(double.IsNaN));
        Assert.Equal([1, 2, 4, 5, 6], ys.Where(y => !double.IsNaN(y)));
        Assert.True(double.IsNaN(ys[2]));
        Assert.True(double.IsNaN(ys[4]));
    }

    [Fact]
    public void Empty_input_gives_empty_output()
    {
        var (xs, ys) = Decimator.MinMax([], [], 0, 1000, 100, 3000);
        Assert.Empty(xs);
        Assert.Empty(ys);
    }
}

public class SamplerTests
{
    private sealed class FakeSource(string name, params MetricInfo[] metrics) : ISensorSource
    {
        public bool FailOpen, FailPoll;
        public int Polls;
        public double Value = 1;
        public string Name => name;
        public SourceStatus Status => new(name, SourceHealth.Ok);
        public IReadOnlyList<DeviceInfo> Devices { get; } = [Cpu];
        public IReadOnlyList<MetricInfo> Metrics { get; } = metrics;
        public void Open() { if (FailOpen) throw new InvalidOperationException("no hardware"); }
        public void Poll(long tick, ReadingSink sink)
        {
            Polls++;
            if (FailPoll) throw new IOException("bus error");
            for (int i = 0; i < Metrics.Count; i++) sink.Add(i, Value);
        }
        public void Dispose() { }
    }

    [Theory]
    [InlineData(0, 400, 1000, 1000, 0)]      // poll finished early: next tick as planned
    [InlineData(0, 1000, 1000, 2000, 1)]     // poll took exactly one period: that tick is dropped
    [InlineData(0, 3500, 1000, 4000, 3)]     // three ticks missed: no burst of catch-up polls
    [InlineData(5000, 65_250, 1000, 66_000, 60)] // woke up after a minute of sleep
    public void Missed_ticks_are_dropped_not_replayed(long scheduled, long now, long period, long expectedNext, int expectedSkipped)
    {
        long next = TickScheduler.Next(scheduled, now, period, out int skipped);
        Assert.Equal(expectedNext, next);
        Assert.Equal(expectedSkipped, skipped);
        Assert.True(next > now);
    }

    [Fact]
    public void Failing_source_gives_read_errors_and_does_not_affect_others()
    {
        var good = new FakeSource("good", Load());
        var bad = new FakeSource("bad", Temp()) { FailPoll = true };
        using var hub = new SensorHub([good, bad]);
        hub.Open();
        var frame = hub.PollOnce(0, Start);

        Assert.Equal(2, frame.Readings.Length);
        Assert.True(frame.Readings[0].IsOk);
        Assert.Equal(SampleStatus.ReadError, frame.Readings[1].Status);
        Assert.True(double.IsNaN(frame.Readings[1].Value));
    }

    [Fact]
    public void Source_that_fails_to_open_is_reported_and_skipped()
    {
        var bad = new FakeSource("bad", Temp()) { FailOpen = true };
        using var hub = new SensorHub([bad, new FakeSource("good", Load())]);
        hub.Open();
        Assert.Single(hub.Metrics);
        Assert.Equal(SourceHealth.Failed, hub.SourceStatuses[0].Health);
        Assert.Equal(SourceHealth.Ok, hub.SourceStatuses[1].Health);
    }

    [Fact]
    public void Second_source_with_the_same_metric_is_rejected_so_readings_are_never_duplicated()
    {
        using var hub = new SensorHub([new FakeSource("first", Load()), new FakeSource("second", Load())]);
        hub.Open();
        Assert.Single(hub.Metrics);
        Assert.Equal(SourceHealth.Failed, hub.SourceStatuses[1].Health);
        Assert.Equal("source.duplicate", hub.SourceStatuses[1].DetailKey);
    }

    [Fact]
    public void Non_finite_value_is_stored_as_error_not_as_number()
    {
        var source = new FakeSource("s", Load()) { Value = double.NaN };
        using var hub = new SensorHub([source]);
        hub.Open();
        var reading = hub.PollOnce(0, Start).Readings.Single();
        Assert.False(reading.IsOk);
        Assert.Equal(SampleStatus.ReadError, reading.Status);
    }

    [Fact]
    public void A_corrected_time_of_day_is_not_a_gap_but_sleep_is()
    {
        using var hub = new SensorHub([new FakeSource("s", Load())]);
        hub.Open();
        Assert.Equal(1000, hub.PollOnce(1000, Start.AddSeconds(1)).OffsetMs);
        Assert.Equal(2000, hub.PollOnce(2000, Start.AddHours(3)).OffsetMs); // Windows has set the clock
        Assert.Equal(602_000, hub.PollOnce(602_000, Start.AddHours(3).AddMinutes(10)).OffsetMs); // ten minutes of sleep
    }

    [Fact]
    public void The_clock_of_checks_stands_still_when_its_time_does()
    {
        long now = 0;
        var c = new AwakeClock(() => now);
        c.Start(); now += TimeSpan.TicksPerMinute;
        Assert.Equal(TimeSpan.FromMinutes(1), c.Elapsed);
        c.Stop(); now += TimeSpan.TicksPerHour;
        Assert.Equal((TimeSpan.FromMinutes(1), false), (c.Elapsed, c.IsRunning));
        c.Start(); now += TimeSpan.TicksPerMinute;
        Assert.Equal(TimeSpan.FromMinutes(2), c.Elapsed);
        c.Restart();
        Assert.Equal(TimeSpan.Zero, c.Elapsed);
        var real = AwakeClock.StartNew(); Thread.Sleep(200);
        Assert.InRange(real.Elapsed.TotalMilliseconds, 150, 60_000); // a loaded server may take its time
    }

    [Fact]
    public void Windows_accepts_the_request_to_stay_awake()
    {
        using var awake = new KeepAwake("test") { Active = true };
        Assert.True(awake.Active);
        awake.Active = false;
        Assert.False(awake.Active);
    }

    [Fact]
    public void Live_value_becomes_stale_instead_of_repeating_the_last_number()
    {
        var silent = new SilentAfterFirst();
        using var hub = new SensorHub([new FakeSource("s", Load()), silent]);
        hub.Open();
        for (int i = 0; i <= 5; i++) hub.PollOnce(i * 1000, Start.AddSeconds(i));
        var live = hub.Live.Snapshot();
        Assert.Equal(SampleStatus.Ok, live[0].Status);
        Assert.Equal(SampleStatus.Stale, live[1].Status);
        Assert.True(double.IsNaN(live[1].Value));
    }

    private sealed class SilentAfterFirst : ISensorSource
    {
        public string Name => "silent";
        public SourceStatus Status => new(Name, SourceHealth.Ok);
        public IReadOnlyList<DeviceInfo> Devices { get; } = [Cpu];
        public IReadOnlyList<MetricInfo> Metrics { get; } = [Temp()];
        public void Open() { }
        public void Poll(long tick, ReadingSink sink) { if (tick == 0) sink.Add(0, 55); }
        public void Dispose() { }
    }

    [Fact]
    public void Live_window_and_statistics_follow_frames()
    {
        var source = new FakeSource("s", Load());
        using var hub = new SensorHub([source]);
        hub.Open();
        for (int i = 0; i < 400; i++)
        {
            source.Value = i;
            hub.PollOnce(i * 1000L, Start.AddSeconds(i));
        }
        var (t, v) = hub.Live.GetWindow(0);
        Assert.True(t.Length <= 301, $"window holds {t.Length} points");
        Assert.Equal(399_000, t[^1]);
        Assert.True(t[0] >= 399_000 - LiveStore.WindowMs);
        Assert.Equal(399, v[^1]);
        var live = hub.Live.Snapshot()[0];
        Assert.Equal(0, live.Min);
        Assert.Equal(399, live.Max);
        Assert.Equal(400, live.OkCount);
    }

    [Fact]
    public void Trace_source_replays_a_session_without_hardware()
    {
        var trace = DemoData.Create(hot: true, durationSeconds: 120);
        using var hub = new SensorHub([new TraceSource(trace, loop: false)]);
        hub.Open();
        var builder = new SessionBuilder(hub.Devices, hub.Metrics);
        for (int i = 0; i < trace.FrameOffsetsMs.Length; i++)
            builder.AddFrame(hub.PollOnce(trace.FrameOffsetsMs[i], Start.AddMilliseconds(trace.FrameOffsetsMs[i])));
        var replayed = builder.Build(new SessionInfo { PeriodMs = 1000 });

        Assert.Equal(trace.Series.Count, replayed.Series.Count);
        for (int s = 0; s < trace.Series.Count; s++)
        {
            Assert.Equal(trace.Series[s].T, replayed.Series[s].T);
            Assert.Equal(trace.Series[s].V, replayed.Series[s].V);
        }
    }
}

public class ComparerTests
{
    [Fact]
    public void Compares_same_metric_of_same_device_in_its_own_unit()
    {
        var a = DemoData.Create(hot: true);
        var b = DemoData.Create(hot: false);
        var result = SessionComparer.Compare(a, new TimeRange(120_000, 400_000), b, new TimeRange(120_000, 400_000));

        var temp = result.Rows.Single(r => r.Metric.Role == MetricRole.CpuTemperature);
        Assert.Equal("cpu", temp.Metric.DeviceKey);
        Assert.True(temp.Comparable);
        Assert.True(temp.DeltaAvg < -10, $"calm run should be cooler, delta {temp.DeltaAvg}");
        Assert.Equal(temp.B.Max - temp.A.Max, temp.DeltaMax, 6);
        Assert.DoesNotContain(result.Warnings, w => w.Key == "compare.warn.duration");
    }

    [Fact]
    public void Warns_about_duration_gaps_driver_and_conditions()
    {
        var a = DemoData.Create(hot: true);
        var b = DemoData.Create(hot: false);
        b.Info.Snapshot!.Gpus[0].DriverVersion = "9.9.9.9";
        b.Info.Snapshot.Conditions.PowerPlan = "High performance";
        b.Info.Snapshot.Conditions.OnAcPower = false;

        var result = SessionComparer.Compare(a, TimeRange.Whole(a), b, new TimeRange(0, 300_000));
        var keys = result.Warnings.Select(w => w.Key).ToList();
        Assert.Contains("compare.warn.duration", keys);
        Assert.Contains("compare.warn.gaps", keys);      // the hot demo run lost 12 s
        Assert.Contains("compare.warn.driver", keys);
        Assert.Contains("compare.warn.powerplan", keys);
        Assert.Contains("compare.warn.acpower", keys);
        Assert.DoesNotContain("compare.warn.os", keys);
    }

    [Fact]
    public void Metric_missing_in_one_session_is_not_compared()
    {
        var a = Session([Load(), Temp()], Regular(10), [Repeat(50, 10), Repeat(60, 10)]);
        var b = Session([Load()], Regular(10), [Repeat(40, 10)]);
        var result = SessionComparer.Compare(a, TimeRange.Whole(a), b, TimeRange.Whole(b));
        var row = Assert.Single(result.Rows);
        Assert.Equal(MetricRole.CpuLoadTotal, row.Metric.Role);
        Assert.Equal(-10, row.DeltaAvg, 6);
    }

    [Fact]
    public void Metric_without_valid_data_on_one_side_has_no_difference()
    {
        var a = Session([Temp()], Regular(10), [Repeat(60, 10)]);
        var b = Session([Temp()], Regular(10), [Repeat(null, 10)], missingStatus: SampleStatus.AccessDenied);
        var row = Assert.Single(SessionComparer.Compare(a, TimeRange.Whole(a), b, TimeRange.Whole(b)).Rows);
        Assert.False(row.Comparable);
        Assert.True(double.IsNaN(row.DeltaAvg));
    }
}

public partial class LocalizationTests
{
    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Placeholder();

    [Fact]
    public void Russian_and_English_have_the_same_keys()
    {
        var en = Localizer.Load("en");
        var ru = Localizer.Load("ru");
        Assert.Empty(en.Keys.Except(ru.Keys));
        Assert.Empty(ru.Keys.Except(en.Keys));
    }

    [Fact]
    public void Placeholders_match_between_languages()
    {
        var en = Localizer.Load("en");
        var ru = Localizer.Load("ru");
        foreach (var (key, value) in en)
        {
            var a = Placeholder().Matches(value).Select(m => m.Value).Distinct().Order();
            var b = Placeholder().Matches(ru[key]).Select(m => m.Value).Distinct().Order();
            Assert.True(a.SequenceEqual(b), $"placeholders differ for '{key}'");
        }
    }

    [Fact]
    public void No_empty_strings()
    {
        foreach (string lang in Localizer.Languages)
            Assert.All(Localizer.Load(lang), pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), $"{lang}:{pair.Key} is empty"));
    }

    [Fact]
    public void Every_rule_and_status_has_text_in_both_languages()
    {
        foreach (string lang in Localizer.Languages)
        {
            var loc = new Localizer(lang);
            foreach (var rule in Volt.Core.Diagnostics.RuleEngine.DefaultRules)
                foreach (string part in new[] { "name", "title", "next", "limits" })
                    Assert.True(loc.Has($"rule.{rule.Definition.Id}.{part}"), $"{lang}: rule.{rule.Definition.Id}.{part}");
            foreach (var status in Enum.GetValues<SampleStatus>()) Assert.True(loc.Has("status." + status));
            foreach (var status in Enum.GetValues<SessionStatus>()) Assert.True(loc.Has("session.status." + status));
            foreach (var kind in Enum.GetValues<DeviceKind>()) Assert.True(loc.Has("device.kind." + kind));
        }
    }

    [Fact]
    public void Event_text_is_built_from_facts_in_both_languages()
    {
        var data = DemoData.Create(hot: true);
        foreach (string lang in Localizer.Languages)
        {
            var loc = new Localizer(lang);
            foreach (var ev in data.Events)
            {
                string message = EventText.Message(ev, loc, data.DeviceName(ev.DeviceKey));
                Assert.DoesNotContain("{", message);
                Assert.DoesNotContain("?", message);
                Assert.NotEqual("", EventText.Title(ev, loc));
                Assert.NotEqual("", EventText.NextStep(ev, loc));
                Assert.DoesNotContain("{", EventText.Limits(ev, loc));
            }
        }
    }

    [Theory]
    [InlineData("1:30", 90_000)]
    [InlineData("0:05", 5000)]
    [InlineData("1:00:00", 3_600_000)]
    [InlineData("45", 45_000)]
    public void Duration_round_trip(string text, long ms)
    {
        Assert.True(ValueFormatter.TryParseDuration(text, out long parsed));
        Assert.Equal(ms, parsed);
        Assert.True(ValueFormatter.TryParseDuration(ValueFormatter.Duration(ms), out long again));
        Assert.Equal(ms, again);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1:2:3:4")]
    [InlineData("-5")]
    public void Bad_duration_is_rejected(string text) => Assert.False(ValueFormatter.TryParseDuration(text, out _));
}
