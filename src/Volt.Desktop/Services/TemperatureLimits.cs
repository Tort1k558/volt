using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Windows.Inventory;

namespace Volt.Desktop.Services;

/// <summary>The highest temperatures the processor and the graphics cards of this PC are made for, as far as they are known.</summary>
/// <param name="Cards">By the key of the device. Cards of NVIDIA tell it through their driver, those of AMD and Intel do not.</param>
public sealed record TemperatureLimits(double? Cpu, IReadOnlyDictionary<string, double> Cards)
{
    public static readonly TemperatureLimits Unknown = new(null, new Dictionary<string, double>());

    public double? Of(MetricInfo m) => m.Role switch
    {
        MetricRole.CpuTemperature => Cpu,
        MetricRole.GpuTemperature => Cards.TryGetValue(m.DeviceKey, out double limit) ? limit : null,
        _ => null,
    };

    /// <summary>The driver leaves out "NVIDIA" in some versions.</summary>
    internal static Dictionary<string, double> Match(IEnumerable<DeviceInfo> devices, IEnumerable<(string Name, double Limit)> told)
    {
        static string Plain(string name) => name.Replace("NVIDIA", "", StringComparison.OrdinalIgnoreCase).Trim();
        var all = told.ToList();
        var found = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var d in devices.Where(d => d.Kind == DeviceKind.Gpu))
            if (all.Where(t => Plain(t.Name).Equals(Plain(d.Name), StringComparison.OrdinalIgnoreCase)).Select(t => t.Limit).ToList() is { Count: > 0 } limits) found[d.Key] = limits.Min();
        return found;
    }

    public static TemperatureLimits Read(string processor, double? fromChip, IReadOnlyList<DeviceInfo> devices)
    {
        double? cpu = null;
        try { cpu = HeatLimits.Processor(processor, ReferenceCatalog.Default.Value, fromChip); } catch (Exception) { /* stays unknown */ }
        Dictionary<string, double> cards = [];
        try
        {
            if (devices.Any(d => d.Kind == DeviceKind.Gpu && d.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)))
                cards = Match(devices, Volt.Gpu.NvidiaTelemetry.Read().Where(c => c.MaxCelsius is not null).Select(c => (c.Name, (double)c.MaxCelsius!.Value)));
        }
        catch (Exception) { /* stays unknown */ }
        return new(cpu, cards);
    }

    /// <summary>With two cards that tell their temperature nobody knows whose the highest one was.</summary>
    public HeatReport Apply(HeatReport report, IReadOnlyList<MetricInfo> metrics) => report with
    {
        CpuLimit = Cpu ?? double.NaN,
        GpuLimit = Cards.Count == 1 && metrics.Count(m => m.Role == MetricRole.GpuTemperature) == 1 ? Cards.Values.First() : double.NaN,
    };
}
