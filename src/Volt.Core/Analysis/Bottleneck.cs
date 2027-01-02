using Volt.Core.Diagnostics;
using Volt.Core.Model;

namespace Volt.Core.Analysis;

/// <summary>What held the frame rate back in one moment of a recording.</summary>
public enum Limiter
{
    Gpu, Cpu, CpuThread, VideoMemory, SystemMemory, Other,
    /// <summary>The graphics card was busy, but hardly with this game.</summary>
    GpuElsewhere,
    /// <summary>The processor was full, and much of it went to other programs.</summary>
    CpuElsewhere,
}

/// <summary>Share of the analysed time per limiter (0..1) and how many seconds were analysed.</summary>
public sealed record BottleneckResult(IReadOnlyDictionary<Limiter, double> Shares, double Seconds, Limiter Main)
{
    public bool HasData => Seconds > 0;
    /// <summary>The program that took most of the processor from the game; only for <see cref="Limiter.CpuElsewhere"/>.</summary>
    public string Program { get; init; } = "";
}

/// <summary>
/// Classifies every second of a recording under load. What works at its limit comes first: GPU at ≥ 95 % → the graphics card, or from 80 %
/// when its work fills the frames of the game, because the sensor is an average and lags behind. A card that has clocked down far and is
/// busy only for that reason, with frames that all take the same time, is held back by a frame limit;
/// (if the frames of the game themselves account for it: the sensor counts every program, and next to an AI model or a video
/// export it shows 99 % for a game that needs 2 %); total CPU ≥ 90 % → the processor, or the program that takes it; one thread of the game ≥ 90 % while the GPU waits (&lt; 85 %) → a single thread, unless the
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
        int next = 0, frame = 0;
        var gpu = data.FindByRole(MetricRole.GpuLoad);
        var cpu = data.FindByRole(MetricRole.CpuLoadTotal);
        var vramUsed = data.FindByRole(MetricRole.GpuMemoryUsed);
        var vramTotal = data.FindByRole(MetricRole.GpuMemoryTotal);
        var free = data.FindByRole(MetricRole.RamAvailable);
        var ram = data.FindByRole(MetricRole.RamTotal);
        var threads = data.Series.Where(s => s.Metric.Role == MetricRole.CpuLoadCore).ToList();
        var clock = data.FindByRole(MetricRole.GpuFrequency);
        var watts = data.FindByRole(MetricRole.GpuPower);
        double topClock = High(clock), topWatts = High(watts);
        bool steady = frames is not null && FrameCap.Steady(frames);
        var takers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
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
            double own = OwnGpuShare(frames, ref frame, t - Math.Max(1000, data.Info.PeriodMs), t);
            bool down = steady && clock is not null && SeriesRuns.At(clock, t) < topClock * 0.7 && !(watts is not null && SeriesRuns.At(watts, t) >= topWatts * 0.7);
            bool taken = known && game[next].OtherCpu >= 30 && game[next].OtherCpu >= game[next].GameCpu * 0.5;
            Limiter l =
                down ? Limiter.Other
                : g >= 95 && !(own < 0.8) || g >= 80 && own >= 0.9 ? Limiter.Gpu
                : c >= 90 ? taken ? Limiter.CpuElsewhere : Limiter.Cpu
                : maxThread >= (known ? 90 : 95) && g < 85 && !held ? Limiter.CpuThread
                : g >= 90 && own < 0.5 && !held ? Limiter.GpuElsewhere
                : vram >= 97 ? Limiter.VideoMemory
                : left < 5 ? Limiter.SystemMemory
                : Limiter.Other;
            counts[l]++;
            if (l == Limiter.CpuElsewhere && game[next].TopName is { Length: > 0 } taker) takers[taker] = takers.GetValueOrDefault(taker) + 1;
            total++;
        }
        if (total == 0) return new BottleneckResult(counts.ToDictionary(kv => kv.Key, _ => 0.0), 0, Limiter.Other);
        var shares = counts.ToDictionary(kv => kv.Key, kv => kv.Value / (double)total);
        var main = shares.OrderByDescending(kv => kv.Value).First().Key;
        return new BottleneckResult(shares, total * (data.Info.PeriodMs / 1000.0), main) { Program = takers.Count == 0 ? "" : takers.MaxBy(x => x.Value).Key };
    }

    /// <summary>What it reached for a while, without single peaks; NaN when it was not measured.</summary>
    private static double High(Series? s)
    {
        if (s is null) return double.NaN;
        var v = Enumerable.Range(0, s.Count).Where(i => s.S[i] == SampleStatus.Ok && double.IsFinite(s.V[i])).Select(i => s.V[i]).Order().ToArray();
        return v.Length == 0 ? double.NaN : v[(int)(v.Length * 0.98)];
    }

    /// <summary>Share of the time from..to in which the graphics card worked on frames of the game; NaN when that was not measured.</summary>
    private static double OwnGpuShare(IReadOnlyList<FrameTiming>? frames, ref int at, double from, double to)
    {
        if (frames is null) return double.NaN;
        while (at < frames.Count && frames[at].OffsetMs < from) at++;
        double gpu = 0, time = 0;
        for (int i = at; i < frames.Count && frames[i].OffsetMs < to; i++)
            if (double.IsFinite(frames[i].GpuMs)) { gpu += frames[i].GpuMs; time += frames[i].FrameMs; }
        return time >= (to - from) * 0.5 ? gpu / time : double.NaN;
    }
}
