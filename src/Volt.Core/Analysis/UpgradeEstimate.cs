namespace Volt.Core.Analysis;

public enum UpgradeVerdict
{
    /// <summary>The recording lacks per-frame times or has too few frames.</summary>
    NoData,
    /// <summary>The model does not reproduce the recorded frame rate: usually a frame cap or V-Sync.</summary>
    Capped,
    /// <summary>The time looks like processor work, but the game itself seems to hold the frame rate.</summary>
    Held,
    Gpu,
    Cpu,
    /// <summary>Both parts are close to each other: a faster part alone gives little.</summary>
    Balanced,
}

/// <param name="GpuCeiling">Average FPS with an infinitely fast graphics card: the processor's limit in this game.</param>
/// <param name="CpuCeiling">Average FPS with an infinitely fast processor.</param>
/// <param name="ModelFps">What the model says for the present parts; must be close to the recorded value.</param>
public sealed record UpgradeResult(UpgradeVerdict Verdict, double Fps, double ModelFps, double GpuCeiling, double CpuCeiling, IReadOnlyList<double> FasterGpu, IReadOnlyList<double> FasterCpu);

/// <summary>
/// What a faster part would bring in a recorded game. A frame takes as long as the slower of its two sides, processor
/// or graphics card, so for every single frame one side is shortened and the longer one counts. This gives an upper
/// limit, not a promise. The same formula must first reproduce the recorded frame rate; otherwise something else
/// (a frame cap, V-Sync, the engine) decides and nothing is claimed.
/// </summary>
public static class UpgradeEstimator
{
    /// <summary>Speed-ups shown to the user: a quarter, a half and twice as fast.</summary>
    public static readonly double[] Factors = [1.25, 1.5, 2];
    public const double Tolerance = 0.1;
    private const int MinFrames = 1000;

    public static UpgradeResult Estimate(IReadOnlyList<FrameTiming> frames, IReadOnlyList<ActivitySample>? activity = null)
    {
        static bool Good(FrameTiming f) => f.FrameMs > 0 && double.IsFinite(f.CpuMs) && double.IsFinite(f.GpuMs) && f.CpuMs > 0 && f.GpuMs > 0;
        // Usually every frame is good; then no second list of millions is needed.
        var usable = frames.All(Good) ? frames : frames.Where(Good).ToList();
        if (usable.Count < MinFrames || usable.Count < frames.Count * 0.9) return new(UpgradeVerdict.NoData, double.NaN, double.NaN, double.NaN, double.NaN, [], []);

        double Fps(Func<FrameTiming, double> time) => 1000 * usable.Count / usable.Sum(time);
        double With(double cpu, double gpu) => Fps(f => Math.Max(f.CpuMs / cpu, f.GpuMs / gpu));
        double fps = Fps(f => f.FrameMs), model = With(1, 1);
        double gpuCeiling = Fps(f => f.CpuMs), cpuCeiling = Fps(f => f.GpuMs);
        if (Math.Abs(model / fps - 1) > Tolerance) return new(UpgradeVerdict.Capped, fps, model, gpuCeiling, cpuCeiling, [], []);

        // Where the graphics card is the longer side, a wait inside the game plays no part.
        if (usable.Count(f => f.CpuMs > f.GpuMs) * 2 >= usable.Count && FrameCap.Held(frames, activity ?? [])) return new(UpgradeVerdict.Held, fps, model, gpuCeiling, cpuCeiling, [], []);

        double gpuGain = With(1, 1.5) / model - 1, cpuGain = With(1.5, 1) / model - 1;
        var verdict = gpuGain >= 0.15 && gpuGain > cpuGain * 1.5 ? UpgradeVerdict.Gpu : cpuGain >= 0.15 && cpuGain > gpuGain * 1.5 ? UpgradeVerdict.Cpu : UpgradeVerdict.Balanced;
        // Changes are applied to the recorded value, so the small error of the model does not shift the result.
        double scale = fps / model;
        return new(verdict, fps, model, gpuCeiling * scale, cpuCeiling * scale, Factors.Select(k => With(1, k) * scale).ToList(), Factors.Select(k => With(k, 1) * scale).ToList());
    }
}
