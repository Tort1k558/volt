namespace Volt.Core.Analysis;

public enum RunOutcome
{
    /// <summary>Too little was recorded to say anything.</summary>
    Short,
    /// <summary>Only one of the two looks as if frames were generated: their FPS count different things.</summary>
    Generated,
    Same,
    Better,
    Worse,
    /// <summary>More frames but less smooth, or the other way round.</summary>
    Mixed,
}

/// <summary>Changes and limits are shares: 0.05 = 5 %. A change that does not exceed its limit counts as none.</summary>
public sealed record RunComparison(RunOutcome Outcome, double Average, double AverageLimit, double Low1, double Low1Limit)
{
    public int AverageSign => Math.Abs(Average) > AverageLimit ? Math.Sign(Average) : 0;
    public int Low1Sign => Math.Abs(Low1) > Low1Limit ? Math.Sign(Low1) : 0;
}

/// <summary>
/// Which of two runs was better. A table of seven numbers leaves that to the reader, and most of them take every difference for
/// real. Here a difference has to be larger than what the frame rate does by itself within the two recordings.
/// </summary>
public static class RunVerdict
{
    /// <summary>Smaller differences are never called one, however steady the game is.</summary>
    public const double Least = 0.03;
    public const double LeastSeconds = 20;
    private const int LeastFrames = 200, Pieces = 10;

    /// <param name="a">Frame times of the first run in milliseconds, in the order they came.</param>
    public static RunComparison Judge(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        var (sa, sb) = (FrameStats.Compute(a), FrameStats.Compute(b));
        if (!Enough(sa) || !Enough(sb)) return new(RunOutcome.Short, double.NaN, double.NaN, double.NaN, double.NaN);
        double average = sb.AverageFps / sa.AverageFps - 1, low = sb.Low1Fps / sa.Low1Fps - 1;
        var (averageA, lowA) = Scatter(a, sa.DurationSeconds);
        var (averageB, lowB) = Scatter(b, sb.DurationSeconds);
        double Limit(double x, double y) => Math.Max(Least, 2 * Math.Sqrt(x * x + y * y));
        var result = new RunComparison(RunOutcome.Same, average, Limit(averageA, averageB), low, Limit(lowA, lowB));
        int bunch = FrameStats.Bunch(a);
        if (bunch != FrameStats.Bunch(b)) return result with { Outcome = RunOutcome.Generated };
        // In bunches "1 % low" shows only the pauses between them.
        int first = result.AverageSign, second = bunch > 0 ? 0 : result.Low1Sign;
        return result with
        {
            Outcome = first * second < 0 ? RunOutcome.Mixed : first + second > 0 ? RunOutcome.Better : first + second < 0 ? RunOutcome.Worse : RunOutcome.Same,
        };
    }

    private static bool Enough(FrameStatistics s) => s.Frames >= LeastFrames && s.DurationSeconds >= LeastSeconds;

    /// <summary>Uncertainty of the average and of "1 % low", as shares, from how much ten parts of the run differ.</summary>
    private static (double Average, double Low1) Scatter(IReadOnlyList<double> frames, double seconds)
    {
        double part = seconds * 1000 / Pieces, sum = 0;
        var (averages, lows, piece) = (new List<double>(), new List<double>(), new List<double>());
        void Close()
        {
            if (FrameStats.Compute(piece) is { HasData: true } s) { averages.Add(s.AverageFps); lows.Add(s.Low1Fps); }
            piece.Clear();
            sum = 0;
        }
        foreach (double ms in frames)
        {
            if (!(ms > 0) || !double.IsFinite(ms)) continue;
            piece.Add(ms);
            if ((sum += ms) >= part) Close();
        }
        // What is left at the end is a few frames; alone they would look like a part of their own.
        if (sum >= part / 2) Close();
        return (Error(averages), Error(lows));
    }

    private static double Error(List<double> values)
    {
        if (values.Count < 2) return 0;
        double mean = values.Average();
        return Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1) / values.Count) / mean;
    }
}
