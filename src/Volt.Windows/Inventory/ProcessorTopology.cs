using System.Runtime.InteropServices;

namespace Volt.Windows.Inventory;

public sealed partial class HardwareDetails
{
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemCpuSetInformation([Out] byte[]? data, uint length, out uint returned, IntPtr process, uint flags);

    private void Topology()
    {
        GetSystemCpuSetInformation(null, 0, out uint length, IntPtr.Zero, 0);
        if (length is 0 or > 1048576) return;
        byte[] buffer = new byte[length];
        if (!GetSystemCpuSetInformation(buffer, length, out uint actual, IntPtr.Zero, 0) || actual > length) return;
        // Variable-size SYSTEM_CPU_SET_INFORMATION; core and logical indices are processor-group relative.
        var cores = new Dictionary<(ushort Group, byte Core, byte Node, byte Cache, byte Efficiency), List<byte>>();
        for (int i = 0; i + 20 <= actual;)
        {
            int size = BitConverter.ToInt32(buffer, i);
            if (size < 20 || size > actual - i) break;
            if (BitConverter.ToInt32(buffer, i + 4) == 0)
            {
                var key = (BitConverter.ToUInt16(buffer, i + 12), buffer[i + 15], buffer[i + 17], buffer[i + 16], buffer[i + 18]);
                if (!cores.TryGetValue(key, out var threads)) cores[key] = threads = [];
                threads.Add(buffer[i + 14]);
            }
            i += size;
        }
        foreach (var (k, threads) in cores)
            Add("topology", $"G{k.Group} · Core {k.Core}", $"CPU {string.Join(", ", threads)} · NUMA {k.Node} · LLC {k.Cache} · EfficiencyClass {k.Efficiency}");
        Query("SELECT PercentC1Time, PercentC2Time, PercentC3Time FROM Win32_PerfFormattedData_Counters_ProcessorInformation WHERE Name='_Total'", o =>
        {
            foreach (string state in new[] { "C1", "C2", "C3" })
                if (o["Percent" + state + "Time"] is { } n) Add("cpu", state + " · Windows", $"{n} %");
        });
    }
}
