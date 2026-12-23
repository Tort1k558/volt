using Volt.Core.Model;

namespace Volt.Core.Analysis;

/// <summary>What the sensors showed in the last minute of a recording. NaN = not measured.</summary>
/// <param name="CpuTemp">Highest value.</param>
/// <param name="GpuHotspot">Highest value.</param>
/// <param name="CpuLoad">Average.</param>
/// <param name="Memory">Physical memory in use at the very end, percent.</param>
/// <param name="Commit">Memory promised to programs at the very end, percent of the limit; at 100 programs and drivers fail.</param>
public sealed record LastMoments(DateTime EndUtc, double CpuTemp, double CpuLoad, double GpuTemp, double GpuHotspot, double GpuLoad, double Memory, double Commit)
{
    public const long SpanMs = 60_000;
    /// <summary>Samples averaged for the power: single ones jump.</summary>
    public const int PowerSamples = 5;

    /// <summary>Processor and graphics card together over the last seconds, in watts. NaN unless both were measured.</summary>
    public double PowerEnd { get; init; } = double.NaN;
    /// <summary>The most they took together at any time of the recording.</summary>
    public double PowerPeak { get; init; } = double.NaN;

    /// <summary>
    /// For a PC that went off without a trace: "load" when it was drawing much, close to the most of the recording; "calm" when
    /// little; "middle" between them; "" when not measured. The power supply itself cannot be seen: many boards do not report
    /// its voltages, and a drop of milliseconds falls between two readings.
    /// </summary>
    public string PowerVerdict => !double.IsFinite(PowerEnd) ? "" : PowerEnd >= 180 && PowerEnd >= PowerPeak * 0.75 ? "load" : PowerEnd < 120 ? "calm" : "middle";

    private static (double End, double Peak) Power(SessionData data)
    {
        if (data.FindByRole(MetricRole.CpuPower) is not { } cpu || data.FindByRole(MetricRole.GpuPower) is not { } gpu) return (double.NaN, double.NaN);
        var other = new Dictionary<long, double>();
        for (int i = 0; i < gpu.Count; i++) if (gpu.S[i] == SampleStatus.Ok && double.IsFinite(gpu.V[i])) other[gpu.T[i]] = gpu.V[i];
        var sum = new List<(long T, double W)>();
        for (int i = 0; i < cpu.Count; i++) if (cpu.S[i] == SampleStatus.Ok && double.IsFinite(cpu.V[i]) && other.TryGetValue(cpu.T[i], out double g)) sum.Add((cpu.T[i], cpu.V[i] + g));
        // Values from long before the end say nothing about it.
        if (sum.Count < PowerSamples || data.FrameOffsetsMs[^1] - sum[^1].T > 10_000) return (double.NaN, double.NaN);
        double peak = 0, now = 0;
        for (int i = PowerSamples; i <= sum.Count; i++) peak = Math.Max(peak, now = sum.GetRange(i - PowerSamples, PowerSamples).Average(x => x.W));
        return (now, peak);
    }

    /// <summary>
    /// hot, memory, calm or unknown. "Calm" is a finding as well — it takes heat and lack of memory off the list — and is
    /// said only when the temperature of the processor or graphics card was really measured.
    /// </summary>
    public string Verdict => CpuTemp >= 95 || GpuTemp >= 95 || GpuHotspot >= 108 ? "hot" : Commit >= 97 ? "memory" : double.IsFinite(CpuTemp) || double.IsFinite(GpuTemp) ? "calm" : "unknown";

    public static LastMoments? Of(SessionData data)
    {
        if (data.FrameOffsetsMs.Length == 0) return null;
        long end = data.FrameOffsetsMs[^1];
        double[] Values(MetricRole role) => data.Series.Where(s => s.Metric.Role == role)
            .Select(s => Enumerable.Range(0, s.Count).Where(i => s.T[i] >= end - SpanMs && s.S[i] == SampleStatus.Ok && double.IsFinite(s.V[i])).Select(i => s.V[i]).ToArray())
            .Where(v => v.Length > 0).MaxBy(v => v.Max()) ?? [];
        double Max(MetricRole role) => Values(role) is { Length: > 0 } v ? v.Max() : double.NaN;
        double Mean(MetricRole role) => Values(role) is { Length: > 0 } v ? v.Average() : double.NaN;
        double Last(MetricRole role) => Values(role) is { Length: > 0 } v ? v[^1] : double.NaN;
        var (powerEnd, powerPeak) = Power(data);
        return new(DateTimeOffset.FromUnixTimeMilliseconds(data.FrameUtcMs[^1]).UtcDateTime, Max(MetricRole.CpuTemperature), Mean(MetricRole.CpuLoadTotal), Max(MetricRole.GpuTemperature), Max(MetricRole.GpuHotspot),
            Mean(MetricRole.GpuLoad), 100 * Last(MetricRole.RamUsed) / Last(MetricRole.RamTotal), Last(MetricRole.CommitPercent)) { PowerEnd = powerEnd, PowerPeak = powerPeak };
    }
}
