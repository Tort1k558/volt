using Volt.Core.Model;
using Volt.Core.Testing;

namespace Volt.Tests;

/// <summary>Small helpers to describe a session as arrays of values, one value per second.</summary>
internal static class TestData
{
    public static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    public static readonly DeviceInfo Cpu = new("cpu", DeviceKind.Cpu, "Test CPU");
    public static readonly DeviceInfo Memory = new("memory", DeviceKind.Memory, "Memory");
    public static readonly DeviceInfo Disk = new("disk/test", DeviceKind.Storage, "Test Disk");

    public static MetricInfo Flag() => new("cpu/flag", "cpu", "Thermal throttling", MetricKind.Flag, Units.None, "Test", MetricRole.ThermalThrottleFlag);
    public static MetricInfo Temp() => new("cpu/temp", "cpu", "CPU Package", MetricKind.Temperature, Units.Celsius, "Test", MetricRole.CpuTemperature);
    public static MetricInfo Load() => new("cpu/load", "cpu", "CPU Total", MetricKind.Load, Units.Percent, "Test", MetricRole.CpuLoadTotal);
    public static MetricInfo CommitUsed() => new("memory/commit/used", "memory", "Commit charge", MetricKind.Data, Units.Megabyte, "Test", MetricRole.CommitUsed);
    public static MetricInfo CommitLimit() => new("memory/commit/limit", "memory", "Commit limit", MetricKind.Data, Units.Megabyte, "Test", MetricRole.CommitLimit);
    public static MetricInfo Health(int interval = 60) => new("disk/test/health", "disk/test", "Health status", MetricKind.State, Units.None, "Test", MetricRole.DiskHealth, interval);

    /// <summary>
    /// Builds a session. Each metric gets one value per frame; null means the metric reported
    /// <paramref name="missingStatus"/> in that frame, and a frame offset of -1 in <paramref name="frameOffsets"/>
    /// is not allowed: pass only the frames that exist.
    /// </summary>
    public static SessionData Session(IReadOnlyList<MetricInfo> metrics, long[] frameOffsets, double?[][] values,
        int periodMs = 1000, SampleStatus missingStatus = SampleStatus.ReadError)
    {
        var devices = new List<DeviceInfo> { Cpu, Memory, Disk }.Where(d => metrics.Any(m => m.DeviceKey == d.Key)).ToList();
        var builder = new SessionBuilder(devices, metrics);
        for (int f = 0; f < frameOffsets.Length; f++)
        {
            builder.AddFrame(frameOffsets[f], Start.AddMilliseconds(frameOffsets[f]));
            for (int m = 0; m < metrics.Count; m++)
            {
                if (f >= values[m].Length) continue;
                double? v = values[m][f];
                if (v is null) builder.AddReading(m, frameOffsets[f], double.NaN, missingStatus);
                else if (double.IsNegativeInfinity(v.Value)) continue; // metric absent from this frame
                else builder.AddReading(m, frameOffsets[f], v.Value, SampleStatus.Ok);
            }
        }
        return builder.Build(new SessionInfo { Name = "test", StartedUtc = Start, PeriodMs = periodMs, Status = SessionStatus.Completed });
    }

    /// <summary>Offsets 0, period, 2·period, …</summary>
    public static long[] Regular(int count, int periodMs = 1000) => Enumerable.Range(0, count).Select(i => (long)i * periodMs).ToArray();

    public static double?[] Values(params double?[] values) => values;

    public static double?[] Repeat(double? value, int count) => Enumerable.Repeat(value, count).ToArray();

    /// <summary>Marks "the metric is not present in this frame at all".</summary>
    public const double Absent = double.NegativeInfinity;
}
