using System.Diagnostics;
using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Core.Sampling;

namespace Volt.Windows.Frames;

/// <summary>
/// Frame rate as sensor metrics: FPS, average and worst frame time, GPU busy time and display latency of the
/// application that presents the most frames (or of a chosen process), computed per polling period from PresentMon.
/// </summary>
public sealed class FrameSource : ISensorSource
{
    public const string DeviceKey = "frames";
    public const string SourceName = "PresentMon";
    private const string Exited = "<exited>";
    private readonly PresentMonCapture _capture;
    private readonly Dictionary<int, string> _names = [];
    private long _cursor;

    public FrameSource(PresentMonCapture capture) => _capture = capture;

    public string Name => SourceName;
    public SourceStatus Status => PresentMonCapture.Locate() is null
        ? new SourceStatus(Name, SourceHealth.Limited, "source.frames.missing")
        : new SourceStatus(Name, SourceHealth.Ok, "source.frames.ok");
    public IReadOnlyList<DeviceInfo> Devices { get; } = [new DeviceInfo(DeviceKey, DeviceKind.Frames, "Frames")];
    public IReadOnlyList<MetricInfo> Metrics { get; } =
    [
        new("frames/fps", DeviceKey, "Frame rate", MetricKind.Other, Units.Fps, SourceName, MetricRole.Fps),
        new("frames/frametime", DeviceKey, "Frame time, average", MetricKind.Other, Units.Milliseconds, SourceName, MetricRole.FrameTime),
        new("frames/frametime.max", DeviceKey, "Frame time, worst", MetricKind.Other, Units.Milliseconds, SourceName, MetricRole.FrameTimeMax),
        new("frames/gpubusy", DeviceKey, "GPU busy per frame", MetricKind.Other, Units.Milliseconds, SourceName),
        new("frames/latency", DeviceKey, "Display latency", MetricKind.Other, Units.Milliseconds, SourceName),
    ];

    /// <summary>A process chosen by the user or by game detection; null = the busiest presenting process.</summary>
    public int? FixedTarget { get; set; }
    /// <summary>The process whose frames were reported in the last poll.</summary>
    public int? CurrentTarget { get; private set; }
    public string? CurrentTargetName => CurrentTarget is { } pid ? NameOf(pid) is var name && name != Exited ? name : null : null;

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
        int? target = FixedTarget ?? Busiest(frames);
        Follow(target);
        if (target is null) return;
        var mine = frames.Where(f => f.ProcessId == target).ToList();
        if (mine.Count == 0) { sink.Add(0, 0.0); return; } // the target presented nothing during this period: a real 0 FPS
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

    private int? Busiest(List<PresentFrame> frames)
    {
        int self = Environment.ProcessId;
        return frames.Where(f => f.ProcessId != self && !IsSystem(f.ProcessId))
            .GroupBy(f => f.ProcessId).OrderByDescending(g => g.Count()).Select(g => (int?)g.Key).FirstOrDefault();
    }

    private bool IsSystem(int pid) => NameOf(pid) is "dwm" or "explorer" or "Idle" or "System" or Exited;

    public string NameOf(int pid)
    {
        if (_names.TryGetValue(pid, out string? name)) return name;
        try { using var p = Process.GetProcessById(pid); name = p.ProcessName; }
        catch (Exception) { return Exited; }
        if (_names.Count > 500) _names.Clear();
        _names[pid] = name;
        return name;
    }

    public void Dispose() { }
}
