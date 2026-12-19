using Volt.Core.Model;

namespace Volt.Core.Sampling;

public enum SourceHealth { Ok = 0, Limited = 1, Failed = 2 }

/// <param name="DetailKey">Localisation key that explains a limitation, e.g. a missing kernel driver.</param>
public sealed record SourceStatus(string Name, SourceHealth Health, string? DetailKey = null, string? Detail = null);

/// <summary>
/// An adapter that reads sensors. The hub calls <see cref="Open"/> once and then <see cref="Poll"/> from a single
/// background thread, never concurrently.
/// </summary>
public interface ISensorSource : IDisposable
{
    string Name { get; }
    SourceStatus Status { get; }
    IReadOnlyList<DeviceInfo> Devices { get; }
    IReadOnlyList<MetricInfo> Metrics { get; }

    /// <summary>Discovers devices and metrics. May take seconds; may throw.</summary>
    void Open();

    /// <summary>Reports current readings. Indexes refer to <see cref="Metrics"/>. A metric may be skipped.</summary>
    void Poll(long tick, ReadingSink sink);
}

/// <summary>A source that reads some metrics rarely and can be asked to read them on the next poll.</summary>
public interface IRefreshableSource
{
    void RefreshOnNextPoll();
}

/// <summary>Collects readings of one source and maps its local metric indexes to hub-wide ones.</summary>
public sealed class ReadingSink
{
    private readonly List<Reading> _readings = new(256);
    private int _baseIndex;
    private int _count;

    internal void Begin(int baseIndex, int metricCount) { _baseIndex = baseIndex; _count = metricCount; }
    internal int Mark => _readings.Count;
    internal void Rollback(int mark) => _readings.RemoveRange(mark, _readings.Count - mark);
    internal Reading[] ToArrayAndClear() { var a = _readings.ToArray(); _readings.Clear(); return a; }

    /// <summary>Adds a valid value. NaN and infinity are recorded as a read error, never as a number.</summary>
    public void Add(int localIndex, double value)
    {
        if ((uint)localIndex >= (uint)_count) return;
        _readings.Add(double.IsFinite(value)
            ? new Reading(_baseIndex + localIndex, value, SampleStatus.Ok)
            : new Reading(_baseIndex + localIndex, double.NaN, SampleStatus.ReadError));
    }

    /// <summary>Adds a reading without a value.</summary>
    public void Add(int localIndex, SampleStatus status)
    {
        if ((uint)localIndex >= (uint)_count) return;
        if (status == SampleStatus.Ok) status = SampleStatus.ReadError;
        _readings.Add(new Reading(_baseIndex + localIndex, double.NaN, status));
    }
}
