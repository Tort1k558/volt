using Volt.Core.Model;
using Volt.Core.Sampling;

namespace Volt.Core.Testing;

/// <summary>
/// Replays a recorded or generated session as if it were hardware: tick N returns frame N of the trace.
/// Lets the whole pipeline run on a machine without the original devices.
/// </summary>
public sealed class TraceSource : ISensorSource
{
    private readonly SessionData _trace;
    private readonly bool _loop;
    private readonly int[][] _indexAtFrame;

    public TraceSource(SessionData trace, bool loop = true, string name = "Trace")
    {
        _trace = trace;
        _loop = loop;
        Name = name;
        Devices = trace.Devices;
        Metrics = trace.Series.Select(s => s.Metric).ToList();

        var frameIndex = new Dictionary<long, int>(trace.FrameOffsetsMs.Length);
        for (int i = 0; i < trace.FrameOffsetsMs.Length; i++) frameIndex[trace.FrameOffsetsMs[i]] = i;
        _indexAtFrame = new int[trace.Series.Count][];
        for (int s = 0; s < trace.Series.Count; s++)
        {
            var map = new int[trace.FrameOffsetsMs.Length];
            Array.Fill(map, -1);
            var series = trace.Series[s];
            for (int i = 0; i < series.Count; i++)
                if (frameIndex.TryGetValue(series.T[i], out int f)) map[f] = i;
            _indexAtFrame[s] = map;
        }
    }

    public string Name { get; }
    public SourceStatus Status => new(Name, SourceHealth.Ok, "source.trace");
    public IReadOnlyList<DeviceInfo> Devices { get; }
    public IReadOnlyList<MetricInfo> Metrics { get; }
    public int FrameCount => _trace.FrameOffsetsMs.Length;

    public void Open() { }

    public void Poll(long tick, ReadingSink sink)
    {
        int frames = FrameCount;
        if (frames == 0) return;
        if (!_loop && tick >= frames) return;
        int frame = (int)(tick % frames);
        for (int s = 0; s < _indexAtFrame.Length; s++)
        {
            int i = _indexAtFrame[s][frame];
            if (i < 0) continue;
            var series = _trace.Series[s];
            if (series.S[i] == SampleStatus.Ok) sink.Add(s, series.V[i]);
            else sink.Add(s, series.S[i]);
        }
    }

    public void Dispose() { }
}

/// <summary>Builds <see cref="SessionData"/> from frames. Used by the recorder, importers and tests.</summary>
public sealed class SessionBuilder
{
    private readonly List<MetricInfo> _metrics;
    private readonly List<long>[] _t;
    private readonly List<double>[] _v;
    private readonly List<SampleStatus>[] _s;
    private readonly List<long> _frameOffsets = [];
    private readonly List<long> _frameUtc = [];

    public SessionBuilder(IReadOnlyList<DeviceInfo> devices, IReadOnlyList<MetricInfo> metrics)
    {
        Devices = devices.ToList();
        _metrics = metrics.ToList();
        _t = metrics.Select(_ => new List<long>()).ToArray();
        _v = metrics.Select(_ => new List<double>()).ToArray();
        _s = metrics.Select(_ => new List<SampleStatus>()).ToArray();
    }

    public List<DeviceInfo> Devices { get; }

    public void AddFrame(long offsetMs, DateTime utc) => AddFrame(offsetMs, new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds());

    public void AddFrame(long offsetMs, long utcMs)
    {
        _frameOffsets.Add(offsetMs);
        _frameUtc.Add(utcMs);
    }

    public void AddReading(int metricIndex, long offsetMs, double value, SampleStatus status)
    {
        _t[metricIndex].Add(offsetMs);
        _v[metricIndex].Add(status == SampleStatus.Ok ? value : double.NaN);
        _s[metricIndex].Add(double.IsNaN(value) && status == SampleStatus.Ok ? SampleStatus.ReadError : status);
    }

    public void AddFrame(Frame frame)
    {
        AddFrame(frame.OffsetMs, frame.Utc);
        foreach (var r in frame.Readings)
            if ((uint)r.MetricIndex < (uint)_metrics.Count) AddReading(r.MetricIndex, frame.OffsetMs, r.Value, r.Status);
    }

    public SessionData Build(SessionInfo info)
    {
        if (info.DurationMs == 0 && _frameOffsets.Count > 0) info.DurationMs = _frameOffsets[^1] - _frameOffsets[0];
        return new SessionData
        {
            Info = info,
            Devices = Devices,
            Series = _metrics.Select((m, i) => new Series { Metric = m, T = _t[i].ToArray(), V = _v[i].ToArray(), S = _s[i].ToArray() }).ToList(),
            FrameOffsetsMs = _frameOffsets.ToArray(),
            FrameUtcMs = _frameUtc.ToArray(),
        };
    }
}
