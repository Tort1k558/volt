using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Storage;
using Volt.Windows.Inventory;

namespace Volt.Desktop.Services;

/// <summary>
/// Rolling recording of the last N minutes. It is deleted on a normal exit; after a crash or a blue screen it
/// becomes a regular session "before the crash", so the moments leading up to it are not lost.
/// </summary>
public sealed class BackgroundRecording : IDisposable
{
    private readonly AppServices _services;
    private SessionRecorder? _recorder;
    private System.Threading.Timer? _trimTimer;

    public BackgroundRecording(AppServices services) => _services = services;

    public bool Running => _recorder?.IsRecording == true;
    public long ElapsedMs => _recorder?.ElapsedMs ?? 0;
    public long WindowMs => _services.Settings.BackgroundMinutes * 60_000L;

    /// <summary>False when the drive is too full; then nothing is kept until there is room again.</summary>
    public bool HasRoom => !_services.Database.InMemory && SessionRecorder.FreeSpace(_services.Database.FilePath) > SessionRecorder.MinFreeBytes * 3 / 2;

    public void Start()
    {
        if (Running || !_services.Settings.BackgroundRecording || !_services.Hub.IsOpen) return;
        if (!HasRoom) return;
        Stop(); // what is left of one that stopped by itself
        var hub = _services.Hub;
        _recorder = new SessionRecorder(_services.Database);
        var info = new SessionInfo
        {
            Name = "Background",
            StartedUtc = DateTime.UtcNow,
            PeriodMs = hub.PeriodMs,
            AppVersion = AppServices.AppVersion,
            Snapshot = _services.Snapshot(),
        };
        _recorder.Start(info, hub.Devices, hub.Metrics, VoltDatabase.KindBackground);
        hub.FrameReady += _recorder.OnFrame;
        _trimTimer = new System.Threading.Timer(_ => _recorder?.TrimTo(WindowMs), null, TimeSpan.FromMilliseconds(SessionRecorder.StoreBackgroundMs), TimeSpan.FromMilliseconds(SessionRecorder.StoreBackgroundMs));
    }

    /// <summary>Stops the rolling recording and deletes it (normal exit or the feature switched off).</summary>
    public void Stop()
    {
        _trimTimer?.Dispose();
        _trimTimer = null;
        if (_recorder is null) return;
        _services.Hub.FrameReady -= _recorder.OnFrame;
        long id = _recorder.SessionId;
        _recorder.Stop();
        _recorder.Dispose();
        _recorder = null;
        try { _services.Database.DeleteSession(id); } catch (Exception) { /* removed on next start */ }
    }

    /// <summary>The recording so far, or null while it does not run. Takes a moment: up to half an hour of all sensors.</summary>
    public SessionData? Current() => _recorder is { IsRecording: true } r ? _services.Database.LoadSession(r.SessionId) : null;

    /// <summary>Copies the last <paramref name="minutes"/> into a normal, analysed session and returns its id.</summary>
    public long? SaveLast(int minutes, string name)
    {
        if (_recorder is null) return null;
        _recorder.TrimTo(WindowMs);
        var data = _services.Database.LoadSession(_recorder.SessionId);
        if (data is null || data.FrameOffsetsMs.Length < 2) return null;
        long end = data.FrameOffsetsMs[^1];
        var slice = SessionSlicer.Slice(data, Math.Max(data.FrameOffsetsMs[0], end - minutes * 60_000L), end, name);
        long id = _services.Database.ImportSession(slice);
        SessionAnalyzer.Analyze(_services.Database, id, d => SystemEventCollector.Collect(d.FrameUtcMs, d.FrameOffsetsMs));
        return id;
    }

    /// <summary>
    /// Called at start-up: an interrupted background session means the app or Windows stopped unexpectedly.
    /// It is kept under the given name (with the time of its end) and analysed; anything else left over is removed. Returns the kept ids.
    /// </summary>
    public static List<long> RecoverAfterCrash(AppServices services, string nameFormat)
    {
        var kept = new List<long>();
        foreach (var (id, status) in services.Database.BackgroundSessions())
        {
            var data = services.Database.LoadSession(id);
            if (status is SessionStatus.Interrupted or SessionStatus.Recording && data is { FrameOffsetsMs.Length: > 10 })
            {
                services.Database.FinishSession(id, SessionStatus.Interrupted, data.FrameOffsetsMs[^1]);
                var lastUtc = DateTimeOffset.FromUnixTimeMilliseconds(data.FrameUtcMs[^1]).LocalDateTime;
                services.Database.PromoteToManual(id, string.Format(nameFormat, lastUtc));
                SessionAnalyzer.Analyze(services.Database, id, d => SystemEventCollector.Collect(d.FrameUtcMs, d.FrameOffsetsMs));
                kept.Add(id);
            }
            else
            {
                services.Database.DeleteSession(id);
            }
        }
        return kept;
    }

    public void Dispose() => Stop();
}
