namespace Volt.Core.Analysis;

/// <param name="Cpu">Percent of the whole processor.</param>
/// <param name="Cores">The same in cores: 1 = one core all the time.</param>
/// <param name="Memory">Bytes that only this program uses.</param>
/// <param name="Pid">The process of that name that works most.</param>
public sealed record BusyProgram(string Name, double Cpu, double Cores, long Memory, int Pid)
{
    /// <summary>The most a single process of it worked. Sixty tabs that do a little each keep no core busy.</summary>
    public double OneCore { get; init; } = Cores;
    /// <summary>Memory it has asked for, also what Windows has compressed or written to the drive since.</summary>
    public long Asked { get; init; } = Memory;
    /// <summary>Bytes read and written per second, wherever they came from.</summary>
    public double Moved { get; init; }
}

/// <summary>What the PC did during some seconds.</summary>
/// <param name="Drivers">Percent of the processor spent in interrupts and what they leave behind.</param>
/// <param name="DiskBusy">NaN when Windows did not tell in time.</param>
public sealed record SlowState(double Cpu, double Drivers, double DiskBusy, string Disk, long FreeMemory, long AllMemory, double GHz, double RatedGHz, IReadOnlyList<BusyProgram> Programs)
{
    /// <summary>Room left on the drive with Windows, when that is too little; 0 otherwise.</summary>
    public long ShortOfSpace { get; init; }
    /// <summary>Errors of its hardware the busy drive has reported lately.</summary>
    public int DriveErrors { get; init; }
    /// <summary>There are several drives of this model, and it cannot be told which of them reported the errors.</summary>
    public bool ErrorsOfAlike { get; init; }
    /// <summary>
    /// Who really kept the drive busy, from a trace of its requests, the greatest first; empty without administrator rights. The counters
    /// of a process also hold what came from memory and never touched the drive, and miss what Windows fetched because of it.
    /// </summary>
    public IReadOnlyList<DiskUser> DriveUsers { get; init; } = [];
    /// <summary>The most the power plan lets the processor do, in percent.</summary>
    public int PlanPercent { get; init; } = 100;
    /// <summary>Percent of the processor that went to programs which began and ended within these seconds.</summary>
    public double Short { get; init; }
    /// <summary>Who started most of them; null when nobody stands out.</summary>
    public BusyProgram? Starter { get; init; }
}

/// <param name="Key">stuck, memory, paging, hoard, dying, dyingAlike, disk, short, cpu, many, drivers, thread, plan, full or fine.</param>
public sealed record SlowVerdict(string Key, BusyProgram? Program = null);

/// <summary>
/// "My PC is slow" names no part, and whoever says it does not know which one it is. The answer is one cause: the one that
/// everything else would wait for.
/// </summary>
public static class SlowReport
{
    /// <summary>Parts of Windows that hold or move what belongs to others.</summary>
    private static bool IsPart(BusyProgram p) => p.Name is "System" or "Memory Compression" or "Secure System" or "Registry";

    /// <summary>Everything somebody opens by hand is started by the Explorer, and every service and task by these. They are not the reason.</summary>
    private static bool StartsForOthers(BusyProgram p) => IsPart(p) || p.Name.ToLowerInvariant() is "explorer.exe" or "services.exe" or "svchost.exe" or "userinit.exe" or "winlogon.exe" or "wininit.exe"
        or "smss.exe" or "csrss.exe" or "sihost.exe" or "taskhostw.exe" or "runtimebroker.exe";

    public static SlowVerdict Judge(SlowState s)
    {
        var top = s.Programs.MaxBy(p => p.Cpu);
        // Every program looks greedy on a processor that crawls.
        if (s.GHz > 0 && s.RatedGHz > 0 && s.GHz < s.RatedGHz / 2) return new("stuck");
        // Without room Windows writes memory to the drive, so a busy drive is only the consequence.
        if (s.AllMemory > 0 && s.FreeMemory < Math.Min(s.AllMemory * 0.05, 1L << 30)) return Memory(s);
        if (s.DiskBusy >= 80 && s.Cpu < 90)
        {
            // Whoever looks for a program now loses the time in which the files can still be copied.
            if (s.DriveErrors >= 2) return new(s.ErrorsOfAlike ? "dyingAlike" : "dying");
            // The drive is busy with memory that did not fit. Some of it may look free, because Windows has just moved it out.
            if (s.DriveUsers.Where(u => WaitChain.PageFile(u.Folder)).Sum(u => u.Share) >= 0.5 && s.Programs.Where(p => !IsPart(p)).MaxBy(p => p.Asked) is { Asked: >= 1L << 30 } hungry)
                return new("paging", hungry with { Memory = hungry.Asked });
            if (s.DriveUsers is [var seen, ..])
                return new("disk", seen.Share >= 0.5 && seen.Name.Length > 0 && seen.Name != "System" ? Seen(s, seen) : null);
            // Named only when most of it is his: what passes through the memory of Windows is counted as well.
            var mover = s.Programs.Where(p => !IsPart(p)).MaxBy(p => p.Moved);
            return new("disk", mover is not null && mover.Moved >= 1 << 20 && mover.Moved >= s.Programs.Sum(p => p.Moved) * 0.5 ? mover : null);
        }
        if (s.Drivers >= 10) return new("drivers");
        // They are gone before anybody could close them; only who starts them can be stopped.
        if (s.Cpu >= 70 && s.Short >= s.Cpu * 0.4) return new("short", s.Starter is { } by && !StartsForOthers(by) ? by : null);
        if (s.Cpu >= 70) return top is not null && top.Cpu >= s.Cpu * 0.4 ? new("cpu", top) : new("many", top);
        // A program that waits for one thread is slow by itself, however much of the processor is free.
        // One that works on several cores is not stuck, but it must not hide another one that is.
        if (s.Programs.Where(p => p.OneCore is >= 0.9 and < 1.5).MaxBy(p => p.OneCore) is { } one) return new("thread", one);
        if (s.PlanPercent is > 0 and <= 80) return new("plan");
        return new(s.ShortOfSpace > 0 ? "full" : "fine");
    }

    /// <summary>
    /// All services of Windows run as "svchost", and each process stands in the list for itself. Any other than the very one that was seen
    /// would put the blame on services that have nothing to do with it.
    /// </summary>
    private static BusyProgram Seen(SlowState s, DiskUser seen)
    {
        var same = s.Programs.Where(p => Path.GetFileNameWithoutExtension(p.Name).Equals(seen.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        return same.FirstOrDefault(p => p.Pid == seen.Pid) ?? (seen.Name.Equals("svchost", StringComparison.OrdinalIgnoreCase) ? null : same.FirstOrDefault()) ?? new(seen.Name + ".exe", 0, 0, 0, seen.Pid);
    }

    private static SlowVerdict Memory(SlowState s)
    {
        long compressed = s.Programs.Where(p => p.Name == "Memory Compression").Sum(p => p.Memory), used = s.AllMemory - s.FreeMemory;
        // Drivers and virtual machines appear in no list of programs. "Close the largest one" would help nobody then.
        if (s.Programs.Sum(p => p.Memory) < used * 0.4) return new("hoard");
        var programs = s.Programs.Where(p => !IsPart(p)).ToList();
        var largest = programs.MaxBy(p => p.Memory);
        // What a leak has taken and never touches is compressed, and then others look larger than the culprit.
        if (largest is null || compressed > largest.Memory) largest = programs.MaxBy(p => p.Asked) is { } asked ? asked with { Memory = asked.Asked } : largest;
        return new("memory", largest);
    }
}
