using System.Diagnostics;
using System.Management;
using Volt.Core.Model;
using Volt.Core.Sampling;

namespace Volt.Windows.Sources;

/// <summary>
/// Disk health exactly as Windows Storage reports it (MSFT_PhysicalDisk.HealthStatus). Works without elevation.
/// Refreshed once a minute: the state changes rarely and frequent queries only add load.
/// </summary>
public sealed class StorageHealthSource : ISensorSource, IRefreshableSource
{
    public const string SourceName = "Windows Storage";
    public const int IntervalSeconds = 60;
    private const string Scope = @"\\.\root\Microsoft\Windows\Storage";

    private readonly List<DeviceInfo> _devices = [];
    private readonly List<MetricInfo> _metrics = [];
    private readonly List<string> _objectIds = [];
    private readonly Stopwatch _sinceQuery = new();

    public string Name => SourceName;
    public SourceStatus Status => new(SourceName, SourceHealth.Ok, "source.storage.ok");
    public IReadOnlyList<DeviceInfo> Devices => _devices;
    public IReadOnlyList<MetricInfo> Metrics => _metrics;

    public void Open()
    {
        var seen = new Dictionary<string, int>();
        foreach (var disk in Query().OrderBy(d => int.TryParse(d.DeviceId, out int n) ? n : int.MaxValue).ThenBy(d => d.DeviceId, StringComparer.Ordinal))
        {
            string key = DeviceKeys.Disk(disk.Model, seen);
            _devices.Add(new DeviceInfo(key, DeviceKind.Storage, disk.Model));
            _metrics.Add(new MetricInfo(key + "/health", key, "Health status", MetricKind.State, Units.None, SourceName, MetricRole.DiskHealth, IntervalSeconds));
            _objectIds.Add(disk.DeviceId);
        }
    }

    private volatile bool _refresh;
    // The query can take seconds when a drive is slow, so it runs in the background and is reported by a later poll.
    private volatile List<DiskState>? _latest;
    private BackgroundRefresh? _query;
    private int _reported;

    public void RefreshOnNextPoll() => _refresh = true;

    public void Poll(long tick, ReadingSink sink)
    {
        if (_metrics.Count == 0) return;
        _query ??= new BackgroundRefresh("Volt.DriveHealth", () => { _latest = null; _latest = Query(); });
        if (_refresh || !_sinceQuery.IsRunning || _sinceQuery.Elapsed.TotalSeconds >= IntervalSeconds)
        {
            _refresh = false;
            _sinceQuery.Restart();
            _query.Request(TimeSpan.Zero);
        }
        if (_query.Completed == _reported || _query.Overdue > TimeSpan.Zero) return;
        _reported = _query.Completed;
        if (_latest is not { } disks)
        {
            for (int i = 0; i < _metrics.Count; i++) sink.Add(i, SampleStatus.ReadError);
            return;
        }

        for (int i = 0; i < _objectIds.Count; i++)
        {
            var disk = disks.FirstOrDefault(d => d.DeviceId == _objectIds[i]);
            if (disk is null) sink.Add(i, SampleStatus.ReadError);
            else if (disk.Health is 0 or 1 or 2) sink.Add(i, disk.Health);
            // 5 = "Unknown": the source has no opinion, which is not the same as healthy.
            else sink.Add(i, SampleStatus.NotSupported);
        }
    }

    private sealed record DiskState(string DeviceId, string Model, int Health);

    private static List<DiskState> Query()
    {
        var result = new List<DiskState>();
        using var searcher = new ManagementObjectSearcher(Scope, "SELECT DeviceId, FriendlyName, HealthStatus FROM MSFT_PhysicalDisk");
        using var collection = searcher.Get();
        foreach (ManagementBaseObject item in collection)
        {
            using (item)
            {
                string id = item["DeviceId"]?.ToString() ?? "";
                string model = (item["FriendlyName"]?.ToString() ?? "Disk").Trim();
                int health = item["HealthStatus"] is null ? 5 : Convert.ToInt32(item["HealthStatus"]);
                result.Add(new DiskState(id, model, health));
            }
        }
        return result;
    }

    public void Dispose() => _query?.Dispose();
}
