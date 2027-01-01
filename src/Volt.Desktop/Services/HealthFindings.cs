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
        if (sensors) await services.LimitsAsync();
        var window = SynchronizationContext.Current;
        var round = _round = await Task.Run(Checks ?? (() => HealthCheck.Ask(services.SnapshotNow())));
        // An answer that was late takes its place when it comes, with the time of this run and without another one.
        round.Changed += () =>
        {
            if (window is null) Later(round); else window.Post(_ => Later(round), null);
        };
        _others = round.Items;
        Publish(HeatNow(sensors), DateTime.UtcNow, sensors);
        return Last!;
    }

    /// <summary>Other checks than the real ones, for tests.</summary>
    internal Func<HealthRound>? Checks { get; set; }
    /// <summary>The run whose result is shown; late answers of any other are out of date.</summary>
    private HealthRound? _round;
    private void Later(HealthRound round)
    {
        if (round != _round || _others is null || Last is not { } last) return;
        _others = round.Items;
        Publish(HeatNow(last.Sensors), last.AtUtc, last.Sensors);
    }

    /// <summary>The answers of all checks without the heat; null when the result is a made-up one.</summary>
    private List<HealthItem>? _others;
    private string _heat = "";
    private HashSet<string> _told = [];
    private long _lookedAt;
    private static string Told(IEnumerable<HealthItem> heat) => string.Join('\n', heat.Select(i => i.Key + "|" + string.Join('|', i.Args)));

    private void Publish(List<HealthItem> heat, DateTime at, bool sensors)
    {
        _heat = Told(heat);
        _told = [.. heat.Select(i => Told([i]))];
        Last = new(HealthOrder.Finish(_others!.Concat(heat), services.Elevated), at, sensors);
        Changed?.Invoke();
    }

    /// <summary>Heat comes and goes within minutes, while everything else holds for hours. So it is looked at every second a page with findings is seen, and nothing else is asked again.</summary>
    public void LookAtHeat() { if (_others is not null && services.LimitsAsync().IsCompleted) Replace(HeatNow(sensors: true)); }

    internal void Replace(List<HealthItem> heat)
    {
        if (_others is null || Last is not { } last || last.Sensors && Told(heat) == _heat) return;
        Publish(heat, last.AtUtc, sensors: true);
    }

    /// <summary>A made-up result for design checks; its heat stays as it is.</summary>
    internal void Show(Result result)
    {
        _others = null;
        Last = result;
        Changed?.Invoke();
    }

    private List<HealthItem> HeatNow(bool sensors)
    {
        // While nobody was looking it may have cooled down and begun anew: then it has to last once more.
        long now = Environment.TickCount64;
        bool seen = now - _lookedAt < 2 * Minute;
        _lookedAt = now;
        return Heat(services.Hub.Metrics, services.Hub.Live.Snapshot(), services.Hub.Live.GetWindow, services.Hub.Devices, services.Limits.Cpu, sensors, services.KernelDriverAvailable, AppServices.Arm, seen ? _told : null);
    }

    /// <summary>Hot drives for the report, which tells the heat of processor and graphics card in its own words.</summary>
    internal List<HealthItem> HotDrives() => [.. Heat(services.Hub.Metrics, services.Hub.Live.Snapshot(), services.Hub.Live.GetWindow, services.Hub.Devices, services.Limits.Cpu, true, services.KernelDriverAvailable, AppServices.Arm).Where(i => i.Key.StartsWith("temp.disk", StringComparison.Ordinal))];

    /// <summary>
    /// What has been too hot for a while and still is, and what could not be read. Processors jump to their limit for a second all the
    /// time, above all while Windows starts. With too little history nothing is said.
    /// </summary>
    /// <param name="course">The last five minutes of a metric.</param>
    /// <param name="told">What is shown at this moment. It stays until a minute without heat, or a value around the limit would come and go every few seconds.</param>
    internal static List<HealthItem> Heat(IReadOnlyList<MetricInfo> metrics, IReadOnlyList<LiveValue> live, Func<int, (long[] T, double[] V)> course, IEnumerable<DeviceInfo> devices, double? limit, bool sensors, bool driver, bool arm, IReadOnlySet<string>? told = null)
    {
        var found = new List<HealthItem>();
        bool processor = false;
        int count = Math.Min(metrics.Count, live.Count);
        for (int i = 0; i < count; i++)
        {
            var m = metrics[i];
            // One reading that was missed does not make a part cool, and its sensor not silent.
            if (live[i].Status != SampleStatus.Ok && !(live[i].Status == SampleStatus.ReadError && Recent(course(i)))) continue;
            string device = devices.FirstOrDefault(d => d.Key == m.DeviceKey)?.Name ?? m.DeviceKey;
            processor |= m.Role == MetricRole.CpuTemperature;
            (double From, HealthItem Finding)? judged = m.Role switch
            {
                MetricRole.CpuTemperature => OfProcessor(limit),
                MetricRole.GpuHotspot => (100, new("temperature", "temp.gpuHigh", HealthLevel.Warning, device, "100")),
                MetricRole.DiskTemperature => OfDrive(device, Own(m.DeviceKey)),
                _ => null,
            };
            if (judged is { } j && Lasted(course(i), j.From, m.IntervalSeconds, told?.Contains(Told([j.Finding])) == true)) found.Add(j.Finding);
        }
        if (!sensors) found.Add(new("temperature", "failed", HealthLevel.NotChecked, HealthCheck.Named("heat")));
        // With the driver there and no value all the same, silence looked like "cool".
        else if (!processor) found.Add(arm ? new("temperature", "temp.arm", HealthLevel.NotChecked) : !driver ? new("temperature", "temp.unavailable", HealthLevel.NotChecked)
            : new("temperature", "failed", HealthLevel.NotChecked, HealthCheck.Named("cpuheat")));
        return found.DistinctBy(f => Told([f])).ToList(); // a drive may have several sensors

        double Own(string key)
        {
            for (int k = 0; k < count; k++) if (metrics[k].DeviceKey == key && metrics[k].Name == DriveHeat.LimitSensor && live[k].Status == SampleStatus.Ok) return DriveHeat.Limit(live[k].Value);
            return double.NaN;
        }
    }

    /// <summary>At 85 °C one processor is at its limit and another has nothing to fear, so its own limit counts. The same numbers as under "Hot or noisy".</summary>
    internal static (double From, HealthItem Finding) OfProcessor(double? limit) => limit is { } l
        ? (l - 2, new("temperature", "temp.cpuLimit", HealthLevel.Warning, Number(l))) : (90, new("temperature", "temp.cpuHigh", HealthLevel.Warning, "90"));

    /// <summary>The limit at which a drive calls itself hot is the place where it slows down. Below it nothing happens, and many live there.</summary>
    private static (double From, HealthItem Finding) OfDrive(string name, double own) => double.IsNaN(own)
        ? (DriveHeat.Usual, new("temperature", "temp.diskHigh", HealthLevel.Warning, name, Number(DriveHeat.Usual))) : (own, new("temperature", "temp.diskLimit", HealthLevel.Warning, name, Number(own)));
    private static string Number(double celsius) => celsius.ToString("0", CultureInfo.InvariantCulture);

    private const long Minute = 60_000;

    private static bool Recent((long[] T, double[] V) course)
    {
        for (int i = course.T.Length - 1; i >= 0 && course.T[^1] - course.T[i] < Minute; i--) if (double.IsFinite(course.V[i])) return true;
        return false;
    }

    /// <summary>At least a minute of the time seen was that hot, and the last of it is no minute ago.</summary>
    /// <param name="told">It is known already, so only the end counts.</param>
    internal static bool Lasted((long[] T, double[] V) course, double from, int interval, bool told = false)
    {
        var (t, v) = course;
        long hot = 0, last = long.MinValue, hole = Math.Max(5000, interval * 2000L);
        for (int i = 0; i < t.Length; i++)
        {
            if (!(v[i] >= from)) continue;
            // Between two hot values it was hot; a hole in the readings counts for nothing.
            if (i > 0 && v[i - 1] >= from && t[i] - t[i - 1] <= hole) hot += t[i] - t[i - 1];
            last = t[i];
        }
        return last != long.MinValue && (told || hot >= Minute) && t[^1] - last < Minute;
    }
}
