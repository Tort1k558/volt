namespace Volt.Windows.Inventory;

/// <param name="CpuSeconds">Processor time in the first 90 seconds after signing in; 0 or less when it is not known.</param>
/// <param name="Blamed">Seconds Windows says it held up the start, already held against what it can have cost; 0 when it was not blamed.</param>
public readonly record struct StartProgram(string Name, double CpuSeconds, double Blamed, int Boots);

/// <param name="Key">programs, many, others, drive or fine; text key behind "boot.".</param>
/// <param name="Count">How many programs work together; only for "many".</param>
public sealed record StartVerdict(string Key, IReadOnlyList<string> Names, int Count = 0, double Seconds = 0);

/// <summary>
/// Why a start takes long. Windows blames single programs that are slower than before. It names nobody when twelve small ones follow each
/// other, and when the drive is slow it blames Explorer, which only waits. Both measured with a real Windows 11, see tools/dev/start.
/// </summary>
public static class StartCause
{
    /// <summary>So long Windows goes on counting after the desktop even when no program starts: 16 to 20 seconds on fresh installations.</summary>
    public const double Nothing = 16;
    private const double Small = 1, Together = 10;
    private const int Several = 4;

    /// <summary>
    /// A program with two threads worked for 54 seconds by the count of Windows, and without it the start was 28 seconds shorter. More than
    /// the time above <see cref="Nothing"/> nobody can have cost.
    /// </summary>
    internal static double Held(double blamed, double postBoot) => double.IsFinite(postBoot) ? Math.Min(blamed, Math.Max(0, postBoot - Nothing)) : blamed;

    private static readonly HashSet<string> Waiting = new(["explorer.exe", "MsMpEng.exe", "dwm.exe", "userinit.exe", "sihost.exe", "winlogon.exe", "LogonUI.exe", "smss.exe", "csrss.exe", "svchost.exe", "services.exe", "lsass.exe",
        "StartMenuExperienceHost.exe", "ShellExperienceHost.exe", "SearchHost.exe", "ctfmon.exe", "fontdrvhost.exe"], StringComparer.OrdinalIgnoreCase);

    /// <summary>A part of Windows that every start needs. When it is slow, something else makes it wait.</summary>
    public static bool OnlyWaits(BootDegrader d) => Waiting.Contains(Path.GetFileName(d.Path.Length > 0 ? d.Path : d.Name));

    /// <param name="main">Seconds to the desktop.</param>
    /// <param name="post">Seconds after it.</param>
    /// <param name="listed">Programs of the list that are turned on.</param>
    /// <param name="outside">Blamed by Windows and not in the list.</param>
    public static StartVerdict Of(double main, double post, IReadOnlyList<StartProgram> listed, IReadOnlyList<string> outside)
    {
        var blamed = listed.Where(p => p.Blamed >= 5 || p.Blamed >= 2 && p.Boots >= 2).OrderByDescending(p => p.Blamed).ToList();
        // Programs of the list begin after the desktop is there, so none of them explains a long way to it.
        if (main > BootPerformance.SlowMainPath && outside.Count == 0) return new("drive", blamed.Take(3).Select(p => p.Name).ToList());
        var small = listed.Where(p => p.CpuSeconds >= Small).OrderByDescending(p => p.CpuSeconds).ToList();
        double sum = small.Sum(p => p.CpuSeconds);
        bool busy = post > Nothing + Together;
        if (busy && small.Count >= Several && sum >= Together && !(blamed.Count > 0 && blamed[0].Blamed >= sum / 2))
            return new("many", small.Take(3).Select(p => p.Name).ToList(), small.Count, sum);
        if (blamed.Count > 0) return new("programs", blamed.Take(3).Select(p => p.Name).ToList());
        if (outside.Count > 0) return new("others", outside);
        return new(post > BootPerformance.SlowPostBoot ? "drive" : "fine", []);
    }
}
