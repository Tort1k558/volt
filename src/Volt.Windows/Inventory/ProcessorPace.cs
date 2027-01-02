using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Volt.Windows.Inventory;

/// <summary>
/// The real clock of the processor under work. Laptops get stuck at 0.39 GHz, and the counters of Windows are no witness then: they
/// are calculated from what the firmware says. Here every step waits for the one before and takes a known number of clocks.
/// </summary>
public static class ProcessorPace
{
    /// <summary>A multiplication takes three clocks and an addition one, on every x64 processor of the last fifteen years.</summary>
    private const int ClocksPerStep = 4, Steps = 1_000_000;

    /// <summary>The best of a quarter of a second on one thread: the processor needs a moment to speed up, and others work as well.</summary>
    public static double MeasureGHz()
    {
        double best = 0;
        var clock = Stopwatch.StartNew();
        ulong x = 1;
        // On a full processor the quarter of a second may be over after one step that was set aside in the middle, and the clock would look stuck.
        for (int steps = 0; clock.ElapsedMilliseconds < 250 || steps < 20; steps++)
        {
            long from = Stopwatch.GetTimestamp();
            x = Chain(x);
            best = Math.Max(best, (double)Steps * ClocksPerStep / Stopwatch.GetElapsedTime(from).TotalNanoseconds);
        }
        GC.KeepAlive(x);
        return best;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static ulong Chain(ulong x)
    {
        for (int i = 0; i < Steps; i++) x = x * 6364136223846793005 + 1442695040888963407;
        return x;
    }

    /// <summary>What Windows calls the ordinary clock of this processor, 0 when it does not say.</summary>
    public static double RatedGHz()
    {
        using var s = new System.Management.ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT MaxClockSpeed FROM Win32_Processor");
        using var c = s.Get();
        foreach (var o in c) using (o) return Convert.ToInt32(o["MaxClockSpeed"] ?? 0, System.Globalization.CultureInfo.InvariantCulture) / 1000.0;
        return 0;
    }

    /// <summary>Half of the ordinary clock is no saving of power any more, not even on an economical laptop.</summary>
    internal static bool Stuck(double measured, double rated) => measured > 0 && rated > 0 && measured < rated / 2;
}
