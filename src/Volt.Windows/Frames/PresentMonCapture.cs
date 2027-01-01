using System.Diagnostics;
using System.Globalization;

namespace Volt.Windows.Frames;

/// <summary>One presented frame. Times are milliseconds; <see cref="QpcMs"/> is the QueryPerformanceCounter time in ms.</summary>
public readonly record struct PresentFrame(int ProcessId, double QpcMs, double FrameTimeMs, double GpuBusyMs, double DisplayLatencyMs, bool Displayed, double CpuBusyMs = double.NaN)
{
    /// <summary>
    /// The game has the screen for itself, and no window can be seen above it. Many games only call their mode "exclusive": Windows then
    /// shows them like any window without a border, and an overlay stays visible.
    /// </summary>
    public bool Exclusive { get; init; }
}

/// <summary>
/// Runs Intel PresentMon (MIT licence, shipped next to Volt.exe) as a child process and parses its CSV stream.
/// PresentMon reads the Windows ETW events of Direct3D/Vulkan/OpenGL presentation; it needs administrator rights or
/// membership in the "Performance Log Users" group.
/// </summary>
public sealed class PresentMonCapture : IDisposable
{
    public const string ExecutableName = "PresentMon.exe";
    /// <summary>
    /// Presentations PresentMon can hold while it does not get to run, for example because a game uses the whole processor.
    /// With its default of 2048 it forgets the oldest ones after a few seconds, and the hole looks like one frame of seconds.
    /// This is enough for minutes and costs 2 MB. Must be a power of 2.
    /// </summary>
    internal const int EventBuffer = 65536;
    private Process? _process;
    private Thread? _reader;
    private volatile bool _stopping;
    private readonly object _lock = new();
    private readonly Queue<(long Seq, PresentFrame Frame)> _recent = new();
    private long _seq;
    private readonly object _gate = new();
    private readonly SilenceWatch _silence = new();
    private ITimer? _watch;
    private int? _processId;
    private long _started;
    private volatile bool _heard;
    /// <summary>Frames have arrived since the capture was started, whichever process of PresentMon told of them.</summary>
    private volatile bool _worked;
    private long _last;
    /// <summary>Whether silence came from PresentMon or only from the lack of a game has been looked at, once while Volt runs.</summary>
    private bool _tried;

    /// <summary>PresentMon only works here without following frames to the screen: no time of the graphics card, no delay.</summary>
    public bool Plain => _silence.Plain && _heard;
    /// <summary>Where PresentMon is, and the time by which silence is judged; replaceable for tests.</summary>
    internal Func<string?> Find { get; init; } = Locate;
    internal TimeProvider Clock { get; init; } = TimeProvider.System;
    /// <summary>How often PresentMon has been started; for tests.</summary>
    internal int Launched { get; private set; }

    public static string? Locate()
    {
        foreach (string dir in new[] { Path.Combine(AppContext.BaseDirectory, "presentmon"), AppContext.BaseDirectory })
        {
            string path = Path.Combine(dir, ExecutableName);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public bool Running => _process is { HasExited: false };
    public string? LastError { get; private set; }

    /// <summary>Raised on the reader thread for every parsed frame.</summary>
    public event Action<PresentFrame>? FrameReceived;

    /// <summary>
    /// Stops real-time sessions left by Volt processes that no longer exist (for example after a crash or a forced
    /// exit). Such sessions keep the presentation providers busy and new captures then receive no frames.
    /// </summary>
    public static int StopStaleSessions()
    {
        int stopped = 0;
        try
        {
            var info = new ProcessStartInfo("logman.exe", "query -ets") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using var p = Process.Start(info)!;
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10_000);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(output, @"^(Volt_(\d+))\s", System.Text.RegularExpressions.RegexOptions.Multiline))
            {
                int pid = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                if (pid == Environment.ProcessId || IsAlive(pid)) continue;
                using var stop = Process.Start(new ProcessStartInfo("logman.exe", $"stop {m.Groups[1].Value} -ets") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                stop?.WaitForExit(10_000);
                stopped++;
            }
        }
        catch (Exception) { /* best effort */ }
        return stopped;
    }

    private static bool IsAlive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited && p.ProcessName.StartsWith("Volt", StringComparison.OrdinalIgnoreCase) || p.ProcessName.Equals("volt-cli", StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { return false; }
    }

    public bool Start(int? processId = null)
    {
        lock (_gate)
        {
            if (Running) return true;
            _processId = processId;
            _worked = false;
            if (!Launch()) return false;
            var every = TimeSpan.FromSeconds(3);
            _watch ??= Clock.CreateTimer(_ => Listen(), null, every, every);
            return true;
        }
    }

    /// <summary>Seconds between two starts, for a PresentMon that ends again and again.</summary>
    private const double Between = 30;

    private void Listen()
    {
        double Passed(long since) => Clock.GetElapsedTime(since).TotalSeconds;
        if (_heard && Running && Passed(Volatile.Read(ref _last)) < SilenceWatch.Quiet)
        {
            _silence.Works();
            if (_tried || !_silence.Plain) return;
        }
        if (!Monitor.TryEnter(_gate)) return;
        try
        {
            if (_watch is null) return;
            if (!_tried && _heard && Running && _silence.Plain)
            {
                // Volt was recording before the game began, and the silence until then has led to the way that knows less. On most
                // PCs the full one works; where it does not, the silence that follows leads back here, and then for good.
                _tried = true;
                End();
                _silence.TryFully();
                _worked = false;
                Launch();
                return;
            }
            if (!Running)
            {
                // It has ended by itself in the middle of a game. What never worked is not tried again: rights may be missing.
                if (!_worked || Passed(_started) < Between) return;
                End();
                Launch();
                return;
            }
            if (_worked)
            {
                if (!_silence.Stalled(Passed(Math.Max(Volatile.Read(ref _last), _started)))) return;
                End();
                Launch();
                return;
            }
            if (!_silence.Switch(Passed(_started), _heard)) return;
            End();
            // The first frame came while it was being stopped: this way works after all.
            if (_heard) _silence.Keep();
            Launch();
        }
        finally { Monitor.Exit(_gate); }
    }

    private bool Launch()
    {
        string? exe = Find();
        if (exe is null) { LastError = "missing"; return false; }
        StopStaleSessions();
        var args = new List<string>
        {
            "--output_stdout", "--no_console_stats", "--stop_existing_session", "--session_name", $"Volt_{Environment.ProcessId}",
            "--v2_metrics", "--qpc_time_ms", "--no_track_input", "--set_circular_buffer_size", EventBuffer.ToString(CultureInfo.InvariantCulture),
        };
        if (_silence.Plain) { args.Add("--no_track_display"); args.Add("--no_track_gpu"); }
        if (_processId is { } pid) { args.Add("--process_id"); args.Add(pid.ToString(CultureInfo.InvariantCulture)); }
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (string a in args) info.ArgumentList.Add(a);
        try
        {
            _process = Process.Start(info);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
        if (_process is null) return false;
        _stopping = false;
        _heard = false;
        _started = Clock.GetTimestamp();
        Launched++;
        // It needs little time, but needs it regularly, also next to a game that takes all it can get.
        try { _process.PriorityClass = ProcessPriorityClass.AboveNormal; } catch (Exception) { /* works without */ }
        _process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data) && e.Data.Contains("error", StringComparison.OrdinalIgnoreCase)) LastError = e.Data.Trim(); };
        _process.BeginErrorReadLine();
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "Volt.PresentMon" };
        _reader.Start();
        return true;
    }

    private void ReadLoop()
    {
        var process = _process!;
        try
        {
            string? header = process.StandardOutput.ReadLine();
            if (header is null) return;
            var columns = header.Split(',');
            int Col(params string[] names) => Array.FindIndex(columns, c => names.Any(n => c.Equals(n, StringComparison.OrdinalIgnoreCase)));
            int pidCol = Col("ProcessID"), timeCol = Array.FindIndex(columns, c => c.StartsWith("CPUStart", StringComparison.OrdinalIgnoreCase));
            int frameCol = Col("FrameTime", "MsBetweenPresents"), gpuCol = Col("GPUBusy", "MsGPUActive");
            int latencyCol = Col("DisplayLatency", "MsUntilDisplayed"), displayedCol = Col("DisplayedTime", "MsBetweenDisplayChange");
            int cpuCol = Col("CPUBusy");
            if (pidCol < 0 || timeCol < 0 || frameCol < 0) { LastError = "unexpected PresentMon output"; return; }
            int chainCol = Col("SwapChainAddress");
            var chains = new Volt.Core.Analysis.MainSwapChain();
            string? line;
            while (!_stopping && (line = process.StandardOutput.ReadLine()) is not null)
            {
                var f = Parse(line, pidCol, timeCol, frameCol, gpuCol, latencyCol, displayedCol, cpuCol);
                // The window of Volt is told of also where every game stays silent; taken for a sign of life, it kept PresentMon in the way that does not work.
                if (f is { } told && told.ProcessId != Environment.ProcessId) { Volatile.Write(ref _last, Clock.GetTimestamp()); _heard = _worked = true; }
                if (f is { } shown && IsExclusive(line)) f = shown with { Exclusive = true };
                if (f is null || !chains.Accept(f.Value.ProcessId, Address(line, chainCol), f.Value.QpcMs)) continue;
                lock (_lock)
                {
                    _recent.Enqueue((++_seq, f.Value));
                    while (_recent.Count > 20_000) _recent.Dequeue();
                }
                FrameReceived?.Invoke(f.Value);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // The process ended or was stopped.
        }
    }

    /// <summary>PresentMode "Hardware: Legacy Flip" or "Hardware: Legacy Copy to front buffer".</summary>
    internal static bool IsExclusive(string line) => line.Contains(",Hardware: Legacy ", StringComparison.Ordinal);

    /// <summary>The swap chain of a row ("0x28F919B0"); 0 when the column is missing.</summary>
    internal static ulong Address(string line, int column)
    {
        var parts = line.Split(',');
        if (column < 0 || column >= parts.Length) return 0;
        string text = parts[column].StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? parts[column][2..] : parts[column];
        return ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong v) ? v : 0;
    }

    internal static PresentFrame? Parse(string line, int pidCol, int timeCol, int frameCol, int gpuCol, int latencyCol, int displayedCol, int cpuCol = -1)
    {
        var parts = line.Split(',');
        if (parts.Length <= Math.Max(pidCol, Math.Max(timeCol, frameCol))) return null;
        var inv = CultureInfo.InvariantCulture;
        if (!int.TryParse(parts[pidCol], NumberStyles.Integer, inv, out int pid)) return null;
        if (!double.TryParse(parts[timeCol], NumberStyles.Float, inv, out double time)) return null;
        if (!double.TryParse(parts[frameCol], NumberStyles.Float, inv, out double frame) || frame <= 0 || frame > 60_000) return null;
        double Opt(int col) => col >= 0 && col < parts.Length && double.TryParse(parts[col], NumberStyles.Float, inv, out double v) ? v : double.NaN;
        double displayed = Opt(displayedCol);
        return new PresentFrame(pid, time, frame, Opt(gpuCol), Opt(latencyCol), !double.IsNaN(displayed), Opt(cpuCol));
    }

    /// <summary>
    /// Frames that arrived since the caller's previous call. PresentMon reports frames with a delay of a second or
    /// more, so frames are taken by arrival, not by their own time stamp.
    /// </summary>
    public List<PresentFrame> Drain(ref long cursor)
    {
        lock (_lock)
        {
            long from = cursor;
            var list = _recent.Where(x => x.Seq > from).Select(x => x.Frame).ToList();
            cursor = _seq;
            return list;
        }
    }

    /// <summary>Frames with a time stamp after <paramref name="sinceQpcMs"/> that have already arrived.</summary>
    public List<PresentFrame> Since(double sinceQpcMs)
    {
        lock (_lock) return _recent.Where(x => x.Frame.QpcMs > sinceQpcMs).Select(x => x.Frame).ToList();
    }

    public void Stop()
    {
        lock (_gate)
        {
            _watch?.Dispose();
            _watch = null;
            End();
        }
    }

    private void End()
    {
        _stopping = true;
        var p = _process;
        _process = null;
        if (p is null) return;
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch (Exception) { /* already gone */ }
        _reader?.Join(TimeSpan.FromSeconds(3));
        p.Dispose();
        lock (_lock) _recent.Clear();
        // Killing PresentMon leaves its real-time ETW session running; ask a second instance to close it.
        try
        {
            string? exe = Find();
            if (exe is null) return;
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string a in new[] { "--terminate_existing_session", "--session_name", $"Volt_{Environment.ProcessId}" }) info.ArgumentList.Add(a);
            using var cleanup = Process.Start(info);
            cleanup?.WaitForExit(3000);
        }
        catch (Exception) { /* best effort */ }
    }

    public static double NowQpcMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    public void Dispose() => Stop();
}
