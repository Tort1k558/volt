using System.Globalization;
using Volt.Core.Model;

namespace Volt.Core.Analysis;

public readonly record struct GameRunPoint(long Id, DateTime StartedUtc, double Seconds, double AverageFps, double Low1Fps);

/// <param name="Measure">"avg" or "low1".</param>
/// <param name="Before">Median of the runs before.</param>
/// <param name="After">Median of all runs since then.</param>
public sealed record GameShift(string Measure, double Before, double After, IReadOnlyList<GameRunPoint> RunsBefore, IReadOnlyList<GameRunPoint> RunsAfter)
{
    public double Change => After / Before - 1;
    public bool Worse => After < Before;
    public DateTime SinceUtc => RunsAfter[0].StartedUtc;
}

/// <summary>
/// Notices that a game has been running differently for some time. One run against the one before says nothing: the same
/// game gives other frame rates in every place. A lasting change must stand out from the scatter of the runs themselves.
/// </summary>
public static class GameShifts
{
    public const double ShortestSeconds = 180;
    public const int FewestBefore = 4, FewestAfter = 3, MostBefore = 8, Looked = 24;

    public static List<GameRunPoint> Usable(IEnumerable<GameRunPoint> runs) =>
        runs.Where(r => r.Seconds >= ShortestSeconds && r.AverageFps > 0 && r.Low1Fps > 0).OrderBy(r => r.StartedUtc).TakeLast(Looked).ToList();

    public static GameShift? Find(IEnumerable<GameRunPoint> runs)
    {
        var usable = Usable(runs);
        return Find(usable, "avg", r => r.AverageFps, 0.10, 4) ?? Find(usable, "low1", r => r.Low1Fps, 0.15, 5);
    }

    /// <summary>
    /// The threshold comes from a simulation: with it, 20 runs of an unchanged game raise a false alarm in 1 to 4 of 100
    /// cases, for a scatter between 5 and 20 %. The simple rule "four before, three after, 10 % apart" did so in 38.
    /// </summary>
    private static GameShift? Find(List<GameRunPoint> runs, string measure, Func<GameRunPoint, double> value, double smallest, double threshold)
    {
        (double Score, int Freedom, int At)? best = null;
        double[] log = runs.Select(r => Math.Log(value(r))).ToArray();
        for (int k = FewestBefore; k <= runs.Count - FewestAfter; k++)
        {
            double[] before = log[Math.Max(0, k - MostBefore)..k], after = log[k..];
            if (Math.Abs(Math.Exp(Median(after) - Median(before)) - 1) < smallest) continue;
            double a = before.Average(), b = after.Average();
            int freedom = before.Length + after.Length - 2;
            double scatter = Math.Max(0.02, Math.Sqrt((before.Sum(x => (x - a) * (x - a)) + after.Sum(x => (x - b) * (x - b))) / freedom));
            double score = Math.Abs(a - b) / (scatter * Math.Sqrt(1.0 / before.Length + 1.0 / after.Length));
            if (best is null || score > best.Value.Score) best = (score, freedom, k);
        }
        if (best is not { } found || found.Score < threshold + 6.0 / found.Freedom) return null;
        var old = runs.GetRange(Math.Max(0, found.At - MostBefore), Math.Min(found.At, MostBefore));
        var now = runs.GetRange(found.At, runs.Count - found.At);
        return new(measure, Median(old.Select(value)), Median(now.Select(value)), old, now);
    }

    internal static double Median(IEnumerable<double> values)
    {
        var v = values.Where(double.IsFinite).Order().ToArray();
        return v.Length == 0 ? double.NaN : v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2;
    }

    /// <summary>What differs between two snapshots, those that can change a frame rate first; other drivers last.</summary>
    public static List<ConfigChange> Changes(ConfigSnapshot? before, ConfigSnapshot? after)
    {
        if (before is null || after is null) return [];
        var list = new List<ConfigChange>();
        RunConditions a = before.Conditions, b = after.Conditions;
        static string Display(RunConditions c) => c.DisplayWidth > 0 ? string.Create(CultureInfo.InvariantCulture, $"{c.DisplayWidth}×{c.DisplayHeight}, {c.DisplayRefreshHz} Hz") : "";
        if (Display(a) is { Length: > 0 } was && Display(b) is { Length: > 0 } now && was != now) list.Add(new("display", "", was, now));
        if (a.PowerPlan.Length > 0 && b.PowerPlan.Length > 0 && a.PowerPlan != b.PowerPlan) list.Add(new("power", "", a.PowerPlan, b.PowerPlan));
        if (a.OnAcPower is { } mains && b.OnAcPower is { } still && mains != still) list.Add(new(still ? "mains" : "battery", "", "", ""));
        string[] order = ["gpudriver", "memory", "gpu", "cpu", "bios", "board", "os", "disk", "driver"];
        return [.. list, .. ConfigHistory.Compare(before, after).OrderBy(c => Array.IndexOf(order, c.Category))];
    }

    public static readonly MetricRole[] Measured =
        [MetricRole.GpuLoad, MetricRole.GpuFrequency, MetricRole.GpuTemperature, MetricRole.GpuMemoryUsed, MetricRole.CpuLoadTotal, MetricRole.CpuFrequency, MetricRole.CpuTemperature, MetricRole.RamUsed, MetricRole.CommitPercent];

    /// <summary>Medians of the averages of several runs; a role no run has measured is NaN.</summary>
    public static Dictionary<MetricRole, double> Typical(IReadOnlyCollection<IReadOnlyDictionary<MetricRole, double>> runs) =>
        Measured.ToDictionary(r => r, r => Median(runs.Where(x => x.ContainsKey(r)).Select(x => x[r])));

    /// <summary>
    /// What the measurements point to when a game became slower: memory (Windows had none left to give), gpuclock, cpuclock
    /// (the part ran slower), gpuwaits (the card had less to do, so something else holds it up), picture (it worked just as
    /// hard for fewer frames) or unknown.
    /// </summary>
    public static string Points(IReadOnlyDictionary<MetricRole, double> before, IReadOnlyDictionary<MetricRole, double> after)
    {
        double B(MetricRole r) => before.GetValueOrDefault(r, double.NaN);
        double A(MetricRole r) => after.GetValueOrDefault(r, double.NaN);
        if (A(MetricRole.CommitPercent) >= 95 && B(MetricRole.CommitPercent) < 90) return "memory";
        if (A(MetricRole.GpuLoad) >= 80 && A(MetricRole.GpuFrequency) < B(MetricRole.GpuFrequency) * 0.92) return "gpuclock";
        if (A(MetricRole.CpuFrequency) < B(MetricRole.CpuFrequency) * 0.88) return "cpuclock";
        if (A(MetricRole.GpuLoad) <= B(MetricRole.GpuLoad) - 12) return "gpuwaits";
        if (A(MetricRole.GpuLoad) >= 85 && B(MetricRole.GpuLoad) >= 85 && Math.Abs(A(MetricRole.GpuFrequency) / B(MetricRole.GpuFrequency) - 1) <= 0.08) return "picture";
        return "unknown";
    }

    /// <summary>Measurements that differ enough to be worth showing.</summary>
    public static List<(MetricRole Role, double Before, double After)> Differences(IReadOnlyDictionary<MetricRole, double> before, IReadOnlyDictionary<MetricRole, double> after)
    {
        var list = new List<(MetricRole, double, double)>();
        foreach (var role in Measured)
        {
            double a = before.GetValueOrDefault(role, double.NaN), b = after.GetValueOrDefault(role, double.NaN);
            bool differs = role switch
            {
                MetricRole.GpuLoad or MetricRole.CpuLoadTotal or MetricRole.CommitPercent => Math.Abs(a - b) >= 10,
                MetricRole.GpuTemperature or MetricRole.CpuTemperature => Math.Abs(a - b) >= 7,
                MetricRole.GpuFrequency or MetricRole.CpuFrequency => Math.Abs(b / a - 1) >= 0.08,
                _ => Math.Abs(b / a - 1) >= 0.25,
            };
            if (differs) list.Add((role, a, b));
        }
        return list;
    }
}
