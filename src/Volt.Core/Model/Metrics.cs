namespace Volt.Core.Model;

public enum DeviceKind { Cpu = 0, Gpu = 1, Memory = 2, Storage = 3, Motherboard = 4, Battery = 5, Thermal = 6, Other = 7, Frames = 8, Network = 9 }

public enum MetricKind
{
    Load = 0, Temperature = 1, Frequency = 2, Power = 3, Voltage = 4, FanSpeed = 5,
    Data = 6, Level = 7, Flag = 8, State = 9, Other = 10,
}

/// <summary>State of a single reading. Anything except <see cref="Ok"/> carries no value.</summary>
public enum SampleStatus : byte
{
    Ok = 0,
    /// <summary>The device or the source does not provide this metric.</summary>
    NotSupported = 1,
    /// <summary>The metric exists but needs elevation or a kernel driver that is not available.</summary>
    AccessDenied = 2,
    /// <summary>The source failed or returned an implausible value.</summary>
    ReadError = 3,
    /// <summary>The source answered, but the value was not refreshed.</summary>
    Stale = 4,
}

/// <summary>Well-known meaning of a metric. Rules, the overview and reports look metrics up by role.</summary>
public enum MetricRole
{
    None = 0,
    CpuLoadTotal = 1, CpuLoadCore = 2, CpuTemperature = 3, CpuPower = 4, CpuFrequency = 5, CpuPerformanceLimit = 6,
    GpuLoad = 10, GpuTemperature = 11, GpuHotspot = 12, GpuPower = 13, GpuMemoryUsed = 14, GpuMemoryTotal = 15, GpuFrequency = 16,
    RamAvailable = 20, RamTotal = 21, CommitUsed = 22, CommitLimit = 23, CommitPercent = 24, RamUsed = 25,
    DiskTemperature = 30, DiskHealth = 31,
    /// <summary>A flag reported by hardware or firmware itself: 1 = thermal limiting is active.</summary>
    ThermalThrottleFlag = 40,
    FanSpeed = 50,
    Fps = 60, FrameTime = 61, FrameTimeMax = 62,
    PingMs = 70, PacketLoss = 71,
    BatteryCharge = 80, BatteryRate = 81,
    DpcLatency = 90,
}

public static class Units
{
    public const string Percent = "%";
    public const string Celsius = "°C";
    public const string Megahertz = "MHz";
    public const string Watt = "W";
    public const string Volt = "V";
    public const string Rpm = "RPM";
    /// <summary>Binary megabytes (1024 * 1024 bytes), the same convention Windows uses.</summary>
    public const string Megabyte = "MB";
    public const string Gigabyte = "GB";
    public const string None = "";
    public const string Fps = "FPS";
    public const string Milliseconds = "ms";
    public const string Microseconds = "µs";
}

/// <summary>Values of a <see cref="MetricRole.DiskHealth"/> metric.</summary>
public static class DiskHealthValue
{
    public const double Healthy = 0;
    public const double Warning = 1;
    public const double Critical = 2;
}

public sealed record DeviceInfo(string Key, DeviceKind Kind, string Name);

/// <param name="Key">Stable identifier, unique across all sources.</param>
/// <param name="IntervalSeconds">0 = sampled on every tick; otherwise the source refreshes it this rarely.</param>
public sealed record MetricInfo(
    string Key,
    string DeviceKey,
    string Name,
    MetricKind Kind,
    string Unit,
    string Source,
    MetricRole Role = MetricRole.None,
    int IntervalSeconds = 0);

/// <summary>One reading inside a frame. <see cref="Value"/> is NaN unless <see cref="Status"/> is Ok.</summary>
public readonly record struct Reading(int MetricIndex, double Value, SampleStatus Status)
{
    public bool IsOk => Status == SampleStatus.Ok && !double.IsNaN(Value);
}

/// <summary>All readings taken on one sampler tick.</summary>
public sealed class Frame
{
    public required DateTime Utc { get; init; }
    /// <summary>Monotonic offset from the moment the sampler (or the session) started.</summary>
    public required long OffsetMs { get; init; }
    public required Reading[] Readings { get; init; }
}
