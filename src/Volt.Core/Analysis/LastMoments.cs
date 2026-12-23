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
        return new(DateTimeOffset.FromUnixTimeMilliseconds(data.FrameUtcMs[^1]).UtcDateTime, Max(MetricRole.CpuTemperature), Mean(MetricRole.CpuLoadTotal), Max(MetricRole.GpuTemperature), Max(MetricRole.GpuHotspot),
            Mean(MetricRole.GpuLoad), 100 * Last(MetricRole.RamUsed) / Last(MetricRole.RamTotal), Last(MetricRole.CommitPercent));
    }
}
