using System.Runtime.InteropServices;

namespace Volt.Bench;

/// <summary>Which logical processors belong to which physical core. Covers the first 64, like <see cref="ThreadPin"/>.</summary>
public static class CoreMap
{
    /// <summary>Logical processors of every physical core, in the order Windows and the BIOS number them.</summary>
    public static IReadOnlyList<int[]> Read()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                const int entry = 32;
                uint bytes = 0;
                GetLogicalProcessorInformation(null, ref bytes);
                var data = new byte[bytes];
                if (bytes > 0 && GetLogicalProcessorInformation(data, ref bytes))
                {
                    var cores = new List<int[]>();
                    for (int at = 0; at + entry <= bytes; at += entry)
                    {
                        if (BitConverter.ToInt32(data, at + 8) != 0) continue; // 0 = physical core
                        ulong mask = BitConverter.ToUInt64(data, at);
                        cores.Add(Enumerable.Range(0, 64).Where(b => (mask >> b & 1) != 0).ToArray());
                    }
                    if (cores.Count > 0) return cores.OrderBy(c => c[0]).ToList();
                }
            }
        }
        catch (Exception) { /* every logical processor counts as a core then */ }
        return Enumerable.Range(0, Math.Min(64, Environment.ProcessorCount)).Select(i => new[] { i }).ToList();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformation(byte[]? buffer, ref uint bytes);
}
