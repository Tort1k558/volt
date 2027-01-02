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

    /// <summary>
    /// The wanted values in ascending order, in one array and sorted in place. After hours of playing there are millions of
    /// frames, and the usual chain of Where, Order and ToArray holds several copies of them at the same time.
    /// </summary>
    internal static double[] Ascending<T>(IReadOnlyList<T> items, Func<T, double> value, Func<double, bool> wanted)
    {
        var all = new double[items.Count];
        int n = 0;
        for (int i = 0; i < items.Count; i++) { double v = value(items[i]); if (wanted(v)) all[n++] = v; }
        if (n < all.Length) Array.Resize(ref all, n);
        Array.Sort(all);
        return all;
    }

    private static double[] Usable(IReadOnlyList<double> frameTimesMs) => Ascending(frameTimesMs, t => t, t => t > 0 && double.IsFinite(t));

    public static FrameStatistics Compute(IReadOnlyList<double> frameTimesMs)
    {
        if (frameTimesMs.Count == 0) return default;
        var sorted = Usable(frameTimesMs);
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
        [.. Enumerable.Range(0, 90).Select(i => (double)i), .. Enumerable.Range(0, 100).Select(i => Math.Round(90 + i * 0.1, 1))];

    /// <summary>Frame time at each of <see cref="CurvePercentiles"/>; empty when there are no frames.</summary>
    public static double[] PercentileCurve(IReadOnlyList<double> frameTimesMs)
    {
        var sorted = Usable(frameTimesMs);
        return sorted.Length == 0 ? [] : CurvePercentiles.Select(p => Percentile(sorted, Math.Max(p, 0.0001))).ToArray();
    }

    /// <summary>Nearest-rank percentile of an ascending array.</summary>
    public static double Percentile(double[] sorted, double percent)
    {
        if (sorted.Length == 0) return double.NaN;
        // 99.9 % of 1000 is 999, but a little more in binary; without the correction the slowest frame of all would be taken.
        int rank = (int)Math.Ceiling(percent / 100 * sorted.Length - 1e-7);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }

    /// <summary>
    /// "x % low" as other programs define it, for comparing numbers. CapFrameX "low average": 1000 / mean of the frame times at
    /// or above the percentile. MSI Afterburner, as the source of CapFrameX describes it: the frame time at which the slowest
    /// frames together make up x % of the time; a single long loading pause fills that share alone.
    /// </summary>
    public static (double CapFrameXAverage, double Afterburner) OtherLows(IReadOnlyList<double> frameTimesMs, double percent)
    {
        var sorted = Usable(frameTimesMs);
        if (sorted.Length == 0) return (double.NaN, double.NaN);
        double limit = Quantile(sorted, 1 - percent / 100), share = sorted.Sum() * percent / 100, sum = 0;
        int at = sorted.Length - 1;
        for (; at > 0; at--) if ((sum += sorted[at]) >= share) break;
        return (1000 / sorted.Where(t => t >= limit).Average(), 1000 / sorted[at]);
    }

    /// <summary>The estimate CapFrameX uses (MathNet, "R8"): between two values where the rank is not whole.</summary>
    private static double Quantile(double[] sorted, double p)
    {
        double h = (sorted.Length + 1 / 3.0) * p + 1 / 3.0;
        int k = (int)Math.Floor(h);
        return k < 1 ? sorted[0] : k >= sorted.Length ? sorted[^1] : sorted[k - 1] + (h - k) * (sorted[k] - sorted[k - 1]);
    }

    /// <summary>
    /// Groups stutter frames that are less than a second apart into events (rule "frame-stutter" v1).
    /// Facts: number of stutter frames, worst frame time and the session's median frame time.
    /// </summary>
    public static List<Model.SessionEvent> StutterEvents(IReadOnlyList<double> offsetsMs, IReadOnlyList<double> frameTimesMs)
    {
        var events = new List<Model.SessionEvent>();
        if (frameTimesMs.Count < 30) return events;
        var sorted = Ascending(frameTimesMs, t => t, _ => true);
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

    /// <summary>
    /// Generated frames are often handed over in one go: three after a millisecond each and the next one after thirteen. The average then
    /// counts all of them, while "1 % low" sees only the pauses. Whether frames are generated, PresentMon does not tell; the pattern can be seen.
    /// </summary>
    /// <returns>Frames in a bunch, 2 to 6; 0 when most frames do not come in bunches of one size.</returns>
    public static int Bunch(IReadOnlyList<double> frameTimesMs)
    {
        const int around = 60, fewest = 600, largest = 6;
        const double shortShare = 0.25, needed = 0.8;
        int n = frameTimesMs.Count;
        if (n < fewest) return 0;
        var frames = new int[largest + 1];
        double sum = 0, pause = 0;
        for (int i = 0; i < around; i++) sum += frameTimesMs[i];
        int run = -1; // short frames since the last long one; -1 when there was none or something else came between
        for (int i = 0; i < n; i++)
        {
            // Measured against the frames near by: the frame rate changes from place to place in a game.
            if (i >= around / 2 && i + around / 2 < n) sum += frameTimesMs[i + around / 2] - frameTimesMs[i - around / 2];
            double usual = sum / around, t = frameTimesMs[i];
            if (t > usual)
            {
                if (run is >= 1 and < largest) frames[run + 1] += run + 1;
                (run, pause) = (0, t);
            }
            else if (t > pause * shortShare) run = -1; // against the long frame: in large bunches the average itself is small
            else if (run >= 0) run++;
        }
        for (int size = 2; size <= largest; size++) if (frames[size] >= n * needed) return size;
        return 0;
    }

    /// <summary>
    /// Frames that took much longer than those around them and more than 16 ms: twice as long (felt when there are many), and 2.5 times as long
    /// (at 240 FPS a frame of 36 ms is plainly seen, although it is no stutter by the usual 40). Compared with the frames nearby and not with the
    /// whole recording: a menu or another game with its own frame rate is no jump.
    /// </summary>
    public static (int Twice, int Hitches) Jumps(IReadOnlyList<double> ms)
    {
        const int size = 60;
        int blocks = ms.Count / size;
        if (blocks == 0) return default;
        var usual = new double[blocks];
        var part = new double[size];
        for (int b = 0; b < blocks; b++)
        {
            for (int i = 0; i < size; i++) part[i] = ms[b * size + i];
            Array.Sort(part);
            usual[b] = part[size / 2];
        }
        int twice = 0, hitches = 0;
        for (int i = 0; i < ms.Count; i++)
        {
            if (!(ms[i] > 16)) continue;
            int b = Math.Min(i / size, blocks - 1);
            double near = Math.Max(usual[b], Math.Max(usual[Math.Max(0, b - 1)], usual[Math.Min(blocks - 1, b + 1)]));
            if (ms[i] >= near * 2) twice++;
            if (ms[i] >= near * StutterFactor) hitches++;
        }
        return (twice, hitches);
    }

    /// <summary>Indexes of frames that count as stutters, for marking them on a chart.</summary>
    public static List<int> StutterIndexes(IReadOnlyList<double> frameTimesMs)
    {
        if (frameTimesMs.Count == 0) return [];
        var sorted = Ascending(frameTimesMs, t => t, _ => true);
        double threshold = Math.Max(Percentile(sorted, 50) * StutterFactor, StutterMinMs);
        var list = new List<int>();
        for (int i = 0; i < frameTimesMs.Count; i++) if (frameTimesMs[i] >= threshold) list.Add(i);
        return list;
    }
}
