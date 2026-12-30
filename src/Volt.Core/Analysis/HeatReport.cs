using Volt.Core.Model;

namespace Volt.Core.Analysis;

/// <summary>How hot the PC was and whether it had work to do at that time. NaN = not measured.</summary>
/// <param name="Gpu">Hottest point of the graphics card, or its ordinary temperature when that is all it reports.</param>
/// <param name="Minutes">Time looked at; 0 = only this moment.</param>
public sealed record HeatReport(double Cpu, double Gpu, double CpuLoad, double GpuLoad, double Minutes)
{
    /// <summary>A single peak of a second is normal for processors; only what lasts counts.</summary>
    private const long HeatWindowMs = 10_000, LoadWindowMs = 30_000;

    /// <summary>What the processor usually has after it has rested for a while; NaN when it never did.</summary>
    public double CpuAtRest { get; init; } = double.NaN;

    /// <summary>What this very processor is made for; NaN when it is not known.</summary>
    public double CpuLimit { get; init; } = double.NaN;
    /// <summary>Ordinary temperature of the graphics card, and the highest it is allowed to have. Its hottest point has no such limit that Windows could be asked for.</summary>
    public double GpuCore { get; init; } = double.NaN;
    public double GpuLimit { get; init; } = double.NaN;
    /// <summary>So close to the limit the processor already slows down now and then.</summary>
    private const double Near = 2;

    /// <summary>
    /// restHot, hot, limit, none, idle, warm, partly or fine. "Limit" is a processor that has reached its own limit; the same 90 degrees are too
    /// much for one and nothing special for another. A PC without work should be cool, which says nothing about a game; when it is
    /// not, the cooler does not work. "Fine" is said only when both temperatures are known.
    /// </summary>
    public string Verdict => CpuAtRest >= 70 ? "restHot" : Gpu >= 100 || GpuCore >= GpuLimit - Near || double.IsNaN(CpuLimit) && Cpu >= 90 ? "hot"
        : Cpu >= CpuLimit - Near ? "limit"
        : double.IsNaN(Cpu) && double.IsNaN(Gpu) ? "none"
        : !(CpuLoad >= 60 || GpuLoad >= 60) ? Cpu >= 80 || Gpu >= 90 ? "warm" : "idle"
        : double.IsNaN(Cpu) || double.IsNaN(Gpu) ? "partly" : "fine";

    /// <param name="threads">Logical processors of the PC the data come from; 0 = this one.</param>
    public static HeatReport Of(SessionData data, int threads = 0)
    {
        double Highest(MetricRole role, long window) => data.Series.Where(s => s.Metric.Role == role).Select(s => Lasting(s, window)).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max();
        double gpu = Highest(MetricRole.GpuHotspot, HeatWindowMs);
        if (double.IsNaN(gpu)) gpu = Highest(MetricRole.GpuTemperature, HeatWindowMs);
        var t = data.FrameOffsetsMs;
        return new(Highest(MetricRole.CpuTemperature, HeatWindowMs), gpu, Highest(MetricRole.CpuLoadTotal, LoadWindowMs), Highest(MetricRole.GpuLoad, LoadWindowMs), t.Length > 1 ? (t[^1] - t[0]) / 60_000.0 : 0) { GpuCore = Highest(MetricRole.GpuTemperature, HeatWindowMs), CpuAtRest = AtRest(data, threads > 0 ? threads : Environment.ProcessorCount) };
    }

    /// <summary>Middle temperature of the processor while neither it nor a graphics card had work. The first minutes of each rest are left out: heat needs time to go.</summary>
    private static double AtRest(SessionData data, int threads)
    {
        // Less than one busy thread: a quarter of a processor with 16 cores are four of them at full speed, and they may be hot.
        double quiet = Math.Min(10, 100.0 / threads);
        const double quietCard = 25;
        const long cooling = 180_000, enough = 60_000;
        if (data.Series.FirstOrDefault(s => s.Metric.Role == MetricRole.CpuLoadTotal) is not { Count: > 1 } load) return double.NaN;
        var cards = data.Series.Where(s => s.Metric.Role == MetricRole.GpuLoad && s.Count > 0).ToList();
        var rests = new List<(long From, long To)>();
        long since = -1;
        for (int i = 0; i < load.Count; i++)
        {
            // A gap in the readings, for example sleep, ends a rest as well: nobody knows what happened then.
            bool rest = load.S[i] == SampleStatus.Ok && Around(load, i) < quiet && (i == 0 || load.T[i] - load.T[i - 1] <= 30_000)
                && !cards.Any(c => At(c, load.T[i]) >= quietCard);
            if (rest && since < 0) since = load.T[i];
            if (since >= 0 && (!rest || i == load.Count - 1))
            {
                long end = rest ? load.T[i] : load.T[i - 1];
                if (end - since >= cooling + enough) rests.Add((since + cooling, end));
                since = -1;
            }
        }
        if (rests.Count == 0) return double.NaN;
        return data.Series.Where(s => s.Metric.Role == MetricRole.CpuTemperature).Select(s =>
        {
            var v = Enumerable.Range(0, s.Count).Where(i => s.S[i] == SampleStatus.Ok && double.IsFinite(s.V[i]) && rests.Any(r => s.T[i] >= r.From && s.T[i] <= r.To)).Select(i => s.V[i]).Order().ToArray();
            return v.Length < 10 ? double.NaN : v[v.Length / 2];
        }).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max();
    }

    /// <summary>Average of the last half minute, so that a moment of work does not end a rest.</summary>
    private static double Around(Series s, int at)
    {
        double sum = 0;
        int count = 0;
        for (int i = at; i >= 0 && s.T[at] - s.T[i] <= LoadWindowMs; i--) if (s.S[i] == SampleStatus.Ok && double.IsFinite(s.V[i])) { sum += s.V[i]; count++; }
        return count == 0 ? double.NaN : sum / count;
    }

    /// <summary>The last value known at that time; NaN when there is none.</summary>
    private static double At(Series s, long time)
    {
        int i = Array.BinarySearch(s.T, time);
        if (i < 0) i = ~i - 1;
        return i >= 0 && s.S[i] == SampleStatus.Ok ? s.V[i] : double.NaN;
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
