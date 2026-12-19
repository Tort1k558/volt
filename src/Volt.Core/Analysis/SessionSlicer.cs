using Volt.Core.Model;

namespace Volt.Core.Analysis;

/// <summary>Cuts an interval out of a session; offsets of the result start at zero.</summary>
public static class SessionSlicer
{
    public static SessionData Slice(SessionData data, long fromMs, long toMs, string name)
    {
        int first = Aggregator.LowerBound(data.FrameOffsetsMs, fromMs);
        int last = Aggregator.LowerBound(data.FrameOffsetsMs, toMs + 1) - 1;
        if (last < first) throw new ArgumentException("The interval contains no data.");
        long origin = data.FrameOffsetsMs[first];
        var offsets = data.FrameOffsetsMs[first..(last + 1)].Select(t => t - origin).ToArray();
        var utc = data.FrameUtcMs[first..(last + 1)];
        long end = data.FrameOffsetsMs[last];

        var series = data.Series.Select(s =>
        {
            int a = Aggregator.LowerBound(s.T, origin), b = Aggregator.LowerBound(s.T, end + 1);
            return new Series { Metric = s.Metric, T = s.T[a..b].Select(t => t - origin).ToArray(), V = s.V[a..b], S = s.S[a..b] };
        }).ToList();

        var info = new SessionInfo
        {
            Name = name,
            StartedUtc = DateTimeOffset.FromUnixTimeMilliseconds(utc[0]).UtcDateTime,
            DurationMs = end - origin,
            PeriodMs = data.Info.PeriodMs,
            Note = data.Info.Note,
            Status = SessionStatus.Completed,
            AppVersion = data.Info.AppVersion,
            Snapshot = data.Info.Snapshot,
        };
        var events = data.Events.Where(e => e.EndMs >= origin && e.StartMs <= end)
            .Select(e => new SessionEvent
            {
                Kind = e.Kind, RuleId = e.RuleId, RuleVersion = e.RuleVersion, Severity = e.Severity, DeviceKey = e.DeviceKey, MetricKey = e.MetricKey,
                StartMs = Math.Max(0, e.StartMs - origin), EndMs = Math.Min(end, e.EndMs) - origin, Facts = new Dictionary<string, string>(e.Facts),
            }).ToList();
        return new SessionData { Info = info, Devices = data.Devices, Series = series, FrameOffsetsMs = offsets, FrameUtcMs = utc, Events = events };
    }
}
