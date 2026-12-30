using System.Text.RegularExpressions;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

/// <summary>Why a sensor is not worth a line in the list; None = it is.</summary>
public enum SensorDoubt { None, Access, Unsupported, NoSensor, FanStill }

/// <summary>
/// Names people understand instead of those of the sensor library ("CCD1 (Tdie)", "GPU VR VDDC"). What is recorded and exported keeps
/// the original name, and the search knows both.
/// </summary>
internal static partial class SensorNames
{
    /// <summary>Names of LibreHardwareMonitor 0.9.6. "*" stands for a number, which the text gets as {0}.</summary>
    internal static readonly (DeviceKind Device, MetricKind Kind, string Name, string Key)[] Known =
    [
        (DeviceKind.Cpu, MetricKind.Temperature, "Core Max", "coreMax"),
        (DeviceKind.Cpu, MetricKind.Temperature, "Core Average", "coreAverage"),
        (DeviceKind.Cpu, MetricKind.Temperature, "CPU Core #* Distance to TjMax", "distance"),
        (DeviceKind.Cpu, MetricKind.Temperature, "P-Core #* Distance to TjMax", "distanceP"),
        (DeviceKind.Cpu, MetricKind.Temperature, "E-Core #* Distance to TjMax", "distanceE"),
        (DeviceKind.Cpu, MetricKind.Temperature, "CCD* (Tdie)", "ccd"),
        (DeviceKind.Cpu, MetricKind.Temperature, "CCDs Max (Tdie)", "ccdMax"),
        (DeviceKind.Cpu, MetricKind.Temperature, "CCDs Average (Tdie)", "ccdAverage"),
        (DeviceKind.Cpu, MetricKind.Power, "Package", "cpuPower"),
        (DeviceKind.Cpu, MetricKind.Power, "CPU Package", "cpuPower"),
        (DeviceKind.Cpu, MetricKind.Power, "CPU Cores", "coresPower"),
        (DeviceKind.Cpu, MetricKind.Power, "CPU Graphics", "graphicsPower"),
        (DeviceKind.Cpu, MetricKind.Power, "CPU Memory", "memoryPower"),
        (DeviceKind.Cpu, MetricKind.Power, "Core #* (SMU)", "corePower"),
        (DeviceKind.Cpu, MetricKind.Voltage, "Core (SVI2 TFN)", "coreVoltage"),
        (DeviceKind.Cpu, MetricKind.Voltage, "CPU Core", "coreVoltage"),
        (DeviceKind.Cpu, MetricKind.Voltage, "SoC (SVI2 TFN)", "socVoltage"),
        (DeviceKind.Cpu, MetricKind.Voltage, "Core #* VID", "vid"),
        (DeviceKind.Cpu, MetricKind.Voltage, "CPU Core #*", "vid"),
        (DeviceKind.Cpu, MetricKind.Frequency, "Bus Speed", "bus"),
        (DeviceKind.Cpu, MetricKind.Frequency, "Core #*", "coreClock"),
        (DeviceKind.Cpu, MetricKind.Frequency, "CPU Core #*", "coreClock"),
        (DeviceKind.Cpu, MetricKind.Frequency, "Core #* (Effective)", "coreEffective"),
        (DeviceKind.Cpu, MetricKind.Frequency, "Cores (Average)", "clockAverage"),
        (DeviceKind.Cpu, MetricKind.Frequency, "Cores (Average Effective)", "clockAverageEffective"),
        (DeviceKind.Gpu, MetricKind.Temperature, "GPU Hot Spot", "hotSpot"),
        (DeviceKind.Gpu, MetricKind.Temperature, "GPU Memory Junction", "vramHeat"),
        (DeviceKind.Gpu, MetricKind.Temperature, "GPU Memory", "vramHeat"),
        (DeviceKind.Gpu, MetricKind.Temperature, "GPU VR VDDC", "vrCore"),
        (DeviceKind.Gpu, MetricKind.Temperature, "GPU VR MVDD", "vrMemory"),
        (DeviceKind.Gpu, MetricKind.Temperature, "GPU VR SoC", "vrSoc"),
        (DeviceKind.Gpu, MetricKind.Frequency, "GPU Core", "gpuClock"),
        (DeviceKind.Gpu, MetricKind.Frequency, "GPU Memory", "vramClock"),
        (DeviceKind.Gpu, MetricKind.Power, "GPU Package", "gpuPower"),
        (DeviceKind.Gpu, MetricKind.Power, "GPU Power", "gpuPower"),
        (DeviceKind.Gpu, MetricKind.Power, "GPU Core", "gpuChipPower"),
        (DeviceKind.Gpu, MetricKind.Voltage, "GPU Core", "gpuVoltage"),
        (DeviceKind.Gpu, MetricKind.Voltage, "GPU Core Voltage", "gpuVoltage"),
        (DeviceKind.Gpu, MetricKind.FanSpeed, "GPU", "gpuFan"),
        (DeviceKind.Gpu, MetricKind.FanSpeed, "GPU Fan", "gpuFan"),
        (DeviceKind.Gpu, MetricKind.FanSpeed, "GPU Fan *", "gpuFanN"),
        (DeviceKind.Gpu, MetricKind.Level, "GPU Fan", "gpuFanLevel"),
        (DeviceKind.Gpu, MetricKind.Load, "GPU Memory Controller", "vramBusy"),
        (DeviceKind.Gpu, MetricKind.Load, "GPU Video Engine", "videoEngine"),
        (DeviceKind.Motherboard, MetricKind.Temperature, "Temperature #*", "unnamedHeat"),
        (DeviceKind.Motherboard, MetricKind.FanSpeed, "Fan #*", "unnamedFan"),
        (DeviceKind.Motherboard, MetricKind.Level, "Fan #*", "unnamedFanLevel"),
        (DeviceKind.Storage, MetricKind.Temperature, "Composite Temperature", "driveHeat"),
        (DeviceKind.Storage, MetricKind.Temperature, "Temperature", "driveHeat"),
        (DeviceKind.Storage, MetricKind.Temperature, "Temperature #*", "driveHeatN"),
        (DeviceKind.Storage, MetricKind.Temperature, "Warning Temperature", "driveWarning"),
        (DeviceKind.Storage, MetricKind.Temperature, "Critical Temperature", "driveCritical"),
        (DeviceKind.Storage, MetricKind.Level, "Percentage Used", "driveUsed"),
        (DeviceKind.Storage, MetricKind.Level, "Available Spare", "driveSpare"),
        (DeviceKind.Storage, MetricKind.Level, "Available Spare Threshold", "driveSpareLimit"),
        (DeviceKind.Storage, MetricKind.Load, "Total Activity", "driveBusy"),
        (DeviceKind.Storage, MetricKind.Load, "Read Activity", "driveReadBusy"),
        (DeviceKind.Storage, MetricKind.Load, "Write Activity", "driveWriteBusy"),
        (DeviceKind.Storage, MetricKind.Other, "Read Rate", "driveRead"),
        (DeviceKind.Storage, MetricKind.Other, "Write Rate", "driveWrite"),
    ];

    private static readonly Dictionary<(DeviceKind, MetricKind, string), string> Keys = Known.ToDictionary(k => (k.Device, k.Kind, k.Name), k => k.Key);

    [GeneratedRegex(@"\d+")] private static partial Regex Number();

    private static (string? Key, string Number) Find(MetricInfo m, DeviceKind device)
    {
        if (Keys.TryGetValue((device, m.Kind, m.Name), out string? key)) return (key, "");
        // Only one number, or it would not be clear which one is meant.
        return Number().Matches(m.Name) is [var n] && Keys.TryGetValue((device, m.Kind, m.Name[..n.Index] + "*" + m.Name[(n.Index + n.Length)..]), out key) ? (key, n.Value) : (null, "");
    }

    public static string Of(MetricInfo m, DeviceKind device) => m.Role switch
    {
        MetricRole.CpuLoadTotal => Loc.T("sensors.cpuLoad"),
        MetricRole.CpuLoadCore when m.Name.StartsWith("Logical processor #", StringComparison.Ordinal) => Loc.F("sensors.core", m.Name.Split('#')[1]),
        MetricRole.GpuLoad => Loc.T("sensors.gpuLoad"),
        MetricRole.CpuTemperature => Loc.T("sensors.cpuTemp"),
        MetricRole.GpuTemperature => Loc.T("sensors.gpuTemp"),
        MetricRole.CpuFrequency when m.Key == "cpu/frequency/effective" => Loc.T("sensors.cpuFreq"),
        MetricRole.RamUsed => Loc.T("sensors.ramUsed"),
        MetricRole.RamAvailable => Loc.T("sensors.ramFree"),
        MetricRole.RamTotal => Loc.T("sensors.ramTotal"),
        MetricRole.GpuMemoryUsed => Loc.T("sensors.vram"),
        MetricRole.CommitLimit => Loc.T("sensors.commitLimit"),
        MetricRole.CommitUsed => Loc.T("sensors.commit"),
        MetricRole.CommitPercent => Loc.T("sensors.commitPercent"),
        MetricRole.CpuPerformanceLimit => Loc.T("sensors.cpuLimit"),
        _ => Find(m, device) is ({ } key, var number) ? Loc.F("sname." + key, number) : m.Name,
    };

    /// <summary>What the value means, where the name alone leaves people puzzled; "" otherwise.</summary>
    public static string Hint(MetricInfo m, DeviceKind device) => Find(m, device).Key is { } key && Loc.Instance.Localizer.Has($"sname.{key}.hint") ? Loc.T($"sname.{key}.hint") : "";

    /// <summary>
    /// Boards have more connectors than a PC has fans and sensors. An open one reads 127 °C, −55 °C or 0. A fan that stands still may
    /// also be a broken one, so these are counted apart, and the one of the processor is never left out.
    /// </summary>
    public static SensorDoubt Doubt(MetricInfo m, DeviceKind device, LiveValue v)
    {
        const int enough = 3;
        if (v.Status == SampleStatus.AccessDenied) return SensorDoubt.Access;
        if (v.Status == SampleStatus.NotSupported) return SensorDoubt.Unsupported;
        if (device != DeviceKind.Motherboard) return SensorDoubt.None;
        if (m.Kind == MetricKind.Temperature && (v is { HasEverReported: true, OkCount: 0, Status: SampleStatus.ReadError } || v.OkCount >= enough && (v.Min >= 110 || v.Max <= 5))) return SensorDoubt.NoSensor;
        return m.Kind == MetricKind.FanSpeed && v.OkCount >= enough && v.Max == 0 && !m.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ? SensorDoubt.FanStill : SensorDoubt.None;
    }

    /// <summary>Every word has to be found somewhere, in any order: "temperature board" as well as "Tctl".</summary>
    public static bool Matches(string query, params string[] texts)
    {
        query = query.Trim();
        if (query.Length == 0 || texts.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase))) return true;
        var words = texts.SelectMany(SearchMatch.Words).ToHashSet();
        // A number has to be the same one: "3" is no beginning of "3600".
        return SearchMatch.Words(query) is { Count: > 0 } asked && asked.All(a => a.All(char.IsDigit) ? words.Contains(a) : words.Any(w => SearchMatch.Alike(a, w) >= 2));
    }
}
