using System.IO;
using System.Runtime.InteropServices;
using Volt.Core.Analysis;
using Volt.Windows.Latency;

namespace Volt.Desktop.Services;

/// <summary>
/// The one black box of Volt. It runs by itself while a game is recorded and, when the user wants it, all the time.
/// During a game a stutter only saves the raw buffer to a file; reading it takes a second of processor time and
/// therefore waits until the game has ended.
/// </summary>
public sealed class BlackBox : IDisposable
{
    private const long MinFreeBytes = 5L << 30;
    private const double MinHangMs = 40;
    internal sealed record Pending(RawTrace Trace, int Process, DateTime AtUtc, double OffsetMs, double Ms);

    private readonly AppServices _services;
    private readonly FlightRecorder _recorder = new(64);
    private readonly List<Pending> _pending = [];
    private readonly object _lock = new();
    private StutterTrigger? _trigger;
    private System.Threading.Timer? _hangs;
    private IntPtr _hungWindow;
    private DateTime _hungSince;
    private int _saving;

    public BlackBox(AppServices services)
    {
        _services = services;
        services.Capture.FrameReceived += OnFrame;
        // Left over when Volt or Windows ended in the middle of a game.
        Clear(Folder);
    }

    /// <summary>Only traces with a name Volt gives, and the folder when it is empty then: in a folder people have chosen for the data another "blackbox" may lie.</summary>
    internal static void Clear(string folder)
    {
        try
        {
            if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return;
            foreach (string file in Directory.GetFiles(folder, "*.etl")) if (Path.GetFileNameWithoutExtension(file) is { Length: 9 } name && name.All(char.IsAsciiDigit)) Delete(file);
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* next time */ }
    }

    private string Folder => Path.Combine(_services.DataDirectory, "blackbox");
    public static bool Supported => FlightRecorder.IsSupported;
    public bool Running => _recorder.Running;
    /// <summary>Raised on any thread when a freeze of an ordinary program was explained and stored.</summary>
    public event Action<FreezeFinding>? Found;

    /// <summary>Starts or stops the recorder according to the settings and the current game.</summary>
    public void Apply()
    {
        bool always = _services.Settings.BlackBox, needed = Supported && (always || _trigger is not null);
        if (needed) _recorder.Start(); else _recorder.Stop();
        if (always && needed) _hangs ??= new(_ => WatchWindows(), null, 1000, 1000);
        else { _hangs?.Dispose(); _hangs = null; }
    }

    // ---- games ----
    public void BeginGame()
    {
        if (!Supported || !_services.Settings.BlackBoxInGames) return;
        _trigger = new StutterTrigger();
        try { Apply(); } catch (Exception) { _trigger = null; } // a recording without explanations is still a recording
    }

    private void OnFrame(Volt.Windows.Frames.PresentFrame f)
    {
        // Reported so late that the trace no longer reaches back to it.
        if (Volt.Windows.Frames.PresentMonCapture.NowQpcMs() - f.QpcMs > 5000) return;
        if (_trigger is not { } trigger || f.ProcessId != _services.Frames.CurrentTarget || !_services.Counts(f) || !trigger.Offer(f.QpcMs, f.FrameTimeMs, Volatile.Read(ref _saving) == 1)) return;
        double ago = Volt.Windows.Frames.PresentMonCapture.NowQpcMs() - f.QpcMs;
        var at = DateTime.UtcNow.AddMilliseconds(-ago);
        double offset = f.QpcMs - _services.Hub.ClockOriginQpcMs;
        if (Interlocked.Exchange(ref _saving, 1) == 1) return;
        new Thread(() =>
        {
            try
            {
                Thread.Sleep(200); // the wake-ups that ended the freeze belong to it
                if (SessionFree() < MinFreeBytes) return;
                if (Save() is not { } trace) return;
                string? dropped;
                lock (_lock) dropped = Keep(_pending, new(trace, f.ProcessId, at, offset, f.FrameTimeMs), StutterTrigger.MaxPerGame);
                if (dropped is not null) Delete(dropped);
            }
            catch (Exception) { /* one stutter stays unexplained */ }
            finally { Interlocked.Exchange(ref _saving, 0); }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Volt.BlackBox" }.Start();
    }

    /// <summary>Adds a stutter; when there are too many, the weakest goes. Returns its file, which nobody needs any more.</summary>
    internal static string? Keep(List<Pending> pending, Pending added, int most)
    {
        pending.Add(added);
        if (pending.Count <= most) return null;
        var weakest = pending.MinBy(p => p.Ms)!;
        pending.Remove(weakest);
        return weakest.Trace.File;
    }

    private long SessionFree() => Volt.Storage.SessionRecorder.FreeSpace(Folder);

    private RawTrace? Save()
    {
        Directory.CreateDirectory(Folder);
        return _recorder.Save(Path.Combine(Folder, $"{DateTime.UtcNow:HHmmssfff}.etl"));
    }

    /// <summary>Explains the stutters caught during the game and stores them with its recording.</summary>
    /// <param name="offsetBaseMs">Start of the recording on the sampler's time axis.</param>
    public int EndGame(long sessionId, double offsetBaseMs)
    {
        _trigger = null;
        for (int i = 0; i < 50 && Volatile.Read(ref _saving) == 1; i++) Thread.Sleep(100);
        try { Apply(); } catch (Exception) { /* only the permanent mode is affected */ }
        List<Pending> list;
        lock (_lock) { list = [.. _pending]; _pending.Clear(); }
        int found = 0;
        foreach (var p in list)
        {
            try
            {
                var data = FlightRecorder.Read(p.Trace);
                if (FreezeExplainer.Explain(data, p.Process, 0, FrameStats.StutterMinMs, (p.AtUtc - data.StartUtc).TotalMilliseconds) is not { } finding) continue;
                _services.Database.AddFreeze(sessionId, p.AtUtc, p.OffsetMs - offsetBaseMs, finding);
                found++;
            }
            catch (Exception) { /* a damaged trace explains nothing */ }
            finally { Delete(p.Trace.File); }
        }
        return found;
    }

    /// <summary>Drops the stutters so far: they belonged to another program than the recorded game.</summary>
    public void Forget()
    {
        List<Pending> list;
        lock (_lock) { list = [.. _pending]; _pending.Clear(); }
        foreach (var p in list) Delete(p.Trace.File);
    }

    private static void Delete(string file) { try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    // ---- ordinary programs ----
    private void WatchWindows()
    {
        var window = GetForegroundWindow();
        bool hung = window != IntPtr.Zero && IsHungAppWindow(window);
        if (hung && _hungWindow == IntPtr.Zero) { _hungWindow = window; _hungSince = DateTime.UtcNow; return; }
        if (_hungWindow == IntPtr.Zero) return;
        // Explained when it is over, or while it lasts once the buffer would start to forget the beginning.
        if (IsHungAppWindow(_hungWindow) && DateTime.UtcNow - _hungSince < TimeSpan.FromSeconds(8)) return;
        int thread = (int)GetWindowThreadProcessId(_hungWindow, out int process);
        _hungWindow = IntPtr.Zero;
        if (thread == 0 || process == Environment.ProcessId) return;
        try { Explain(process, thread); } catch (Exception) { /* the next one may work */ }
    }

    /// <summary>Explains the last freeze of a program right away. Null when there was none.</summary>
    public (FreezeFinding? Finding, double Seconds, string Program) Explain(int process, int thread)
    {
        var trace = Save() ?? throw new InvalidOperationException(Infrastructure.Loc.T("frz.off"));
        try
        {
            var data = FlightRecorder.Read(trace);
            var finding = FreezeExplainer.Explain(data, process, thread, MinHangMs);
            if (finding is not null)
            {
                _services.Database.AddFreeze(null, trace.TakenUtc, 0, finding);
                Found?.Invoke(finding);
            }
            return (finding, (data.End - data.Start) / 1000, data.Threads.Values.FirstOrDefault(o => o.Process == process).Name ?? "");
        }
        finally { Delete(trace.File); }
    }

    public void Dispose()
    {
        _hangs?.Dispose();
        _services.Capture.FrameReceived -= OnFrame;
        _recorder.Dispose();
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
}
