using System.Diagnostics;
using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Core.Sampling;

namespace Volt.Windows.Frames;

/// <summary>
/// Frame rate as sensor metrics: FPS, average and worst frame time, GPU busy time and display latency of the
/// game (see <see cref="FrameTarget"/>, or a chosen process), computed per polling period from PresentMon.
/// </summary>
public sealed class FrameSource : ISensorSource
{
    public const string DeviceKey = "frames";
    public const string SourceName = "PresentMon";
    private const string Exited = "<exited>";
    private readonly PresentMonCapture _capture;
    private readonly Dictionary<int, string> _names = [];
    private long _cursor;

    private readonly FrameTarget _target;
    private long _lookedAt;

    public FrameSource(PresentMonCapture capture)
    {
        _capture = capture;
        _target = new(pid => Ordinary(NameOf(pid)), Alive);
    }

    /// <summary>Names of programs that draw all the time without being games.</summary>
    public Func<string, bool> Ordinary { get; set; } = _ => false;

    /// <summary>While a recording runs, its game is kept.</summary>
    public bool Recording { get => _recording; set { if (value && !_recording) { lock (_target) _target.Reset(); Follow(FixedTarget); } _recording = value; } }
    private volatile bool _recording;

    /// <summary>Whether a game that is detected now should take over.</summary>
    public bool TargetOpen { get { lock (_target) return FixedTarget is null && _target.Open; } }

    /// <summary>During a recording another program has turned out to be the right one; raised on the sampler's thread with the QPC time in ms.</summary>
    public event Action<double>? TargetReplaced;

    private static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
        catch (Exception) { return true; }
    }

    public string Name => SourceName;
    public SourceStatus Status => PresentMonCapture.Locate() is null
        ? new SourceStatus(Name, SourceHealth.Limited, "source.frames.missing")
        : _capture.Plain ? new SourceStatus(Name, SourceHealth.Limited, "source.frames.plain") : new SourceStatus(Name, SourceHealth.Ok, "source.frames.ok");
    public IReadOnlyList<DeviceInfo> Devices { get; } = [new DeviceInfo(DeviceKey, DeviceKind.Frames, "Frames")];
    public IReadOnlyList<MetricInfo> Metrics { get; } =
    [
        new("frames/fps", DeviceKey, "Frame rate", MetricKind.Other, Units.Fps, SourceName, MetricRole.Fps),
        new("frames/frametime", DeviceKey, "Frame time, average", MetricKind.Other, Units.Milliseconds, SourceName, MetricRole.FrameTime),
        new("frames/frametime.max", DeviceKey, "Frame time, worst", MetricKind.Other, Units.Milliseconds, SourceName, MetricRole.FrameTimeMax),
        new("frames/gpubusy", DeviceKey, "GPU busy per frame", MetricKind.Other, Units.Milliseconds, SourceName),
        new("frames/latency", DeviceKey, "Display latency", MetricKind.Other, Units.Milliseconds, SourceName),
    ];

    /// <summary>A process chosen by the user or by game detection; null = found out from what is in front.</summary>
    public int? FixedTarget { get; set; }
    /// <summary>The process whose frames were reported in the last poll.</summary>
    public int? CurrentTarget { get; private set; }
    public string? CurrentTargetName => CurrentTarget is { } pid ? NameOf(pid) is var name && name != Exited ? name : null : null;

    private volatile int _covers;
    /// <summary>Whether the game hides every window above it; null when PresentMon does not follow frames to the screen or does not run.</summary>
    public bool? Covers => !_capture.Running || _capture.Plain ? null : _covers == 1;

    public void Open() { }

    /// <summary>The name is looked up while the process lives: a recording ends with the game, and then it is too late to ask.</summary>
    internal void Follow(int? pid)
    {
        CurrentTarget = pid;
        if (pid is { } id) NameOf(id);
    }

    public void Poll(long tick, ReadingSink sink)
    {
        if (!_capture.Running) return;
        var frames = _capture.Drain(ref _cursor);
        long now = Stopwatch.GetTimestamp();
        double seconds = _lookedAt == 0 ? 1 : Math.Clamp((now - _lookedAt) / (double)Stopwatch.Frequency, 0.2, 10);
        _lookedAt = now;
        int? target = FixedTarget, before = CurrentTarget;
        if (target is null) lock (_target) target = _target.Look(Counts(frames), Front(), seconds, Recording);
        Follow(target);
        if (Recording && before is not null && target is not null && before != target) TargetReplaced?.Invoke(PresentMonCapture.NowQpcMs());
        if (target is null) { _covers = 0; return; }
        var mine = frames.Where(f => f.ProcessId == target).ToList();
        if (mine.Count == 0) { sink.Add(0, 0.0); return; } // the target presented nothing during this period: a real 0 FPS
        _covers = mine.Count(f => f.Exclusive) * 2 > mine.Count ? 1 : 0;
        var times = mine.Select(f => f.FrameTimeMs).ToArray();
        // FPS over the frames that arrived in this period: 1000 / mean frame time.
        sink.Add(0, 1000 / times.Average());
        sink.Add(1, times.Average());
        sink.Add(2, times.Max());
        var gpu = mine.Select(f => f.GpuBusyMs).Where(double.IsFinite).ToArray();
        if (gpu.Length > 0) sink.Add(3, gpu.Average());
        var latency = mine.Select(f => f.DisplayLatencyMs).Where(double.IsFinite).ToArray();
        if (latency.Length > 0) sink.Add(4, latency.Average());
    }

    private Dictionary<int, int> Counts(List<PresentFrame> frames) =>
        frames.Where(f => f.ProcessId != Environment.ProcessId && !IsSystem(f.ProcessId)).GroupBy(f => f.ProcessId).ToDictionary(g => g.Key, g => g.Count());

    private static int? Front() => GetForegroundWindow() is var window && window != IntPtr.Zero && GetWindowThreadProcessId(window, out int pid) != 0 ? pid : null;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);

    private bool IsSystem(int pid) => NameOf(pid) is "dwm" or "explorer" or "Idle" or "System" or Exited;

    public string NameOf(int pid)
    {
        if (_names.TryGetValue(pid, out string? name)) return name;
        try { using var p = Process.GetProcessById(pid); name = ProgramNames.Game(pid, p.ProcessName); }
        catch (Exception) { return Exited; }
        if (_names.Count > 500) _names.Clear();
        _names[pid] = name;
        return name;
    }

    public void Dispose() { }
}
