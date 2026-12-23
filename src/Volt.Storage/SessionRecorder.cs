using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Volt.Core.Diagnostics;
using Volt.Core.Model;

namespace Volt.Storage;

/// <summary>
/// Writes frames of one session to the database in batches. Frames arrive from the sampler thread and are
/// queued; a dedicated writer thread flushes at least every <see cref="FlushIntervalMs"/>, so the sampler never
/// waits for the disk.
/// </summary>
public sealed class SessionRecorder : IDisposable
{
    /// <summary>The acceptance requirement is a batch at least every 5 s; 2 s leaves a margin.</summary>
    public const int FlushIntervalMs = 2000;
    public const long MinFreeBytes = 200L * 1024 * 1024;

    private readonly VoltDatabase _db;
    private readonly Func<long> _freeBytes;
    private readonly ConcurrentQueue<Frame> _queue = new();
    private readonly ConcurrentQueue<VoltDatabase.PresentRow> _presents = new();
    private readonly ConcurrentQueue<Volt.Core.Analysis.ActivitySample> _activity = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _stateLock = new();
    private Thread? _writer;
    private volatile bool _recording;
    private volatile bool _stopRequested;
    private long _sessionId;
    private long _offsetBase = -1;
    private long _lastOffset;
    private int _nextSeq;
    private SessionStatus _result = SessionStatus.Completed;

    /// <param name="freeBytes">Free space on the volume with the database; replaceable for tests.</param>
    public SessionRecorder(VoltDatabase db, Func<long>? freeBytes = null)
    {
        _db = db;
        _freeBytes = freeBytes ?? (() => FreeSpace(db.FilePath));
    }

    public bool IsRecording => _recording;
    public long SessionId => _sessionId;
    /// <summary>Start of the recording on the sampler's monotonic axis.</summary>
    public long OffsetBaseMs => Math.Max(0, _offsetBase);
    public DateTime StartedUtc { get; private set; }
    /// <summary>Monotonic length of the recording so far.</summary>
    public long ElapsedMs => _offsetBase < 0 ? 0 : Interlocked.Read(ref _lastOffset) - _offsetBase;

    /// <summary>Raised on the writer thread when recording stops by itself: a full disk or a write error.</summary>
    public event Action<SessionStatus>? AutoStopped;

    public static long FreeSpace(string path)
    {
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            return root is null ? long.MaxValue : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception)
        {
            return long.MaxValue;
        }
    }

    public long Start(SessionInfo info, IReadOnlyList<DeviceInfo> devices, IReadOnlyList<MetricInfo> metrics, string kind = VoltDatabase.KindManual)
    {
        lock (_stateLock)
        {
            if (_recording) throw new InvalidOperationException("A session is already being recorded.");
            if (_freeBytes() < MinFreeBytes) throw new IOException("Not enough free disk space to start recording.");

            info.Status = SessionStatus.Recording;
            info.DurationMs = 0;
            StartedUtc = info.StartedUtc;
            _sessionId = _db.CreateSession(info, devices, metrics, kind);
            _offsetBase = -1;
            _lastOffset = 0;
            _nextSeq = 0;
            _result = SessionStatus.Completed;
            _stopRequested = false;
            while (_queue.TryDequeue(out _)) { }
            _presents.Clear();
            _activity.Clear();
            _recording = true;
            _writer = new Thread(WriterLoop) { IsBackground = true, Name = "Volt.Recorder" };
            _writer.Start();
            return _sessionId;
        }
    }

    /// <summary>Accepts a frame from the sampler thread. Cheap: only queues.</summary>
    public void OnFrame(Frame frame)
    {
        if (!_recording) return;
        if (_offsetBase < 0) _offsetBase = frame.OffsetMs;
        Interlocked.Exchange(ref _lastOffset, frame.OffsetMs);
        _queue.Enqueue(frame);
    }

    /// <summary>Keeps only the last <paramref name="windowMs"/> of a rolling recording.</summary>
    public void TrimTo(long windowMs)
    {
        if (!_recording) return;
        long keepFrom = ElapsedMs - windowMs;
        if (keepFrom <= 0) return;
        try { _db.TrimBefore(_sessionId, keepFrom); }
        catch (SqliteException) { /* retried on the next call */ }
    }

    /// <summary>Queues a presented frame; <paramref name="offsetMs"/> is on the sampler's monotonic axis.</summary>
    public void OnPresentFrame(double offsetMs, double frameMs, double gpuMs, double latencyMs, double cpuMs = double.NaN)
    {
        if (!_recording || _offsetBase < 0) return;
        double relative = offsetMs - _offsetBase;
        if (relative < 0) return;
        _presents.Enqueue(new VoltDatabase.PresentRow(relative, frameMs, gpuMs, latencyMs, cpuMs));
    }

    /// <summary>Queues an activity sample whose offset is on the sampler's monotonic axis.</summary>
    public void OnActivity(Volt.Core.Analysis.ActivitySample sample)
    {
        if (!_recording || _offsetBase < 0 || sample.OffsetMs < _offsetBase) return;
        _activity.Enqueue(sample with { OffsetMs = sample.OffsetMs - _offsetBase });
    }

    public void AddMarker(string label = "") => AddMarker(label, ElapsedMs, ElapsedMs, true);

    /// <summary>Marks a span; the offsets are on the sampler's monotonic axis.</summary>
    public void AddMarker(string label, double fromMs, double toMs)
    {
        if (_offsetBase < 0) return;
        AddMarker(label, (long)Math.Max(0, fromMs - _offsetBase), (long)Math.Max(0, toMs - _offsetBase), true);
    }

    private void AddMarker(string label, long start, long end, bool _)
    {
        if (!_recording) return;
        var marker = new SessionEvent { Kind = EventKind.Marker, RuleId = RuleIds.Marker, Severity = Severity.Info, StartMs = start, EndMs = end };
        if (!string.IsNullOrWhiteSpace(label)) marker.Facts["label"] = label.Trim();
        try { _db.AddEvent(_sessionId, marker); }
        catch (SqliteException) { /* the writer thread will report a failing disk */ }
    }

    private void WriterLoop()
    {
        while (!_stopRequested)
        {
            _wake.WaitOne(FlushIntervalMs);
            if (!Flush()) break;
        }
        Flush();
    }

    /// <summary>Writes everything queued so far. Returns false when recording had to stop.</summary>
    private bool Flush()
    {
        if (!_recording && _queue.IsEmpty) return false;
        var batch = new List<Frame>();
        while (_queue.TryDequeue(out var frame)) batch.Add(frame);
        var presents = new List<VoltDatabase.PresentRow>();
        while (_presents.TryDequeue(out var p)) presents.Add(p);
        if (presents.Count > 0)
        {
            try { _db.AppendPresentFrames(_sessionId, presents); }
            catch (SqliteException) { /* frame times are an addition; sensor data has priority */ }
        }
        var activity = new List<Volt.Core.Analysis.ActivitySample>();
        while (_activity.TryDequeue(out var a)) activity.Add(a);
        try { _db.AppendActivity(_sessionId, activity); }
        catch (SqliteException) { /* an addition as well */ }
        if (batch.Count == 0) return true;

        try
        {
            if (_freeBytes() < MinFreeBytes)
            {
                // Earlier sessions are never deleted to make room: the current one just stops.
                AutoStop(SessionStatus.StoppedLowDisk);
                return false;
            }
            _db.AppendFrames(_sessionId, _nextSeq, batch, _offsetBase);
            _nextSeq += batch.Count;
            return true;
        }
        catch (SqliteException ex)
        {
            AutoStop(ex.SqliteErrorCode == 13 ? SessionStatus.StoppedLowDisk : SessionStatus.StoppedError);
            return false;
        }
        catch (IOException)
        {
            AutoStop(SessionStatus.StoppedError);
            return false;
        }
    }

    private void AutoStop(SessionStatus status)
    {
        if (!_recording) return;
        _recording = false;
        _result = status;
        _stopRequested = true;
        try { _db.FinishSession(_sessionId, status, ElapsedMs); }
        catch (Exception) { /* the session stays "recording" and is recovered as interrupted on next start */ }
        AutoStopped?.Invoke(status);
    }

    /// <summary>Stops recording, writes the remaining frames and marks the session finished.</summary>
    public SessionStatus Stop()
    {
        Thread? writer;
        lock (_stateLock)
        {
            writer = _writer;
            _writer = null;
            if (writer is null) return _result;
            bool wasRecording = _recording;
            _stopRequested = true;
            _wake.Set();
            if (Thread.CurrentThread != writer) writer.Join(TimeSpan.FromSeconds(30));
            if (wasRecording && _recording)
            {
                _recording = false;
                Flush();
                try { _db.FinishSession(_sessionId, SessionStatus.Completed, ElapsedMs); }
                catch (SqliteException) { _result = SessionStatus.StoppedError; }
            }
            return _result;
        }
    }

    public void Dispose()
    {
        Stop();
        _wake.Dispose();
    }
}

/// <summary>Runs the diagnostic rules over a stored session and saves the outcome.</summary>
public static class SessionAnalyzer
{
    /// <param name="systemEvents">Optional provider of Windows event-log records for the session's time span.</param>
    public static SessionData? Analyze(VoltDatabase db, long sessionId, Func<SessionData, IEnumerable<SessionEvent>>? systemEvents = null)
    {
        var data = db.LoadSession(sessionId);
        if (data is null) return null;
        var (events, checks) = RuleEngine.Run(data);
        if (systemEvents is not null)
        {
            try { events.AddRange(systemEvents(data)); }
            catch (Exception) { /* system events are optional */ }
        }
        events.Sort((a, b) => a.StartMs.CompareTo(b.StartMs));
        db.SaveAnalysis(sessionId, events, checks);
        return db.LoadSession(sessionId);
    }
}
