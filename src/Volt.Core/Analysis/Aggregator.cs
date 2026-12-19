using Volt.Core.Model;

namespace Volt.Core.Analysis;

public readonly record struct TimeRange(long FromMs, long ToMs)
{
    public long LengthMs => Math.Max(0, ToMs - FromMs);
    public bool Contains(long t) => t >= FromMs && t <= ToMs;
    public static TimeRange Whole(SessionData data) => new(0, Math.Max(data.Info.DurationMs, data.FrameOffsetsMs.Length > 0 ? data.FrameOffsetsMs[^1] : 0));
}

/// <param name="Coverage">Share of expected samples that carried a valid value, 0..1.</param>
public readonly record struct SeriesStats(int OkCount, int TotalCount, double Min, double Avg, double Max, double Coverage)
{
    public bool HasData => OkCount > 0;
    public static readonly SeriesStats Empty = new(0, 0, double.NaN, double.NaN, double.NaN, 0);
}

public static class Aggregator
{
    /// <summary>
    /// Statistics over valid samples inside the range. The average is the plain mean of samples;
    /// missing samples are skipped, never counted as zero.
    /// </summary>
    public static SeriesStats Compute(Series series, TimeRange range, int periodMs)
    {
        int ok = 0, total = 0;
        double min = double.NaN, max = double.NaN, sum = 0;
        int start = LowerBound(series.T, range.FromMs);
        for (int i = start; i < series.T.Length && series.T[i] <= range.ToMs; i++)
        {
            total++;
            double v = series.V[i];
            if (series.S[i] != SampleStatus.Ok || double.IsNaN(v)) continue;
            ok++;
            sum += v;
            if (double.IsNaN(min) || v < min) min = v;
            if (double.IsNaN(max) || v > max) max = v;
        }

        long step = Math.Max(periodMs, series.Metric.IntervalSeconds * 1000);
        long expected = step > 0 ? range.LengthMs / step + 1 : total;
        double coverage = expected <= 0 ? 0 : Math.Min(1.0, (double)ok / expected);
        return new SeriesStats(ok, total, min, ok > 0 ? sum / ok : double.NaN, max, coverage);
    }

    /// <summary>Share of expected frames that were actually recorded inside the range.</summary>
    public static double FrameCoverage(long[] frameOffsetsMs, TimeRange range, int periodMs)
    {
        if (periodMs <= 0 || range.LengthMs <= 0) return frameOffsetsMs.Length > 0 ? 1 : 0;
        int start = LowerBound(frameOffsetsMs, range.FromMs);
        int count = 0;
        for (int i = start; i < frameOffsetsMs.Length && frameOffsetsMs[i] <= range.ToMs; i++) count++;
        long expected = range.LengthMs / periodMs + 1;
        return Math.Min(1.0, (double)count / expected);
    }

    /// <summary>Index of the first element that is not less than <paramref name="value"/>.</summary>
    public static int LowerBound(long[] sorted, long value)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (sorted[mid] < value) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}

/// <summary>Reduces a long series to a drawable number of points without losing peaks or hiding gaps.</summary>
public static class Decimator
{
    /// <summary>
    /// Returns points for the range. Every pixel bucket keeps its first, minimum, maximum and last sample.
    /// A NaN point is emitted wherever the line must break: a non-valid sample or neighbours further apart
    /// than <paramref name="maxGapMs"/>.
    /// </summary>
    public static (double[] X, double[] Y) MinMax(long[] t, double[] v, long fromMs, long toMs, int buckets, long maxGapMs)
    {
        var xs = new List<double>(buckets * 4 + 8);
        var ys = new List<double>(buckets * 4 + 8);
        if (t.Length == 0 || toMs <= fromMs || buckets <= 0) return ([], []);

        // One point outside each edge keeps the line running to the border of the plot.
        int lo = Math.Max(0, Aggregator.LowerBound(t, fromMs) - 1);
        int hi = Math.Min(t.Length - 1, Aggregator.LowerBound(t, toMs + 1));
        double width = (double)(toMs - fromMs) / buckets;

        long bucket = long.MinValue;
        bool has = false, prevValid = false;
        long prevT = 0, firstT = 0, lastT = 0, minT = 0, maxT = 0;
        double firstV = 0, lastV = 0, minV = 0, maxV = 0;
        Span<(long T, double V)> pts = stackalloc (long, double)[4];

        void Flush(Span<(long T, double V)> buffer)
        {
            if (!has) return;
            buffer[0] = (firstT, firstV);
            buffer[1] = (minT, minV);
            buffer[2] = (maxT, maxV);
            buffer[3] = (lastT, lastV);
            buffer.Sort((a, b) => a.T.CompareTo(b.T));
            long last = long.MinValue;
            foreach (var p in buffer)
            {
                if (p.T == last) continue;
                xs.Add(p.T);
                ys.Add(p.V);
                last = p.T;
            }
            has = false;
        }

        for (int i = lo; i <= hi; i++)
        {
            bool valid = !double.IsNaN(v[i]);
            if (!valid || (prevValid && t[i] - prevT > maxGapMs))
            {
                Flush(pts);
                if (xs.Count > 0 && !double.IsNaN(ys[^1]))
                {
                    xs.Add(t[i]);
                    ys.Add(double.NaN);
                }
                bucket = long.MinValue;
                if (!valid)
                {
                    prevValid = false;
                    continue;
                }
            }

            long b = (long)Math.Floor((t[i] - fromMs) / width);
            if (b != bucket)
            {
                Flush(pts);
                bucket = b;
            }

            if (!has)
            {
                has = true;
                firstT = lastT = minT = maxT = t[i];
                firstV = lastV = minV = maxV = v[i];
            }
            else
            {
                lastT = t[i];
                lastV = v[i];
                if (v[i] < minV) { minV = v[i]; minT = t[i]; }
                if (v[i] > maxV) { maxV = v[i]; maxT = t[i]; }
            }
            prevValid = true;
            prevT = t[i];
        }
        Flush(pts);
        return (xs.ToArray(), ys.ToArray());
    }
}
