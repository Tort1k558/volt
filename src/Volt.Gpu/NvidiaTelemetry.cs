using System.Runtime.InteropServices;
using System.Text;

namespace Volt.Gpu;

/// <summary>Read-only snapshot. NVML is optional, supplied by the display driver.</summary>
public static class NvidiaTelemetry
{
    public sealed record State(string Name, uint? LimitMilliwatts, uint? DefaultMilliwatts, uint? BusBits, string? Events, uint? MaxCelsius = null);
    private const string Library = "nvml.dll";

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlInit_v2();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlShutdown();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetName(IntPtr device, [Out] byte[] name, uint size);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetPowerManagementLimit(IntPtr device, out uint value);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetPowerManagementDefaultLimit(IntPtr device, out uint value);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetMemoryBusWidth(IntPtr device, out uint value);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetCurrentClocksThrottleReasons(IntPtr device, out ulong value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetTemperatureThreshold(IntPtr device, int kind, out uint value);

    /// <summary>
    /// The temperature the card is allowed to reach before its driver slows it down. Newer cards may stop telling it this way
    /// (nvml.h says so for Ada and later); then it is not known.
    /// </summary>
    private static uint? Hottest(IntPtr device)
    {
        const int slowdown = 1, highest = 3;
        foreach (int kind in new[] { highest, slowdown })
            if (ReadValue(device, (IntPtr d, out uint v) => nvmlDeviceGetTemperatureThreshold(d, kind, out v)) is >= 60 and <= 115 and var limit) return limit;
        return null;
    }

    private delegate int Getter(IntPtr device, out uint value);

    private static uint? ReadValue(IntPtr device, Getter get)
    {
        try { return get(device, out uint value) == 0 ? value : null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    internal static string Describe(ulong mask)
    {
        if (mask == 0) return "None";
        string[] labels = ["Idle", "Application clocks", "SW power cap", "HW slowdown", "Sync boost",
                           "SW thermal", "HW thermal", "HW power brake", "Display clocks"];
        var result = new List<string>();
        for (int i = 0; i < labels.Length; i++)
            if ((mask & (1UL << i)) != 0) result.Add(labels[i]);
        if (mask >= (1UL << labels.Length)) result.Add($"0x{mask:X}");
        return string.Join(" · ", result);
    }

    public static List<State> Read()
    {
        var result = new List<State>();
        try
        {
            if (nvmlInit_v2() != 0) return result;
            try
            {
                if (nvmlDeviceGetCount_v2(out uint count) != 0) return result;
                for (uint i = 0; i < Math.Min(count, 64u); i++)
                {
                    if (nvmlDeviceGetHandleByIndex_v2(i, out var device) != 0) continue;
                    byte[] buffer = new byte[128];
                    if (nvmlDeviceGetName(device, buffer, (uint)buffer.Length) != 0) continue;
                    string? events = null;
                    try
                    {
                        if (nvmlDeviceGetCurrentClocksThrottleReasons(device, out ulong mask) == 0) events = Describe(mask);
                    }
                    catch (EntryPointNotFoundException) { }
                    result.Add(new(Encoding.UTF8.GetString(buffer).TrimEnd('\0'),
                        ReadValue(device, nvmlDeviceGetPowerManagementLimit),
                        ReadValue(device, nvmlDeviceGetPowerManagementDefaultLimit),
                        ReadValue(device, nvmlDeviceGetMemoryBusWidth), events, Hottest(device)));
                }
            }
            finally { nvmlShutdown(); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
        return result;
    }
}
