using System.Numerics;

namespace Volt.Core.Analysis;

/// <summary>Loudness as people hear it (A-weighted) and the strongest hum. Levels are relative to the microphone, not real decibels of sound pressure.</summary>
/// <param name="ToneDb">How far the hum stands out from the noise around it.</param>
public readonly record struct NoiseReading(double LevelDb, double ToneHz, double ToneDb);

public static class NoiseAnalyzer
{
    public const int Window = 8192;

    /// <summary>
    /// The sound is cut into short pieces and the quieter ones are used: a fan is always there, while speech, clicks
    /// and passing cars make only some pieces louder.
    /// </summary>
    public static NoiseReading Analyze(ReadOnlySpan<float> samples, int rate)
    {
        var pieces = new List<(double Power, double[] Spectrum)>();
        for (int at = 0; at + Window <= samples.Length; at += Window / 2)
        {
            var s = Spectrum(samples.Slice(at, Window));
            double power = 0;
            for (int i = 1; i < s.Length; i++) if ((double)i * rate / Window is >= 50 and <= 12000 and var f) power += s[i] * Weight(f);
            pieces.Add((power, s));
        }
        if (pieces.Count == 0) return new(double.NaN, double.NaN, double.NaN);
        var quiet = pieces.OrderBy(p => p.Power).Take(Math.Max(1, pieces.Count / 2)).ToList();
        var mean = new double[Window / 2];
        foreach (var p in quiet) for (int i = 0; i < mean.Length; i++) mean[i] += p.Spectrum[i] / quiet.Count;

        double bestDb = 0, bestHz = double.NaN;
        int first = (int)(80.0 * Window / rate), last = Math.Min(mean.Length - 40, (int)(5000.0 * Window / rate));
        for (int i = Math.Max(3, first); i < last; i++)
        {
            if (mean[i] < mean[i - 1] || mean[i] < mean[i + 1]) continue;
            int around = Math.Max(12, i / 8);
            var neighbours = new List<double>();
            for (int k = Math.Max(1, i - around); k <= Math.Min(mean.Length - 1, i + around); k++) if (Math.Abs(k - i) > 3) neighbours.Add(mean[k]);
            neighbours.Sort();
            double db = 10 * Math.Log10((mean[i] + 1e-20) / (neighbours[neighbours.Count / 2] + 1e-20));
            if (db > bestDb) { bestDb = db; bestHz = (double)i * rate / Window; }
        }
        return new(10 * Math.Log10(quiet.Average(p => p.Power) + 1e-20), bestHz, bestDb);
    }

    /// <summary>A-weighting as a power factor.</summary>
    internal static double Weight(double f)
    {
        double q = f * f, a = 12194.0 * 12194 * q * q / ((q + 20.6 * 20.6) * Math.Sqrt((q + 107.7 * 107.7) * (q + 737.9 * 737.9)) * (q + 12194.0 * 12194));
        return a * a * 1.5849; // 0 dB at 1 kHz
    }

    private static double[] Spectrum(ReadOnlySpan<float> x)
    {
        int n = x.Length;
        var a = new Complex[n];
        for (int i = 0, j = 0; i < n; i++)
        {
            a[j] = x[i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)));
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j |= bit;
        }
        for (int size = 2; size <= n; size <<= 1)
        {
            var step = Complex.FromPolarCoordinates(1, -2 * Math.PI / size);
            for (int i = 0; i < n; i += size)
            {
                var w = Complex.One;
                for (int k = 0; k < size / 2; k++, w *= step)
                {
                    var u = a[i + k];
                    var v = a[i + k + size / 2] * w;
                    a[i + k] = u + v;
                    a[i + k + size / 2] = u - v;
                }
            }
        }
        var power = new double[n / 2];
        for (int i = 0; i < power.Length; i++) power[i] = (a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary) / ((double)n * n);
        return power;
    }
}

public interface IFanRig
{
    /// <summary>Sets one fan; the others stay as they are.</summary>
    void Set(int fan, int percent);
    /// <summary>Gives every fan back to the board.</summary>
    void Restore();
    double Rpm(int fan);
    /// <summary>The hottest of processor and graphics card; NaN when unknown.</summary>
    double Temperature();
    NoiseReading Listen(TimeSpan time, CancellationToken token);
    void Wait(TimeSpan time, CancellationToken token);
}

public sealed record FanStep(int Percent, double Rpm, NoiseReading Noise);

public enum FanVerdict
{
    Measured,
    /// <summary>The microphone hears no difference between slow and fast.</summary>
    NotHeard,
    /// <summary>The fan does not follow the setting.</summary>
    NotControlled,
    TooHot,
    Cancelled,
    Failed,
}

/// <param name="QuietPercent">Highest setting that is not louder than the quietest one; null when even the first step is heard.</param>
/// <param name="Hums">Settings with a clear hum and its frequency.</param>
public sealed record FanNoiseResult(FanVerdict Verdict, IReadOnlyList<FanStep> Steps, int? QuietPercent, double QuietRpm, IReadOnlyList<(int Percent, double Hz)> Hums, string Detail = "");

/// <summary>
/// Runs one fan from fast to slow and listens. It never goes below a speed that still cools an idle PC, stops when the
/// PC gets warm and always gives control back to the board.
/// </summary>
public sealed class FanNoiseSweep(IFanRig rig, Action<int, double>? report = null)
{
    public const int Lowest = 40, Step = 10;
    public const double MaxTemperature = 80, AudibleDb = 3, HumDb = 12;

    public FanNoiseResult Run(int fan, CancellationToken token)
    {
        var steps = new List<FanStep>();
        FanNoiseResult End(FanVerdict verdict, string detail = "") => new(verdict, steps, null, double.NaN, [], detail);
        try
        {
            for (int percent = 100; percent >= Lowest; percent -= Step)
            {
                token.ThrowIfCancellationRequested();
                // An unknown temperature is not a safe one.
                if (!(rig.Temperature() < MaxTemperature)) return End(FanVerdict.TooHot);
                rig.Set(fan, percent);
                rig.Wait(TimeSpan.FromSeconds(percent == 100 ? 8 : 5), token);
                var noise = rig.Listen(TimeSpan.FromSeconds(4), token);
                double rpm = rig.Rpm(fan);
                steps.Add(new(percent, rpm, noise));
                report?.Invoke(percent, rpm);
            }
            return Judge(steps);
        }
        catch (OperationCanceledException) { return End(FanVerdict.Cancelled); }
        catch (Exception ex) { return End(FanVerdict.Failed, ex.Message); }
        finally { rig.Restore(); }
    }

    public static FanNoiseResult Judge(IReadOnlyList<FanStep> steps)
    {
        var ordered = steps.OrderBy(s => s.Percent).ToList();
        FanStep slow = ordered[0], fast = ordered[^1];
        if (!(fast.Rpm > slow.Rpm * 1.15)) return new(FanVerdict.NotControlled, ordered, null, double.NaN, []);
        double floor = ordered.Min(s => s.Noise.LevelDb);
        if (!(fast.Noise.LevelDb - floor >= AudibleDb)) return new(FanVerdict.NotHeard, ordered, null, double.NaN, []);
        FanStep? quiet = null;
        foreach (var s in ordered) { if (s.Noise.LevelDb > floor + AudibleDb) break; quiet = s; }
        // A hum that is there at the slowest speed as well comes from something else.
        var hums = ordered.Skip(1).Where(s => s.Noise.ToneDb >= HumDb && s.Noise.LevelDb > floor + 1
            && !(slow.Noise.ToneDb >= HumDb && Math.Abs(s.Noise.ToneHz / slow.Noise.ToneHz - 1) < 0.03)).Select(s => (s.Percent, s.Noise.ToneHz)).ToList();
        return new(FanVerdict.Measured, ordered, quiet?.Percent, quiet?.Rpm ?? double.NaN, hums);
    }
}
