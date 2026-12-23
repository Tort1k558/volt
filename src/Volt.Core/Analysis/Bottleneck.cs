using Volt.Core.Diagnostics;
using Volt.Core.Model;

namespace Volt.Core.Analysis;

/// <summary>What held the frame rate back in one moment of a recording.</summary>
public enum Limiter { Gpu, Cpu, CpuThread, VideoMemory, SystemMemory, Other }

/// <summary>Share of the analysed time per limiter (0..1) and how many seconds were analysed.</summary>
public sealed record BottleneckResult(IReadOnlyDictionary<Limiter, double> Shares, double Seconds, Limiter Main)
{
    public bool HasData => Seconds > 0;
}

/// <summary>
/// Classifies every second of a recording under load. What works at its limit comes first: GPU at ≥ 95 % → the graphics card;
/// total CPU ≥ 90 % → the processor; one thread of the game ≥ 90 % while the GPU waits (&lt; 85 %) → a single thread, unless the
/// game holds the frame rate itself (<see cref="FrameCap"/>). Only when neither is busy can full memory be the reason: video
/// memory ≥ 97 %, or less than 5 % of the RAM free. Many games fill video memory just in case, and memory that is merely
/// promised to programs slows nothing down. Otherwise something else (frame cap, V-Sync, engine, disk).
/// Only moments with real load (GPU ≥ 30 % or CPU ≥ 30 %) count, so menus and idle time do not dilute the result.
/// </summary>
public static class BottleneckAnalyzer
{
    public static BottleneckResult Analyze(SessionData data, IReadOnlyList<FrameTiming>? frames = null, IReadOnlyList<ActivitySample>? activity = null)
    {
        bool held = frames is not null && FrameCap.Held(frames, activity ?? []);
        var game = activity ?? [];
        int next = 0;
        var gpu = data.FindByRole(MetricRole.GpuLoad);
        var cpu = data.FindByRole(MetricRole.CpuLoadTotal);
        var vramUsed = data.FindByRole(MetricRole.GpuMemoryUsed);
        var vramTotal = data.FindByRole(MetricRole.GpuMemoryTotal);
        var free = data.FindByRole(MetricRole.RamAvailable);
        var ram = data.FindByRole(MetricRole.RamTotal);
        var threads = data.Series.Where(s => s.Metric.Role == MetricRole.CpuLoadCore).ToList();
        var counts = Enum.GetValues<Limiter>().ToDictionary(l => l, _ => 0);
        int total = 0;
        if (gpu is null || cpu is null) return new BottleneckResult(counts.ToDictionary(kv => kv.Key, _ => 0.0), 0, Limiter.Other);

        for (int i = 0; i < gpu.Count; i++)
        {
            if (gpu.S[i] != SampleStatus.Ok) continue;
            long t = gpu.T[i];
            double g = gpu.V[i], c = SeriesRuns.At(cpu, t);
            if (double.IsNaN(c) || (g < 30 && c < 30)) continue;
            double vram = vramUsed is not null && vramTotal is not null ? SeriesRuns.At(vramUsed, t) / SeriesRuns.At(vramTotal, t) * 100 : double.NaN;
            double left = free is not null && ram is not null ? SeriesRuns.At(free, t) / SeriesRuns.At(ram, t) * 100 : double.NaN;
            // The game's own threads when they were recorded: another program may be the one that fills a processor.
            while (next < game.Count && game[next].OffsetMs < t) next++;
            bool known = next < game.Count && game[next].OffsetMs - t <= 2500;
            double maxThread = known ? game[next].GameThread
                : threads.Count == 0 ? double.NaN : threads.Select(s => SeriesRuns.At(s, t)).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max();
            Limiter l =
                g >= 95 ? Limiter.Gpu
                : c >= 90 ? Limiter.Cpu
                : maxThread >= (known ? 90 : 95) && g < 85 && !held ? Limiter.CpuThread
                : vram >= 97 ? Limiter.VideoMemory
                : left < 5 ? Limiter.SystemMemory
                : Limiter.Other;
            counts[l]++;
            total++;
        }
        if (total == 0) return new BottleneckResult(counts.ToDictionary(kv => kv.Key, _ => 0.0), 0, Limiter.Other);
        var shares = counts.ToDictionary(kv => kv.Key, kv => kv.Value / (double)total);
        var main = shares.OrderByDescending(kv => kv.Value).First().Key;
        return new BottleneckResult(shares, total * (data.Info.PeriodMs / 1000.0), main);
    }
}
