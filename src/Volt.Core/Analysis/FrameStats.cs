namespace Volt.Core.Analysis;

/// <summary>
/// Frame pacing statistics with published formulas:
/// average FPS = 1000 / mean frame time; "1 % low" = 1000 / 99th percentile of frame time;
/// "0.1 % low" = 1000 / 99.9th percentile; a stutter is a frame at least 2.5 × the median frame time and at least 40 ms.
/// Percentiles use the nearest-rank method.
/// </summary>
public readonly record struct FrameStatistics(int Frames, double DurationSeconds, double AverageFps, double Low1Fps, double Low01Fps,
    double MedianMs, double P99Ms, double MaxMs, int Stutters)
{
    public bool HasData => Frames > 0;
}

public static class FrameStats
{
    public const double StutterFactor = 2.5;
    public const double StutterMinMs = 40;

    public static FrameStatistics Compute(IReadOnlyList<double> frameTimesMs)
    {
        if (frameTimesMs.Count == 0) return default;
        var sorted = frameTimesMs.Where(t => t > 0 && double.IsFinite(t)).Order().ToArray();
        if (sorted.Length == 0) return default;
        double sum = sorted.Sum();
        double median = Percentile(sorted, 50);
        double p99 = Percentile(sorted, 99), p999 = Percentile(sorted, 99.9);
        double threshold = Math.Max(median * StutterFactor, StutterMinMs);
        int stutters = frameTimesMs.Count(t => t >= threshold);
        return new FrameStatistics(sorted.Length, sum / 1000, 1000 * sorted.Length / sum, 1000 / p99, 1000 / p999, median, p99, sorted[^1], stutters);
    }

    /// <summary>Percentiles used for the frame-time distribution chart (denser near the slow tail).</summary>
    public static readonly double[] CurvePercentiles =
        [.. Enumerable.Range(0, 90).Select(i => (double)i), .. Enumerable.Range(0, 90).Select(i => 90 + i * 0.1), 99.1, 99.3, 99.5, 99.7, 99.9];

    /// <summary>Frame time at each of <see cref="CurvePercentiles"/>; empty when there are no frames.</summary>
    public static double[] PercentileCurve(IReadOnlyList<double> frameTimesMs)
    {
        var sorted = frameTimesMs.Where(t => t > 0 && double.IsFinite(t)).Order().ToArray();
        return sorted.Length == 0 ? [] : CurvePercentiles.Select(p => Percentile(sorted, Math.Max(p, 0.0001))).ToArray();
    }

    /// <summary>Nearest-rank percentile of an ascending array.</summary>
    public static double Percentile(double[] sorted, double percent)
    {
        if (sorted.Length == 0) return double.NaN;
        int rank = (int)Math.Ceiling(percent / 100 * sorted.Length);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }

    /// <summary>
    /// Groups stutter frames that are less than a second apart into events (rule "frame-stutter" v1).
    /// Facts: number of stutter frames, worst frame time and the session's median frame time.
    /// </summary>
    public static List<Model.SessionEvent> StutterEvents(IReadOnlyList<double> offsetsMs, IReadOnlyList<double> frameTimesMs)
    {
        var events = new List<Model.SessionEvent>();
        if (frameTimesMs.Count < 30) return events;
        var sorted = frameTimesMs.Order().ToArray();
        double median = Percentile(sorted, 50);
        double threshold = Math.Max(median * StutterFactor, StutterMinMs);
        Model.SessionEvent? current = null;
        int count = 0;
        double worst = 0;
        void Close()
        {
            if (current is null) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            current.Facts["frames"] = count.ToString(inv);
            current.Facts["worstMs"] = worst.ToString("0", inv);
            current.Facts["medianMs"] = median.ToString("0.0", inv);
            events.Add(current);
            current = null;
        }
        for (int i = 0; i < frameTimesMs.Count; i++)
        {
            if (frameTimesMs[i] < threshold) continue;
            long t = (long)offsetsMs[i];
            if (current is not null && t - current.EndMs > 1000) Close();
            if (current is null)
            {
                current = new Model.SessionEvent { Kind = Model.EventKind.Rule, RuleId = "frame-stutter", RuleVersion = 1, Severity = Model.Severity.Warning, DeviceKey = "frames", StartMs = t, EndMs = t };
                count = 0;
                worst = 0;
            }
            current.EndMs = t;
            count++;
            worst = Math.Max(worst, frameTimesMs[i]);
        }
        Close();
        return events;
    }

    /// <summary>Indexes of frames that count as stutters, for marking them on a chart.</summary>
    public static List<int> StutterIndexes(IReadOnlyList<double> frameTimesMs)
    {
        if (frameTimesMs.Count == 0) return [];
        var sorted = frameTimesMs.Order().ToArray();
        double threshold = Math.Max(Percentile(sorted, 50) * StutterFactor, StutterMinMs);
        var list = new List<int>();
        for (int i = 0; i < frameTimesMs.Count; i++) if (frameTimesMs[i] >= threshold) list.Add(i);
        return list;
    }
}
