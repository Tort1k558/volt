using System.Runtime.InteropServices;
using Volt.Core.Analysis;
using Volt.Windows.Interop;

namespace Volt.Windows.Inventory;

/// <summary>Watches for some seconds who uses the processor and the memory and how busy the drives are. Needs no administrator rights.</summary>
public static unsafe class BusyWatch
{
    private readonly record struct Counters(string Name, long Cpu, long Memory);

    public static SlowState Look(TimeSpan time, CancellationToken token = default)
    {
        using var query = new PdhQuery();
        IntPtr cpu = query.Add(@"\Processor(_Total)\% Processor Time"), dpc = query.Add(@"\Processor(_Total)\% DPC Time"), interrupt = query.Add(@"\Processor(_Total)\% Interrupt Time"), idle = query.Add(@"\PhysicalDisk(*)\% Idle Time");
        query.Collect();
        var before = Processes();
        long begin = System.Diagnostics.Stopwatch.GetTimestamp();
        token.WaitHandle.WaitOne(time);
        token.ThrowIfCancellationRequested();
        var after = Processes();
        double ticks = System.Diagnostics.Stopwatch.GetElapsedTime(begin).Ticks;
        query.Collect();
        var programs = after.Where(p => p.Key != Environment.ProcessId)
            .Select(p => (Pid: p.Key, p.Value.Name, p.Value.Memory, Used: Math.Max(0, p.Value.Cpu - (before.TryGetValue(p.Key, out var old) && old.Name == p.Value.Name ? old.Cpu : 0))))
            // The services of Windows share one program, and only the single process tells which of them it is.
            .GroupBy(p => p.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) ? $"{p.Name}|{p.Pid}" : p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new BusyProgram(g.First().Name, g.Sum(p => p.Used) / ticks / Environment.ProcessorCount * 100, g.Sum(p => p.Used) / ticks, g.Sum(p => p.Memory), g.MaxBy(p => p.Used).Pid))
            .OrderByDescending(p => p.Cpu).ToList();
        (string Instance, double Busy) disk = ("", 0);
        foreach (var (instance, free) in PdhQuery.ReadArray(idle))
            if (instance != "_Total" && Math.Clamp(100 - free, 0, 100) is var busy && busy > disk.Busy) disk = (instance, busy);
        var memory = new MEMORYSTATUSEX { Length = (uint)sizeof(MEMORYSTATUSEX) };
        GlobalMemoryStatusEx(ref memory);
        double rated = 0;
        try { rated = ProcessorPace.RatedGHz(); } catch (System.Management.ManagementException) { /* then the clock cannot be judged */ }
        return new(Math.Clamp(PdhQuery.Read(cpu) ?? programs.Sum(p => p.Cpu), 0, 100), (PdhQuery.Read(dpc) ?? 0) + (PdhQuery.Read(interrupt) ?? 0), disk.Busy, Letters(disk.Instance),
            (long)memory.FreePhysical, (long)memory.AllPhysical, InventoryService.OnBattery() ? 0 : ProcessorPace.MeasureGHz(), rated, programs);
    }

    /// <summary>"0 C: D:" is the first drive, with its letters; "2" has none.</summary>
    internal static string Letters(string instance) => instance.IndexOf(' ') is > 0 and var at ? instance[(at + 1)..] : instance;

    /// <summary>The names of the services that live in a process, as Windows shows them.</summary>
    public static string ServicesIn(int pid)
    {
        try
        {
            using var s = new System.Management.ManagementObjectSearcher(@"\\.\root\cimv2", $"SELECT DisplayName FROM Win32_Service WHERE ProcessId={pid}");
            using var c = s.Get();
            return string.Join(", ", c.Cast<System.Management.ManagementObject>().Select(o => o["DisplayName"]?.ToString() ?? "").Where(n => n.Length > 0).Take(3));
        }
        catch (System.Management.ManagementException) { return ""; }
    }

    /// <summary>One call for all of them, the same Task Manager uses. Opens no process.</summary>
    private static Dictionary<int, Counters> Processes()
    {
        const int allProcesses = 5, tooSmall = unchecked((int)0xC0000004);
        uint size = 1 << 20;
        while (true)
        {
            byte* buffer = (byte*)NativeMemory.Alloc(size);
            try
            {
                int status = NtQuerySystemInformation(allProcesses, buffer, size, out uint needed);
                if (status == tooSmall) { size = Math.Max(needed, size) + (256 << 10); continue; }
                var found = new Dictionary<int, Counters>();
                if (status != 0) return found;
                for (byte* p = buffer; ; p += *(uint*)p)
                {
                    int pid = (int)*(long*)(p + 80);
                    if (pid != 0) found[pid] = new(new string(*(char**)(p + 64), 0, *(ushort*)(p + 56) / 2), *(long*)(p + 40) + *(long*)(p + 48), *(long*)(p + 8)); // 0 is the idle process
                    if (*(uint*)p == 0) return found;
                }
            }
            finally { NativeMemory.Free(buffer); }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX { public uint Length, Load; public ulong AllPhysical, FreePhysical, AllPage, FreePage, AllVirtual, FreeVirtual, Extended; }
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int kind, byte* buffer, uint size, out uint needed);
}
