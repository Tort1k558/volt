using Volt.Core.Model;

namespace Volt.Core.Analysis;

/// <summary>How hot the PC was and whether it had work to do at that time. NaN = not measured.</summary>
/// <param name="Gpu">Hottest point of the graphics card, or its ordinary temperature when that is all it reports.</param>
/// <param name="Minutes">Time looked at; 0 = only this moment.</param>
public sealed record HeatReport(double Cpu, double Gpu, double CpuLoad, double GpuLoad, double Minutes)
{
    /// <summary>A single peak of a second is normal for processors; only what lasts counts.</summary>
    private const long HeatWindowMs = 10_000, LoadWindowMs = 30_000;

    /// <summary>
    /// hot, none, idle, partly or fine. An idle PC is always cool, which says nothing about a game. "Fine" is said only when
    /// both temperatures are known.
    /// </summary>
    public string Verdict => Cpu >= 90 || Gpu >= 100 ? "hot"
        : double.IsNaN(Cpu) && double.IsNaN(Gpu) ? "none"
        : !(CpuLoad >= 60 || GpuLoad >= 60) ? "idle"
        : double.IsNaN(Cpu) || double.IsNaN(Gpu) ? "partly" : "fine";

    public static HeatReport Of(SessionData data)
    {
        double Highest(MetricRole role, long window) => data.Series.Where(s => s.Metric.Role == role).Select(s => Lasting(s, window)).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max();
        double gpu = Highest(MetricRole.GpuHotspot, HeatWindowMs);
        if (double.IsNaN(gpu)) gpu = Highest(MetricRole.GpuTemperature, HeatWindowMs);
        var t = data.FrameOffsetsMs;
        return new(Highest(MetricRole.CpuTemperature, HeatWindowMs), gpu, Highest(MetricRole.CpuLoadTotal, LoadWindowMs), Highest(MetricRole.GpuLoad, LoadWindowMs), t.Length > 1 ? (t[^1] - t[0]) / 60_000.0 : 0);
    }

    /// <summary>Highest average over the window; NaN when the series never covers one.</summary>
    private static double Lasting(Series s, long window)
    {
        double best = double.NaN, sum = 0;
        int count = 0;
        for (int from = 0, to = 0; to < s.Count; to++)
        {
            if (s.S[to] == SampleStatus.Ok && double.IsFinite(s.V[to])) { sum += s.V[to]; count++; }
            // After this the window is [from, to] and just covers the time asked for.
            while (s.T[to] - s.T[from] > window)
            {
                if (s.S[from] == SampleStatus.Ok && double.IsFinite(s.V[from])) { sum -= s.V[from]; count--; }
                from++;
            }
            if (s.T[to] - s.T[0] >= window && count > 0 && !(sum / count <= best)) best = sum / count;
        }
        return best;
    }
}
