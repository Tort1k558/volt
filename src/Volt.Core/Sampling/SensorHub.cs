using System.Diagnostics;
using Volt.Core.Model;

namespace Volt.Core.Sampling;

/// <summary>Decides when the next poll is due. Missed ticks are dropped, never replayed in a burst.</summary>
public static class TickScheduler
{
    /// <param name="scheduled">The tick that has just been served.</param>
    /// <param name="now">Current monotonic time.</param>
    /// <param name="skipped">How many whole ticks were missed while the poll was running or the PC was asleep.</param>
    public static long Next(long scheduled, long now, long period, out int skipped)
    {
        long next = scheduled + period;
        skipped = 0;
        if (next <= now)
        {
            skipped = (int)Math.Min(int.MaxValue, (now - next) / period + 1);
            next += (long)skipped * period;
        }
        return next;
    }
}

/// <summary>
/// Owns the sensor sources, polls them from one background thread and publishes frames.
/// </summary>
public sealed class SensorHub : IDisposable
{
    private readonly List<ISensorSource> _sources;
    private readonly List<(ISensorSource Source, int BaseIndex)> _open = [];
    private readonly ReadingSink _sink = new();
    private readonly object _pollLock = new();
    private Thread? _thread;
    private CancellationTokenSource? _cts;
    private volatile int _periodMs;
    private long _tick;
    private long _sleepCorrectionMs;
    private long _lastMonoMs = -1;
    private DateTime _lastUtc;

    public SensorHub(IEnumerable<ISensorSource> sources, int periodMs = 1000)
    {
        _sources = sources.ToList();
        _periodMs = NormalizePeriod(periodMs);
    }

    public IReadOnlyList<DeviceInfo> Devices { get; private set; } = [];
    public IReadOnlyList<MetricInfo> Metrics { get; private set; } = [];
    public IReadOnlyList<SourceStatus> SourceStatuses { get; private set; } = [];
    public LiveStore Live { get; } = new();
    public bool IsOpen { get; private set; }
    public bool IsRunning => _thread is { IsAlive: true };

    public int PeriodMs
    {
        get => _periodMs;
        set => _periodMs = NormalizePeriod(value);
    }

    /// <summary>Raised on the sampler thread for every frame.</summary>
    public event Action<Frame>? FrameReady;

    public static int NormalizePeriod(int periodMs) => periodMs switch { <= 1000 => 1000, <= 2000 => 2000, _ => 5000 };

    /// <summary>Opens every source and builds the metric catalogue. A failing source is reported, not fatal.</summary>
    public void Open()
    {
        if (IsOpen) return;
        var devices = new List<DeviceInfo>();
        var deviceKeys = new HashSet<string>(StringComparer.Ordinal);
        var metrics = new List<MetricInfo>();
        var metricKeys = new HashSet<string>(StringComparer.Ordinal);
        var statuses = new List<SourceStatus>();

        foreach (var source in _sources)
        {
            try
            {
                source.Open();
            }
            catch (Exception ex)
            {
                statuses.Add(new SourceStatus(source.Name, SourceHealth.Failed, "source.failed", ex.GetType().Name));
                continue;
            }

            // A metric key must be unique: the same quantity is never taken from two sources.
            if (source.Metrics.Any(m => !metricKeys.Add(m.Key)))
            {
                statuses.Add(new SourceStatus(source.Name, SourceHealth.Failed, "source.duplicate"));
                continue;
            }

            foreach (var d in source.Devices)
                if (deviceKeys.Add(d.Key)) devices.Add(d);
            _open.Add((source, metrics.Count));
            metrics.AddRange(source.Metrics);
            statuses.Add(source.Status);
        }

        Devices = devices;
        Metrics = metrics;
        SourceStatuses = statuses;
        Live.Configure(metrics, _periodMs);
        IsOpen = true;
    }

    /// <summary>Asks slow sources (for example disk health) to read on the next poll, e.g. when a recording starts.</summary>
    public void RefreshSlowSources()
    {
        foreach (var (source, _) in _open)
            if (source is IRefreshableSource refreshable) refreshable.RefreshOnNextPoll();
    }

    public void Start()
    {
        if (!IsOpen) Open();
        if (IsRunning) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _thread = new Thread(() => Run(token)) { IsBackground = true, Name = "Volt.Sampler", Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    public void Stop()
    {
        _cts?.Cancel();
        _thread?.Join(TimeSpan.FromSeconds(5));
        _thread = null;
        _cts?.Dispose();
        _cts = null;
    }

    /// <summary>QueryPerformanceCounter time, in ms, at which the hub's monotonic offset was zero.</summary>
    public double ClockOriginQpcMs { get; private set; }

    private void Run(CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        ClockOriginQpcMs = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
        long scheduled = 0;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var frame = PollOnce(clock.ElapsedMilliseconds, DateTime.UtcNow);
                FrameReady?.Invoke(frame);
            }
            catch (Exception)
            {
                // A broken subscriber or source must not kill the sampler; the missing frame shows up as a gap.
            }

            scheduled = TickScheduler.Next(scheduled, clock.ElapsedMilliseconds, _periodMs, out _);
            long wait = scheduled - clock.ElapsedMilliseconds;
            if (wait > 0 && token.WaitHandle.WaitOne((int)Math.Min(wait, int.MaxValue))) break;
        }
    }

    /// <summary>Takes one frame. Public so that tests and tools can drive the hub without a thread.</summary>
    public Frame PollOnce(long monotonicMs, DateTime utc)
    {
        lock (_pollLock)
        {
            // If wall time advanced much further than the monotonic clock, the PC was suspended and the clock
            // did not count it. Shift offsets so that the pause is visible as a gap instead of being hidden.
            if (_lastMonoMs >= 0)
            {
                long monoDelta = monotonicMs - _lastMonoMs;
                long utcDelta = (long)(utc - _lastUtc).TotalMilliseconds;
                if (utcDelta - monoDelta > 3L * _periodMs) _sleepCorrectionMs += utcDelta - monoDelta;
            }
            _lastMonoMs = monotonicMs;
            _lastUtc = utc;

            long tick = _tick++;
            foreach (var (source, baseIndex) in _open)
            {
                _sink.Begin(baseIndex, source.Metrics.Count);
                int mark = _sink.Mark;
                try
                {
                    source.Poll(tick, _sink);
                }
                catch (Exception)
                {
                    _sink.Rollback(mark);
                    for (int i = 0; i < source.Metrics.Count; i++)
                        if (source.Metrics[i].IntervalSeconds == 0) _sink.Add(i, SampleStatus.ReadError);
                }
            }

            var frame = new Frame { Utc = utc, OffsetMs = monotonicMs + _sleepCorrectionMs, Readings = _sink.ToArrayAndClear() };
            Live.Append(frame, _periodMs);
            return frame;
        }
    }

    public void Dispose()
    {
        Stop();
        foreach (var source in _sources)
        {
            try { source.Dispose(); } catch (Exception) { /* shutting down */ }
        }
    }
}
