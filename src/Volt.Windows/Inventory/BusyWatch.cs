using System.Runtime.InteropServices;
using Volt.Core.Analysis;
using Volt.Windows.Interop;

namespace Volt.Windows.Inventory;

/// <summary>Watches for some seconds who uses the processor and the memory and how busy the drives are. Needs no administrator rights.</summary>
public static unsafe class BusyWatch
{
    private readonly record struct Counters(string Name, long Cpu, long Memory, long Asked, long Moved);

    public static SlowState Look(TimeSpan time, CancellationToken token = default)
    {
        using var query = new PdhQuery();
        IntPtr cpu = query.Add(@"\Processor(_Total)\% Processor Time"), dpc = query.Add(@"\Processor(_Total)\% DPC Time"), interrupt = query.Add(@"\Processor(_Total)\% Interrupt Time"), idle = query.Add(@"\PhysicalDisk(*)\% Idle Time");
        query.Collect();
        var last = Processes();
        // Compilers and installers start hundreds of programs that live for a second or two; looking only at both ends would miss them.
        var used = new Dictionary<(int Pid, string Name), (long Cpu, long Memory, long Asked, long Moved)>();
        long begin = System.Diagnostics.Stopwatch.GetTimestamp();
        while (System.Diagnostics.Stopwatch.GetElapsedTime(begin) is var gone && gone < time)
        {
            token.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Clamp((time - gone).TotalMilliseconds, 1, 500)));
            token.ThrowIfCancellationRequested();
            var now = Processes();
            foreach (var (pid, p) in now)
            {
                var before = last.TryGetValue(pid, out var old) && old.Name == p.Name ? old : default;
                var sum = used.GetValueOrDefault((pid, p.Name));
                used[(pid, p.Name)] = (sum.Cpu + Math.Max(0, p.Cpu - before.Cpu), p.Memory, p.Asked, sum.Moved + Math.Max(0, p.Moved - before.Moved));
            }
            // What has ended uses no memory any more, but its work counts.
            foreach (var key in used.Keys.Where(k => !now.ContainsKey(k.Pid)).ToList()) used[key] = (used[key].Cpu, 0, 0, used[key].Moved);
            last = now;
        }
        double ticks = System.Diagnostics.Stopwatch.GetElapsedTime(begin).Ticks;
        query.Collect();
        var programs = used.Where(p => p.Key.Pid != Environment.ProcessId)
            .Select(p => (p.Key.Pid, Name: Family(p.Key.Name), p.Value.Memory, Used: p.Value.Cpu, p.Value.Asked, p.Value.Moved))
            // The services of Windows share one program, and only the single process tells which of them it is.
            .GroupBy(p => p.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) ? $"{p.Name}|{p.Pid}" : p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new BusyProgram(g.First().Name, g.Sum(p => p.Used) / ticks / Environment.ProcessorCount * 100, g.Sum(p => p.Used) / ticks, g.Sum(p => p.Memory), g.MaxBy(p => p.Used).Pid)
                { OneCore = g.Max(p => p.Used) / ticks, Asked = g.Sum(p => p.Asked), Moved = g.Sum(p => p.Moved) / ticks * TimeSpan.TicksPerSecond })
            .OrderByDescending(p => p.Cpu).ToList();
        (string Instance, double Busy) disk = ("", 0);
        foreach (var (instance, free) in PdhQuery.ReadArray(idle))
            if (instance != "_Total" && Math.Clamp(100 - free, 0, 100) is var busy && busy > disk.Busy) disk = (instance, busy);
        var memory = new MEMORYSTATUSEX { Length = (uint)sizeof(MEMORYSTATUSEX) };
        GlobalMemoryStatusEx(ref memory);
        double rated = 0;
        try { rated = ProcessorPace.RatedGHz(); } catch (System.Management.ManagementException) { /* then the clock cannot be judged */ }
        (int errors, bool alike) = disk.Busy >= 80 ? Errors(disk.Instance) : (0, false);
        var users = disk.Busy >= 80 && errors < 2 ? DriveUsers(disk.Instance, token) : [];
        return new(Math.Clamp(PdhQuery.Read(cpu) ?? programs.Sum(p => p.Cpu), 0, 100), (PdhQuery.Read(dpc) ?? 0) + (PdhQuery.Read(interrupt) ?? 0), disk.Busy, Letters(disk.Instance),
            (long)memory.FreePhysical, (long)memory.AllPhysical, InventoryService.OnBattery() ? 0 : ProcessorPace.MeasureGHz(), rated, programs)
            { ShortOfSpace = ShortOfSpace(), DriveErrors = errors, ErrorsOfAlike = alike, DriveUsers = users, PlanPercent = PlanPercent() };
    }

    /// <summary>The search of Windows works in three programs, and none of them alone looks like much.</summary>
    internal static string Family(string name) => name.ToLowerInvariant() is "searchprotocolhost.exe" or "searchfilterhost.exe" ? "SearchIndexer.exe" : name;

    private static long ShortOfSpace()
    {
        try { var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!); return HealthCheck.LowSpace(d.AvailableFreeSpace, d.TotalSize) ? Math.Max(1, d.AvailableFreeSpace) : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Follows the requests to the drive for three more seconds. Needs administrator rights; empty without them or an answer.</summary>
    private static IReadOnlyList<DiskUser> DriveUsers(string instance, CancellationToken token)
    {
        if (!Environment.IsPrivilegedProcess || !int.TryParse(instance.Split(' ')[0], out int number)) return [];
        try { return Latency.DiskTracer.Measure(TimeSpan.FromSeconds(3), Path.GetTempPath(), null, token).FirstOrDefault(d => d.Disk == number)?.Users ?? []; }
        catch (Exception ex) when (ex is not OperationCanceledException) { return []; } // the counters have to do
    }

    /// <summary>What this drive has reported in the last 30 days, and whether it may have been an equal one; 0 also when nothing tells which drive it was.</summary>
    private static (int Count, bool Alike) Errors(string instance)
    {
        try
        {
            if (DiskErrors.Read(30) is not { Count: > 0 } errors || DiskErrors.Seen() is not { Count: > 0 } seen || !int.TryParse(instance.Split(' ')[0], out int number)) return (0, false);
            var disks = DiskErrors.Now(DiskDetails.Read());
            return disks.Exists(d => d.Number == number) ? DiskErrors.OfDrive(DiskErrors.OfConnected(errors, seen, disks), number, disks.Find(d => d.Number == number).Model) : (0, false);
        }
        catch (Exception) { return (0, false); }
    }

    /// <summary>"Maximum processor state" of the active power plan, for the present source of power; 100 when it is not told.</summary>
    internal static int PlanPercent() => PlanValue(new("bc5038f7-23e0-4960-96da-33abaf5935ec"), 100);

    /// <summary>"Minimum processor state": at 100 the clock never goes down. 0 when it is not told.</summary>
    public static int LeastPercent() => PlanValue(new("893dee8e-2bef-41e0-89c6-b55d0929964c"), 0);

    private static int PlanValue(Guid which, int unknown)
    {
        var processor = new Guid("54533251-82be-4824-96c1-47b60b740d00");
        if (PowerGetActiveScheme(IntPtr.Zero, out Guid* plan) != 0) return unknown;
        try
        {
            uint error = InventoryService.OnBattery() ? PowerReadDCValueIndex(IntPtr.Zero, plan, ref processor, ref which, out uint percent) : PowerReadACValueIndex(IntPtr.Zero, plan, ref processor, ref which, out percent);
            return error == 0 && percent is > 0 and <= 100 ? (int)percent : unknown;
        }
        finally { LocalFree((IntPtr)plan); }
    }

    /// <summary>"0 C: D:" is the first drive, with its letters; "2" has none.</summary>
    internal static string Letters(string instance) => instance.IndexOf(' ') is > 0 and var at ? instance[(at + 1)..] : instance;

    /// <summary>The names of the services that live in a process, as Windows shows them.</summary>
    public static string ServicesIn(int pid)
    {
        if (pid <= 0) return ""; // that is the number of all services that do not run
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
                    if (pid != 0) found[pid] = new(new string(*(char**)(p + 64), 0, *(ushort*)(p + 56) / 2), *(long*)(p + 40) + *(long*)(p + 48), *(long*)(p + 8), *(long*)(p + 200), *(long*)(p + 232) + *(long*)(p + 240)); // 0 is the idle process
                    if (*(uint*)p == 0) return found;
                }
            }
            finally { NativeMemory.Free(buffer); }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX { public uint Length, Load; public ulong AllPhysical, FreePhysical, AllPage, FreePage, AllVirtual, FreeVirtual, Extended; }
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);
    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out Guid* scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, Guid* scheme, ref Guid group, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(IntPtr root, Guid* scheme, ref Guid group, ref Guid setting, out uint value);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int kind, byte* buffer, uint size, out uint needed);
}
