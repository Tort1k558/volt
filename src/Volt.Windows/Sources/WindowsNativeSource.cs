using Microsoft.Win32;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Windows.Interop;

namespace Volt.Windows.Sources;

/// <summary>
/// Metrics that Windows itself provides without elevation: processor time, effective frequency,
/// physical memory, commit charge and ACPI thermal zones.
/// </summary>
public sealed class WindowsNativeSource : ISensorSource
{
    public const string ApiSource = "Windows API";
    public const string PdhSource = "Windows performance counters";
    private const double BytesPerMb = 1024.0 * 1024.0;

    private readonly List<DeviceInfo> _devices = [];
    private readonly List<MetricInfo> _metrics = [];
    private PdhQuery? _pdh;
    private IntPtr _perfCounter, _baseFreqCounter, _limitCounter, _zoneTempCounter, _zoneReasonCounter;
    private int _processorCount;
    private Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[] _previous = [];
    private Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[] _current = [];
    private bool _hasPrevious;
    private int _iLoadTotal, _iLoadFirst, _iFrequency, _iLimit, _iMemAvailable, _iMemUsed, _iMemTotal, _iCommit, _iCommitLimit, _iCommitPercent;
    private readonly List<(string Instance, int TempIndex, int FlagIndex)> _zones = [];

    public string Name => "Windows";
    public SourceStatus Status => new(Name, SourceHealth.Ok, "source.windows.ok");
    public IReadOnlyList<DeviceInfo> Devices => _devices;
    public IReadOnlyList<MetricInfo> Metrics => _metrics;

    public void Open()
    {
        string cpuName = ReadCpuName();
        _devices.Add(new DeviceInfo(DeviceKeys.Cpu, DeviceKind.Cpu, cpuName));
        _devices.Add(new DeviceInfo(DeviceKeys.Memory, DeviceKind.Memory, "Memory"));

        _processorCount = ProcessorCount();
        _previous = new Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[_processorCount];
        _current = new Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[_processorCount];

        _iLoadTotal = Add(new MetricInfo("cpu/load/total", DeviceKeys.Cpu, "CPU Total", MetricKind.Load, Units.Percent, ApiSource, MetricRole.CpuLoadTotal));
        _iLoadFirst = _metrics.Count;
        for (int i = 0; i < _processorCount; i++)
            Add(new MetricInfo($"cpu/load/{i}", DeviceKeys.Cpu, $"Logical processor #{i + 1}", MetricKind.Load, Units.Percent, ApiSource, MetricRole.CpuLoadCore));

        _pdh = new PdhQuery();
        _perfCounter = _pdh.Add(@"\Processor Information(_Total)\% Processor Performance");
        _baseFreqCounter = _pdh.Add(@"\Processor Information(_Total)\Processor Frequency");
        _limitCounter = _pdh.Add(@"\Processor Information(_Total)\% Performance Limit");
        _zoneTempCounter = _pdh.Add(@"\Thermal Zone Information(*)\High Precision Temperature");
        _zoneReasonCounter = _pdh.Add(@"\Thermal Zone Information(*)\Throttle Reasons");
        _pdh.Collect();

        _iFrequency = _perfCounter != IntPtr.Zero && _baseFreqCounter != IntPtr.Zero
            ? Add(new MetricInfo("cpu/frequency/effective", DeviceKeys.Cpu, "Effective frequency (average)", MetricKind.Frequency, Units.Megahertz, PdhSource, MetricRole.CpuFrequency))
            : -1;
        _iLimit = _limitCounter != IntPtr.Zero
            ? Add(new MetricInfo("cpu/performance-limit", DeviceKeys.Cpu, "Performance limit", MetricKind.Load, Units.Percent, PdhSource, MetricRole.CpuPerformanceLimit))
            : -1;

        _iMemAvailable = Add(new MetricInfo("memory/physical/available", DeviceKeys.Memory, "Available physical memory", MetricKind.Data, Units.Megabyte, ApiSource, MetricRole.RamAvailable));
        _iMemUsed = Add(new MetricInfo("memory/physical/used", DeviceKeys.Memory, "Used physical memory", MetricKind.Data, Units.Megabyte, ApiSource, MetricRole.RamUsed));
        _iMemTotal = Add(new MetricInfo("memory/physical/total", DeviceKeys.Memory, "Total physical memory", MetricKind.Data, Units.Megabyte, ApiSource, MetricRole.RamTotal));
        _iCommit = Add(new MetricInfo("memory/commit/used", DeviceKeys.Memory, "Commit charge", MetricKind.Data, Units.Megabyte, ApiSource, MetricRole.CommitUsed));
        _iCommitLimit = Add(new MetricInfo("memory/commit/limit", DeviceKeys.Memory, "Commit limit", MetricKind.Data, Units.Megabyte, ApiSource, MetricRole.CommitLimit));
        _iCommitPercent = Add(new MetricInfo("memory/commit/percent", DeviceKeys.Memory, "Commit charge, % of limit", MetricKind.Load, Units.Percent, ApiSource, MetricRole.CommitPercent));

        // ACPI thermal zones exist mostly on laptops; desktops usually expose none.
        foreach (var (instance, _) in PdhQuery.ReadArray(_zoneReasonCounter))
        {
            string key = "thermal/" + DeviceKeys.Slug(instance);
            if (_devices.Any(d => d.Key == key)) continue;
            _devices.Add(new DeviceInfo(key, DeviceKind.Thermal, "ACPI thermal zone " + instance.TrimStart('\\', '_')));
            int temp = Add(new MetricInfo(key + "/temperature", key, "Zone temperature", MetricKind.Temperature, Units.Celsius, PdhSource));
            int flag = Add(new MetricInfo(key + "/throttle", key, "Thermal throttling (reported by firmware)", MetricKind.Flag, Units.None, PdhSource, MetricRole.ThermalThrottleFlag));
            _zones.Add((instance, temp, flag));
        }

        ReadProcessorTimes(_previous);
        _hasPrevious = true;
    }

    private int Add(MetricInfo metric)
    {
        _metrics.Add(metric);
        return _metrics.Count - 1;
    }

    public void Poll(long tick, ReadingSink sink)
    {
        PollProcessorTimes(sink);
        PollMemory(sink);

        bool collected = _pdh?.Collect() ?? false;
        if (_iFrequency >= 0)
        {
            double? perf = collected ? PdhQuery.Read(_perfCounter) : null;
            double? baseMhz = collected ? PdhQuery.Read(_baseFreqCounter) : null;
            if (perf is > 0 && baseMhz is > 0) sink.Add(_iFrequency, baseMhz.Value * perf.Value / 100.0);
            else sink.Add(_iFrequency, SampleStatus.ReadError);
        }
        if (_iLimit >= 0)
        {
            double? limit = collected ? PdhQuery.Read(_limitCounter) : null;
            if (limit is > 0) sink.Add(_iLimit, limit.Value);
            else sink.Add(_iLimit, SampleStatus.ReadError);
        }

        if (_zones.Count > 0)
        {
            var temps = collected ? PdhQuery.ReadArray(_zoneTempCounter) : [];
            var reasons = collected ? PdhQuery.ReadArray(_zoneReasonCounter) : [];
            foreach (var zone in _zones)
            {
                int t = temps.FindIndex(x => x.Instance == zone.Instance);
                // The counter is in tenths of a kelvin.
                double celsius = t >= 0 ? temps[t].Value / 10.0 - 273.15 : double.NaN;
                if (t >= 0 && celsius is > 0 and < 150) sink.Add(zone.TempIndex, celsius);
                else sink.Add(zone.TempIndex, SampleStatus.ReadError);

                int r = reasons.FindIndex(x => x.Instance == zone.Instance);
                // Bit 0 of "Throttle Reasons" means the zone is throttled for thermal reasons.
                if (r >= 0) sink.Add(zone.FlagIndex, ((long)reasons[r].Value & 1) != 0 ? 1 : 0);
                else sink.Add(zone.FlagIndex, SampleStatus.ReadError);
            }
        }
    }

    private void PollProcessorTimes(ReadingSink sink)
    {
        if (!ReadProcessorTimes(_current) || !_hasPrevious)
        {
            sink.Add(_iLoadTotal, SampleStatus.ReadError);
            for (int i = 0; i < _processorCount; i++) sink.Add(_iLoadFirst + i, SampleStatus.ReadError);
            _hasPrevious = false;
            if (ReadProcessorTimes(_previous)) _hasPrevious = true;
            return;
        }

        long totalBusy = 0, totalAll = 0;
        for (int i = 0; i < _processorCount; i++)
        {
            // Kernel time includes idle time.
            long idle = _current[i].IdleTime - _previous[i].IdleTime;
            long all = (_current[i].KernelTime - _previous[i].KernelTime) + (_current[i].UserTime - _previous[i].UserTime);
            if (all <= 0 || idle < 0)
            {
                sink.Add(_iLoadFirst + i, SampleStatus.ReadError);
                continue;
            }
            sink.Add(_iLoadFirst + i, Math.Clamp(100.0 * (all - idle) / all, 0, 100));
            totalBusy += all - idle;
            totalAll += all;
        }
        if (totalAll > 0) sink.Add(_iLoadTotal, Math.Clamp(100.0 * totalBusy / totalAll, 0, 100));
        else sink.Add(_iLoadTotal, SampleStatus.ReadError);
        (_previous, _current) = (_current, _previous);
    }

    /// <summary>All logical processors; Environment.ProcessorCount may be limited to what this process is allowed to use.</summary>
    internal static int ProcessorCount()
    {
        int all = 0;
        for (ushort g = 0; g < Native.GetActiveProcessorGroupCount(); g++) all += (int)Native.GetActiveProcessorCount(g);
        return all > 0 ? all : Environment.ProcessorCount;
    }

    /// <summary>Windows gives the times by groups of up to 64 processors, one after another.</summary>
    internal static unsafe bool ReadProcessorTimes(Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[] target)
    {
        int at = 0, one = sizeof(Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION);
        fixed (Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION* p = target)
            for (ushort g = 0; g < Native.GetActiveProcessorGroupCount(); g++)
            {
                int count = (int)Native.GetActiveProcessorCount(g);
                if (at + count > target.Length) return false;
                uint size = (uint)(one * count);
                ushort group = g;
                if (Native.NtQuerySystemInformationEx(Native.SystemProcessorPerformanceInformation, &group, sizeof(ushort), p + at, size, out uint returned) != 0 || returned != size) return false;
                at += count;
            }
        return at == target.Length;
    }

    private void PollMemory(ReadingSink sink)
    {
        var info = new Native.PERFORMANCE_INFORMATION { cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.PERFORMANCE_INFORMATION>() };
        if (!Native.GetPerformanceInfo(ref info, info.cb) || info.PageSize == 0 || info.PhysicalTotal == 0)
        {
            foreach (int i in new[] { _iMemAvailable, _iMemUsed, _iMemTotal, _iCommit, _iCommitLimit, _iCommitPercent }) sink.Add(i, SampleStatus.ReadError);
            return;
        }
        double page = info.PageSize / BytesPerMb;
        // Physical memory and commit charge are different quantities and are reported separately.
        sink.Add(_iMemAvailable, info.PhysicalAvailable * page);
        sink.Add(_iMemUsed, (info.PhysicalTotal - info.PhysicalAvailable) * page);
        sink.Add(_iMemTotal, info.PhysicalTotal * page);
        sink.Add(_iCommit, info.CommitTotal * page);
        sink.Add(_iCommitLimit, info.CommitLimit * page);
        if (info.CommitLimit > 0) sink.Add(_iCommitPercent, 100.0 * info.CommitTotal / info.CommitLimit);
        else sink.Add(_iCommitPercent, SampleStatus.ReadError);
    }

    internal static string ReadCpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            string? name = key?.GetValue("ProcessorNameString") as string;
            if (!string.IsNullOrWhiteSpace(name)) return System.Text.RegularExpressions.Regex.Replace(name.Trim(), @"\s+", " ");
        }
        catch (Exception)
        {
            // fall through to the generic name
        }
        return "Processor";
    }

    public void Dispose()
    {
        _pdh?.Dispose();
        _pdh = null;
    }
}

/// <summary>Device keys shared by sources so that the same physical device gets one node.</summary>
public static class DeviceKeys
{
    public const string Cpu = "cpu";
    public const string Memory = "memory";

    public static string Slug(string text)
    {
        var chars = text.Trim().ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        string slug = System.Text.RegularExpressions.Regex.Replace(new string(chars), "-+", "-").Trim('-');
        return slug.Length == 0 ? "unknown" : slug;
    }

    /// <summary>Key of a disk by model name; identical models are numbered in enumeration order.</summary>
    public static string Disk(string model, Dictionary<string, int> seen)
    {
        string slug = Slug(model);
        int n = seen.TryGetValue(slug, out int count) ? count + 1 : 1;
        seen[slug] = n;
        return n == 1 ? "disk/" + slug : $"disk/{slug}-{n}";
    }
}
