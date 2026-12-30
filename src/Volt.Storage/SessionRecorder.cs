using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Volt.Core.Diagnostics;
using Volt.Core.Model;

namespace Volt.Storage;

/// <summary>
/// Writes frames of one session. They arrive from the sampler thread and are queued, so the sampler never waits for the
/// disk. A writer thread secures them every second in a small <see cref="CrashLog"/> and moves them to the database once a
/// minute: with a full window of 30 minutes, storing every two seconds wrote almost 50 GB a day.
/// </summary>
public sealed class SessionRecorder : IDisposable
{
    public const int SecureIntervalMs = 1000, StoreIntervalMs = 60_000;
    /// <summary>Without a crash log (it could not be created) the database itself has to be kept up to date.</summary>
    private const int StoreWithoutLogMs = 2000;
    /// <summary>
    /// The rolling recording runs all day. Every sensor has a place of its own in the database, so each batch and each trim
    /// touches more than a hundred pages whether it brings one minute or five; the log keeps the newest seconds safe anyway.
    /// </summary>
    public const int StoreBackgroundMs = 300_000;
    private int _storeIntervalMs = StoreIntervalMs;
    public const long MinFreeBytes = 200L * 1024 * 1024;

    private readonly VoltDatabase _db;
    private readonly Func<long> _freeBytes;
    private readonly ConcurrentQueue<Frame> _queue = new();
    private readonly ConcurrentQueue<VoltDatabase.PresentRow> _presents = new();
    private readonly ConcurrentQueue<Volt.Core.Analysis.ActivitySample> _activity = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _writeLock = new();
    private readonly System.Diagnostics.Stopwatch _sinceStored = new();
    private CrashLog? _log;
    /// <summary>A log that takes no more, but still holds what the database does not have yet.</summary>
    private CrashLog? _closedLog;
    private List<Frame> _frames = [];
    private List<VoltDatabase.PresentRow> _framePresents = [];
    private List<Volt.Core.Analysis.ActivitySample> _frameActivity = [];
    private int _secured;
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
    /// <summary>Frames that would survive the end of everything at this moment.</summary>
    internal int SecuredFrames => Volatile.Read(ref _secured);
    /// <summary>Start of the recording on the sampler's monotonic axis.</summary>
    public long OffsetBaseMs => Math.Max(0, _offsetBase);
    public DateTime StartedUtc { get; private set; }
    /// <summary>Monotonic length of the recording so far.</summary>
    public long ElapsedMs => _offsetBase < 0 ? 0 : Interlocked.Read(ref _lastOffset) - _offsetBase;

    /// <summary>Raised on the writer thread when recording stops by itself: a full disk or a write error.</summary>
    public event Action<SessionStatus>? AutoStopped;

    /// <summary>Free space where the file lies; a drive may be mounted in a folder. long.MaxValue when unknown.</summary>
    public static long FreeSpace(string path)
    {
        try
        {
            for (string? folder = Path.GetDirectoryName(Path.GetFullPath(path)); folder is not null; folder = Path.GetDirectoryName(folder))
                if (Directory.Exists(folder)) return OperatingSystem.IsWindows() && GetDiskFreeSpaceEx(folder, out long free, out _, out _) ? free : new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
        }
        catch (Exception) { /* unknown */ }
        return long.MaxValue;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string folder, out long available, out long total, out long free);

    public long Start(SessionInfo info, IReadOnlyList<DeviceInfo> devices, IReadOnlyList<MetricInfo> metrics, string kind = VoltDatabase.KindManual)
    {
        lock (_stateLock)
        {
            if (_recording) throw new InvalidOperationException("A session is already being recorded.");
            if (_db.InMemory || _freeBytes() < MinFreeBytes) throw new IOException("Not enough free disk space to start recording.");

            info.Status = SessionStatus.Recording;
            info.DurationMs = 0;
            StartedUtc = info.StartedUtc;
            _db.Durable(() => _sessionId = _db.CreateSession(info, devices, metrics, kind));
            try { _log = new CrashLog(CrashLog.PathFor(_db.DirectoryPath, _sessionId)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log = null; }
            (_frames, _framePresents, _frameActivity) = ([], [], []);
            _secured = 0;
            _storeIntervalMs = kind == VoltDatabase.KindBackground ? StoreBackgroundMs : StoreIntervalMs;
            _sinceStored.Restart();
            _offsetBase = -1;
            _lastOffset = 0;
            _nextSeq = 0;
            _result = SessionStatus.Completed;
            _stopRequested = false;
            while (_queue.TryDequeue(out _)) { }
            _presents.Clear();
            _activity.Clear();
            _recording = true;
            _db.Attach(_sessionId, FlushNow);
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

    /// <summary>Drops the frames so far; the time is on the sampler's monotonic axis. The sensors stay.</summary>
    public void ForgetFramesBefore(double offsetMs)
    {
        if (!_recording || _offsetBase < 0) return;
        lock (_writeLock)
        {
            if (!Write(store: true)) return;
            try { _db.DeleteFramesBefore(_sessionId, offsetMs - _offsetBase); }
            catch (SqliteException) { /* then they stay */ }
        }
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

    /// <summary>Keeps a run the player has measured; the offsets are on the sampler's monotonic axis.</summary>
    public void AddRun(int number, string label, double fromMs, double toMs)
    {
        if (!_recording || _offsetBase < 0) return;
        try { _db.AddEvent(_sessionId, Volt.Core.Analysis.MeasuredRuns.Marker(number, label, (long)Math.Max(0, fromMs - _offsetBase), (long)Math.Max(0, toMs - _offsetBase))); }
        catch (SqliteException) { /* the writer thread will report a failing disk */ }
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
            _wake.WaitOne(SecureIntervalMs);
            if (!Write(store: false)) break;
        }
        Write(store: true);
    }

    /// <summary>Stores everything received so far in the database, for somebody who wants to read it.</summary>
    public void FlushNow() => Write(store: true);

    /// <summary>Secures everything queued so far and, when it is time, stores it. Returns false when recording had to stop.</summary>
    private bool Write(bool store)
    {
        lock (_writeLock)
        {
            if (!_recording && _queue.IsEmpty && _frames.Count == 0) return false;
            var frames = new List<Frame>();
            while (_queue.TryDequeue(out var frame)) frames.Add(frame);
            var presents = new List<VoltDatabase.PresentRow>();
            while (_presents.TryDequeue(out var p)) presents.Add(p);
            var activity = new List<Volt.Core.Analysis.ActivitySample>();
            while (_activity.TryDequeue(out var a)) activity.Add(a);

            // Earlier sessions are never deleted to make room: the current one just stops, with what it has.
            bool full = frames.Count > 0 && _freeBytes() < MinFreeBytes;
            if (_log is not null && !full && frames.Count + presents.Count + activity.Count > 0)
            {
                try { _log.Append(new(_nextSeq + _frames.Count, _offsetBase, frames, presents, activity)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // It stays until the database has everything: what it already holds is safe there.
                    _log.Dispose();
                    (_closedLog, _log) = (_log, null);
                    store = true;
                }
            }
            _frames.AddRange(frames);
            _framePresents.AddRange(presents);
            _frameActivity.AddRange(activity);
            if (_log is not null) Volatile.Write(ref _secured, _nextSeq + _frames.Count);

            bool stored = !(store || full || _sinceStored.ElapsedMilliseconds >= (_log is null ? StoreWithoutLogMs : _storeIntervalMs)) || Store();
            if (full) AutoStop(SessionStatus.StoppedLowDisk);
            return stored && !full;
        }
    }

    private bool Store()
    {
        _sinceStored.Restart();
        if (_frames.Count + _framePresents.Count + _frameActivity.Count == 0) return true;
        try
        {
            try { _db.AppendPresentFrames(_sessionId, _framePresents); }
            catch (SqliteException) { /* frame times are an addition; sensor data has priority */ }
            try { _db.AppendActivity(_sessionId, _frameActivity); }
            catch (SqliteException) { /* an addition as well */ }
            // Only when this is really on the drive may the log be written over.
            if (_frames.Count > 0) _db.Durable(() => _db.AppendFrames(_sessionId, _nextSeq, _frames, _offsetBase));
            else if (_log is not null) return true; // nothing that would make the others durable: keep the log
            _nextSeq += _frames.Count;
            Volatile.Write(ref _secured, _nextSeq);
            _log?.Reset();
            _closedLog?.Delete();
            _closedLog = null;
            return true;
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            // The log now holds the only copy of the last minute; the next start adds it to the recording.
            bool noRoom = ex is SqliteException { SqliteErrorCode: 13 } || _freeBytes() < MinFreeBytes || FreeSpace(_db.FilePath) < 1 << 20;
            AutoStop(noRoom ? SessionStatus.StoppedLowDisk : SessionStatus.StoppedError, keepLog: true);
            return false;
        }
        finally
        {
            _framePresents.Clear();
            _frameActivity.Clear();
            _frames.Clear();
        }
    }

    private void CloseLog(bool keep = false)
    {
        _db.Detach(_sessionId);
        lock (_writeLock)
        {
            if (keep) _log?.Dispose();
            else { _log?.Delete(); _closedLog?.Delete(); }
            (_log, _closedLog) = (null, null);
        }
    }

    private void AutoStop(SessionStatus status, bool keepLog = false)
    {
        if (!_recording) return;
        _recording = false;
        _result = status;
        _stopRequested = true;
        try { _db.FinishSession(_sessionId, status, ElapsedMs); }
        catch (Exception) { keepLog = true; /* the session stays "recording" and is recovered as interrupted on next start */ }
        CloseLog(keepLog);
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
                Write(store: true);
                try { _db.FinishSession(_sessionId, SessionStatus.Completed, ElapsedMs); CloseLog(); }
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
        // What was stored is known; reading hours of values a second time would tell nothing new.
        var stored = events.Where(e => e.Kind != EventKind.Marker).Concat(data.Events.Where(e => e.Kind == EventKind.Marker)).OrderBy(e => e.StartMs).ToList();
        data.Events.Clear();
        data.Events.AddRange(stored);
        data.Info.EventCount = stored.Count(e => e.Kind != EventKind.Marker);
        var judged = checks.ToList();
        data.Checks.Clear();
        data.Checks.AddRange(judged);
        return data;
    }
}
