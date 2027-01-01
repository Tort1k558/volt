using System.Globalization;
using Volt.Core.Diagnostics;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Windows.Inventory;

namespace Volt.Desktop.Services;

/// <summary>
/// The result of all checks, one for Home and the list of checks. Each ran them for itself before, one right after the other, and Home
/// left out the temperatures: it could say "no problems" while the list showed a hot processor. For the thread of the window.
/// </summary>
public sealed class HealthFindings(AppServices services)
{
    /// <param name="Sensors">The sensors had started, so that the temperatures could be looked at.</param>
    public sealed record Result(IReadOnlyList<HealthItem> Items, DateTime AtUtc, bool Sensors);

    /// <summary>So long a result is shown again instead of asking two dozen questions once more.</summary>
    internal static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);
    private Task<Result>? _running;

    public Result? Last { get; private set; }
    /// <summary>There is a new result.</summary>
    public event Action? Changed;

    public bool OlderThan(TimeSpan age) => Last is { } l && DateTime.UtcNow - l.AtUtc > age;

    /// <param name="again">Do not take the last result, however young it is.</param>
    public Task<Result> AskAsync(bool sensors, bool again = false)
    {
        if (_running is { IsCompleted: false } running) return running;
        if (!again && Last is { } last && (last.Sensors || !sensors) && !OlderThan(Fresh)) return Task.FromResult(last);
        return _running = RunAsync(sensors);
    }

    private async Task<Result> RunAsync(bool sensors)
    {
        double? limit = sensors ? (await services.LimitsAsync()).Cpu : null;
        var heat = Heat(services.Hub.Metrics, services.Hub.Live.Snapshot(), services.Hub.Devices, limit, sensors, services.KernelDriverAvailable, AppServices.Arm);
        var items = await Task.Run(() => HealthCheck.Run(services.SnapshotNow(), extra: heat));
        Show(new(items, DateTime.UtcNow, sensors));
        return Last!;
    }

    /// <summary>Also for design checks with a made-up result.</summary>
    internal void Show(Result result)
    {
        Last = result;
        Changed?.Invoke();
    }

    /// <summary>What is too hot at this moment, and what could not be read.</summary>
    internal static List<HealthItem> Heat(IReadOnlyList<MetricInfo> metrics, IReadOnlyList<LiveValue> live, IEnumerable<DeviceInfo> devices, double? limit, bool sensors, bool driver, bool arm)
    {
        var found = new List<HealthItem>();
        bool processor = false;
        int count = Math.Min(metrics.Count, live.Count);
        for (int i = 0; i < count; i++)
        {
            var (m, v) = (metrics[i], live[i]);
            if (v.Status != SampleStatus.Ok) continue;
            string device = devices.FirstOrDefault(d => d.Key == m.DeviceKey)?.Name ?? m.DeviceKey, t = v.Value.ToString("0", CultureInfo.InvariantCulture);
            if (m.Role == MetricRole.CpuTemperature)
            {
                processor = true;
                if (HotNow(v.Value, limit) is { } hot) found.Add(hot);
            }
            if (m.Role == MetricRole.DiskTemperature)
            {
                double own = double.NaN;
                for (int k = 0; k < count; k++)
                    if (metrics[k].DeviceKey == m.DeviceKey && metrics[k].Name == DriveHeat.LimitSensor && live[k].Status == SampleStatus.Ok) own = DriveHeat.Limit(live[k].Value);
                if (double.IsNaN(own)) { if (v.Value >= DriveHeat.Usual) found.Add(new("temperature", "temp.diskHigh", HealthLevel.Warning, device, t)); }
                else if (v.Value >= own - 5) found.Add(new("temperature", "temp.diskLimit", HealthLevel.Warning, device, t, own.ToString("0", CultureInfo.InvariantCulture)));
            }
            if (m.Role == MetricRole.GpuHotspot && v.Value >= 100) found.Add(new("temperature", "temp.gpuHigh", HealthLevel.Warning, device, t));
        }
        // With the driver there and no value all the same, silence looked like "cool".
        if (!processor) found.Add(arm ? new("temperature", "temp.arm", HealthLevel.NotChecked) : sensors && !driver ? new("temperature", "temp.unavailable", HealthLevel.NotChecked)
            : new("temperature", "failed", HealthLevel.NotChecked, HealthCheck.Named("heat")));
        return found;
    }

    /// <summary>85 °C are little for one processor and too much for another. Five degrees before its own limit it is worth a word.</summary>
    internal static HealthItem? HotNow(double celsius, double? limit)
    {
        string t = celsius.ToString("0", CultureInfo.InvariantCulture);
        if (limit is { } l) return celsius >= l - 5 ? new("temperature", "temp.cpuLimit", HealthLevel.Warning, t, l.ToString("0", CultureInfo.InvariantCulture)) : null;
        return celsius >= 85 ? new("temperature", "temp.cpuHigh", HealthLevel.Warning, t) : null;
    }
}
