namespace Volt.Core.Analysis;

/// <param name="Cpu">Percent of the whole processor.</param>
/// <param name="Cores">The same in cores: 1 = one core all the time.</param>
/// <param name="Memory">Bytes that only this program uses.</param>
/// <param name="Pid">The process of that name that works most.</param>
public sealed record BusyProgram(string Name, double Cpu, double Cores, long Memory, int Pid);

/// <summary>What the PC did during some seconds.</summary>
/// <param name="Drivers">Percent of the processor spent in interrupts and what they leave behind.</param>
public sealed record SlowState(double Cpu, double Drivers, double DiskBusy, string Disk, long FreeMemory, long AllMemory, double GHz, double RatedGHz, IReadOnlyList<BusyProgram> Programs);

/// <param name="Key">stuck, memory, disk, cpu, many, drivers, thread or fine.</param>
public sealed record SlowVerdict(string Key, BusyProgram? Program = null);

/// <summary>
/// "My PC is slow" names no part, and whoever says it does not know which one it is. The answer is one cause: the one that
/// everything else would wait for.
/// </summary>
public static class SlowReport
{
    public static SlowVerdict Judge(SlowState s)
    {
        var top = s.Programs.MaxBy(p => p.Cpu);
        // Every program looks greedy on a processor that crawls.
        if (s.GHz > 0 && s.RatedGHz > 0 && s.GHz < s.RatedGHz / 2) return new("stuck");
        // Without room Windows writes memory to the drive, so a busy drive is only the consequence.
        if (s.AllMemory > 0 && s.FreeMemory < Math.Min(s.AllMemory * 0.05, 1L << 30)) return new("memory", s.Programs.MaxBy(p => p.Memory));
        if (s.DiskBusy >= 80 && s.Cpu < 90) return new("disk");
        if (s.Drivers >= 10) return new("drivers");
        if (s.Cpu >= 70) return top is not null && top.Cpu >= s.Cpu * 0.4 ? new("cpu", top) : new("many", top);
        // A program that waits for one thread is slow by itself, however much of the processor is free.
        return top is { Cores: >= 0.9 } ? new("thread", top) : new("fine");
    }
}
