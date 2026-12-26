using System.Diagnostics;
using Volt.Windows.Optimization;

namespace Volt.Windows.Crashes;

/// <summary>
/// Warns before Windows has no memory left to promise. The share of the present limit says little: a page file that Windows
/// manages grows by itself when it is needed, so what counts is how far it can still grow.
/// </summary>
public sealed class MemoryWatch
{
    /// <summary>Warn when less than this can still be promised, end of the warning at twice as much.</summary>
    public const double LeastMB = 2048, LeastShare = 0.06;
    /// <summary>Looks in a row, about seconds: a program that starts may ask for much and give it back.</summary>
    public const int Patience = 5;

    private int _low;
    public bool Warning { get; private set; }

    /// <summary>One look; true when a new warning begins.</summary>
    /// <param name="growthMB">How much larger the page files can still become.</param>
    public bool Look(double promisedMB, double limitMB, double growthMB)
    {
        double possible = limitMB + Math.Max(0, growthMB), left = possible - promisedMB, least = Math.Max(LeastMB, possible * LeastShare);
        if (Warning)
        {
            if (left > 2 * least) (Warning, _low) = (false, 0);
            return false;
        }
        _low = left < least ? _low + 1 : 0;
        return Warning = _low >= Patience;
    }

    /// <summary>
    /// Room for the page files to grow. Managed by Windows: up to three times the memory, but at most an eighth of the drive;
    /// otherwise up to the set maximum. Never more than is free on the drive.
    /// </summary>
    internal static double GrowthMB(PageFileState state, Func<string, (long TotalMB, long FreeMB)> drive)
    {
        double sum = 0;
        foreach (var file in state.Usage)
        {
            var setting = state.Settings.FirstOrDefault(s => s.Path.Equals(file.Path, StringComparison.OrdinalIgnoreCase));
            var (total, free) = drive(file.Path);
            double most = state.AutomaticAllDrives || setting is { SystemManaged: true } ? Math.Min(Math.Max(3.0 * state.RamMB, 4096), total / 8.0) : setting?.MaximumMB ?? 0;
            sum += Math.Clamp(most - file.AllocatedMB, 0, Math.Max(0, free - 1024));
        }
        return sum;
    }

    /// <summary>For this PC; asks WMI and takes a moment. 0 when unknown, so that the present limit counts.</summary>
    public static double GrowthMB()
    {
        try
        {
            return GrowthMB(PageFile.Read(), path => new DriveInfo(Path.GetPathRoot(path)!) is var d ? (d.TotalSize >> 20, d.AvailableFreeSpace >> 20) : default);
        }
        catch (Exception) { return 0; }
    }

    /// <summary>The program with the most memory that is not in front: something the player can close without leaving the game.</summary>
    public static (string Name, double GB)? LargestBesides(int front)
    {
        (string Name, long, int Id)? best = null;
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.Id == front || p.Id == Environment.ProcessId || p.ProcessName is "dwm" or "explorer" or "System" or "svchost" or "csrss" or "Memory Compression") continue;
                    if (best is null || p.PagedMemorySize64 > best.Value.Item2) best = (p.ProcessName, p.PagedMemorySize64, p.Id);
                }
                catch (Exception) { /* it has just ended */ }
        return best is { } b ? (ProgramNames.Shown(b.Id, b.Name), b.Item2 / (double)(1L << 30)) : null;
    }
}
