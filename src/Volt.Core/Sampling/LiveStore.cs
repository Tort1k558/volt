using Volt.Core.Model;

namespace Volt.Core.Sampling;

/// <summary>Current state of one metric as shown on the sensors screen.</summary>
public readonly record struct LiveValue(
    double Value, SampleStatus Status, bool HasEverReported,
    double Min, double Avg, double Max, long OkCount, DateTime LastOkUtc);

/// <summary>
/// Keeps the last five minutes of every metric plus running statistics. Written by the sampler thread,
/// read by the UI thread; every read returns a copy.
/// </summary>
public sealed class LiveStore
{
    public const int WindowMs = 5 * 60 * 1000;
    private const int Capacity = 300;

    private sealed class Slot
    {
        public readonly long[] T = new long[Capacity];
        public readonly double[] V = new double[Capacity];
        public int Head, Count;
        public double Last = double.NaN;
        public SampleStatus LastStatus = SampleStatus.NotSupported;
        public bool Reported;
        public long LastSeenMs = long.MinValue;
        public DateTime LastOkUtc;
        public double Min = double.NaN, Max = double.NaN, Sum;
        public long OkCount;
        public int IntervalMs;
    }

    private readonly object _lock = new();
    private Slot[] _slots = [];
    private long _lastOffsetMs;
    private int _periodMs = 1000;
    private long _lastAppend;
    /// <summary>Time without sleep in 100 ns steps; replaceable for tests.</summary>
    internal Func<long> Clock { get; set; } = AwakeClock.Now;
    /// <summary>A poll that takes this long hangs.</summary>
    internal const int StalledMs = 5000;

    public long LastOffsetMs { get { lock (_lock) return _lastOffsetMs; } }
    public long FrameCount { get; private set; }

    internal void Configure(IReadOnlyList<MetricInfo> metrics, int periodMs)
    {
        lock (_lock)
        {
            _slots = metrics.Select(m => new Slot { IntervalMs = m.IntervalSeconds * 1000 }).ToArray();
            _periodMs = periodMs;
        }
    }

    internal void Append(Frame frame, int periodMs)
    {
        lock (_lock)
        {
            _periodMs = periodMs;
            _lastOffsetMs = frame.OffsetMs;
            _lastAppend = Clock();
            FrameCount++;
            foreach (var r in frame.Readings)
            {
                if ((uint)r.MetricIndex >= (uint)_slots.Length) continue;
                var s = _slots[r.MetricIndex];
                s.Reported = true;
                s.LastSeenMs = frame.OffsetMs;
                s.LastStatus = r.Status;
                s.Last = r.IsOk ? r.Value : double.NaN;
                if (r.IsOk)
                {
                    s.LastOkUtc = frame.Utc;
                    s.Min = double.IsNaN(s.Min) ? r.Value : Math.Min(s.Min, r.Value);
                    s.Max = double.IsNaN(s.Max) ? r.Value : Math.Max(s.Max, r.Value);
                    s.Sum += r.Value;
                    s.OkCount++;
                }
                s.T[s.Head] = frame.OffsetMs;
                s.V[s.Head] = s.Last;
                s.Head = (s.Head + 1) % Capacity;
                if (s.Count < Capacity) s.Count++;
            }
        }
    }

    public LiveValue[] Snapshot()
    {
        lock (_lock)
        {
            var result = new LiveValue[_slots.Length];
            // When the poll itself hangs no new frame comes, and compared with the last one every value would stay fresh for ever.
            bool stalled = (Clock() - _lastAppend) / 10_000 > Math.Max(StalledMs, 3L * _periodMs);
            for (int i = 0; i < _slots.Length; i++)
            {
                var s = _slots[i];
                var status = s.LastStatus;
                double value = s.Last;
                // No fresh reading for more than three periods: show it as stale instead of repeating the old value.
                long limit = 3L * Math.Max(_periodMs, s.IntervalMs);
                if (s.Reported && status == SampleStatus.Ok && (stalled || _lastOffsetMs - s.LastSeenMs > limit))
                {
                    status = SampleStatus.Stale;
                    value = double.NaN;
                }
                result[i] = new LiveValue(value, status, s.Reported, s.Min,
                    s.OkCount > 0 ? s.Sum / s.OkCount : double.NaN, s.Max, s.OkCount, s.LastOkUtc);
            }
            return result;
        }
    }

    /// <summary>Copies the buffered window of one metric, oldest first. Values are NaN where there was no valid reading.</summary>
    public (long[] T, double[] V) GetWindow(int metricIndex)
    {
        lock (_lock)
        {
            if ((uint)metricIndex >= (uint)_slots.Length) return ([], []);
            var s = _slots[metricIndex];
            long from = _lastOffsetMs - WindowMs;
            var t = new List<long>(s.Count);
            var v = new List<double>(s.Count);
            int start = (s.Head - s.Count + Capacity) % Capacity;
            for (int i = 0; i < s.Count; i++)
            {
                int idx = (start + i) % Capacity;
                if (s.T[idx] < from) continue;
                t.Add(s.T[idx]);
                v.Add(s.V[idx]);
            }
            return (t.ToArray(), v.ToArray());
        }
    }

    public void ResetStatistics()
    {
        lock (_lock)
        {
            foreach (var s in _slots)
            {
                s.Min = s.Max = double.NaN;
                s.Sum = 0;
                s.OkCount = 0;
            }
        }
    }
}
