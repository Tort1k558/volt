using System.Text.Json.Serialization;

namespace Volt.Core.Model;

public enum SessionStatus
{
    Recording = 0,
    Completed = 1,
    /// <summary>The app exited without finishing the session; batches written before that are kept.</summary>
    Interrupted = 2,
    StoppedLowDisk = 3,
    StoppedError = 4,
}

public sealed class SessionInfo
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime StartedUtc { get; set; }
    public long DurationMs { get; set; }
    public int PeriodMs { get; set; } = 1000;
    public string Note { get; set; } = "";
    public SessionStatus Status { get; set; }
    public string AppVersion { get; set; } = "";
    public ConfigSnapshot? Snapshot { get; set; }
    public int EventCount { get; set; }
}

/// <summary>One metric of a recorded session. Arrays are parallel and ordered by time.</summary>
public sealed class Series
{
    public required MetricInfo Metric { get; init; }
    /// <summary>Monotonic offsets in milliseconds.</summary>
    public required long[] T { get; init; }
    /// <summary>Values; NaN wherever the status is not Ok.</summary>
    public required double[] V { get; init; }
    public required SampleStatus[] S { get; init; }

    public int Count => T.Length;

    /// <summary>Two neighbouring points further apart than this are not connected on a chart.</summary>
    public long MaxGapMs(int periodMs) => 3L * Math.Max(periodMs, Metric.IntervalSeconds * 1000);
}

public sealed class SessionData
{
    public required SessionInfo Info { get; init; }
    public required IReadOnlyList<DeviceInfo> Devices { get; init; }
    public required IReadOnlyList<Series> Series { get; init; }
    /// <summary>Monotonic offset of every recorded frame.</summary>
    public required long[] FrameOffsetsMs { get; init; }
    /// <summary>UTC time of every recorded frame, as Unix milliseconds.</summary>
    public required long[] FrameUtcMs { get; init; }
    public List<SessionEvent> Events { get; init; } = [];
    public List<RuleCheck> Checks { get; init; } = [];

    private string? _mainGpu;
    private bool _mainGpuKnown;

    /// <summary>Of several graphics cards the one that had the most to do, unless a device is named.</summary>
    public Series? FindByRole(MetricRole role, string? deviceKey = null)
    {
        if (deviceKey is null && Volt.Core.Analysis.MainGpu.IsGpuRole(role))
        {
            if (!_mainGpuKnown) (_mainGpu, _mainGpuKnown) = (Volt.Core.Analysis.MainGpu.Of(Series), true);
            deviceKey = _mainGpu;
        }
        return Series.FirstOrDefault(s => s.Metric.Role == role && (deviceKey is null || s.Metric.DeviceKey == deviceKey));
    }

    public Series? FindByKey(string metricKey) => Series.FirstOrDefault(s => s.Metric.Key == metricKey);

    public string DeviceName(string? deviceKey) =>
        deviceKey is null ? "" : Devices.FirstOrDefault(d => d.Key == deviceKey)?.Name ?? deviceKey;
}

public enum EventKind { Rule = 0, Marker = 1, System = 2 }

public enum Severity { Info = 0, Warning = 1, Critical = 2 }

/// <summary>Something that happened during a session: a rule firing, a user marker or a Windows event-log record.</summary>
public sealed class SessionEvent
{
    public EventKind Kind { get; set; }
    /// <summary>Rule id for rule events, "marker" for markers, "winlog.&lt;provider&gt;.&lt;id&gt;" for system events.</summary>
    public string RuleId { get; set; } = "";
    public int RuleVersion { get; set; } = 1;
    public Severity Severity { get; set; }
    public string? DeviceKey { get; set; }
    public string? MetricKey { get; set; }
    public long StartMs { get; set; }
    public long EndMs { get; set; }
    /// <summary>Measured values that justify the event. Keys are stable, values are invariant-culture strings.</summary>
    public Dictionary<string, string> Facts { get; set; } = [];

    [JsonIgnore] public long DurationMs => EndMs - StartMs;
}

public enum CheckState
{
    /// <summary>The rule ran over real data and found nothing.</summary>
    Passed = 0,
    /// <summary>The rule ran and produced at least one event.</summary>
    Triggered = 1,
    /// <summary>A required metric was missing, so nothing can be said. This is never shown as "healthy".</summary>
    NotChecked = 2,
}

public sealed class RuleCheck
{
    public string RuleId { get; set; } = "";
    public int RuleVersion { get; set; }
    public CheckState State { get; set; }
    /// <summary>For <see cref="CheckState.NotChecked"/>: which roles were missing.</summary>
    public List<string> Missing { get; set; } = [];
}
