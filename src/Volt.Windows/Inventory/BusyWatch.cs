using System.Runtime.InteropServices;
using Volt.Core.Analysis;
using Volt.Windows.Interop;

namespace Volt.Windows.Inventory;

/// <summary>Watches for some seconds who uses the processor and the memory and how busy the drives are. Needs no administrator rights.</summary>
public static unsafe class BusyWatch
{
    private readonly record struct Counters(string Name, long Cpu, long Memory, long Asked, long Moved, int Parent, long Created);

    /// <summary>
    /// The watching begins at once. Counters of Windows and questions to it are prepared beside it: while a service took the whole
    /// processor they needed 70 seconds, and only then was it looked. By that time it was over, and the answer was "nothing holds the PC up".
    /// </summary>
    public static SlowState Look(TimeSpan time, CancellationToken token = default) => Look(time, token, null);

    /// <param name="measuring">Called just before the clock is measured.</param>
    internal static SlowState Look(TimeSpan time, CancellationToken token, Action? measuring)
    {
        var usual = Thread.CurrentThread.Priority;
        Thread.CurrentThread.Priority = ThreadPriority.Highest;
        try
        {
            var watched = new ManualResetEventSlim();
            var drives = Aside(() => DrivesBusy(watched, token));
            var clock = Aside(ProcessorPace.RatedGHz);
            var w = Watch(time, token);
            watched.Set();
            var programs = w.Programs;
            // On a full processor the drive decides nothing, and nobody should wait for it.
            (string Instance, double Busy) disk = Soon(drives, TimeSpan.FromSeconds(w.Cpu >= 90 ? 2 : 10), token, ("", double.NaN));
            double rated = Soon(clock, TimeSpan.FromSeconds(3), token, 0); // 0: then the clock cannot be judged
            var memory = new MEMORYSTATUSEX { Length = (uint)sizeof(MEMORYSTATUSEX) };
            GlobalMemoryStatusEx(ref memory);
            (int errors, bool alike) = disk.Busy >= 80 ? Errors(disk.Instance) : (0, false);
            var users = disk.Busy >= 80 && errors < 2 ? DriveUsers(disk.Instance, token) : [];
            // Some live for a few hundredths of a second and stand in no list at all. Where others like them were seen, the rest is theirs.
            double unseen = w.Short > 0 ? Math.Max(0, w.Cpu - w.Drivers - w.Own - programs.Sum(p => p.Cpu)) : 0;
            // What follows calculates for a quarter of a second without a pause. With high priority it would take a core from the game.
            Thread.CurrentThread.Priority = usual;
            measuring?.Invoke();
            return new(w.Cpu, w.Drivers, disk.Busy, Letters(disk.Instance),
                (long)memory.FreePhysical, (long)memory.AllPhysical, InventoryService.OnBattery() ? 0 : ProcessorPace.MeasureGHz(), rated, programs)
                { ShortOfSpace = ShortOfSpace(), DriveErrors = errors, ErrorsOfAlike = alike, DriveUsers = users, PlanPercent = PlanPercent(), Short = w.Short + unseen, Starter = w.Starter };
        }
        finally { Thread.CurrentThread.Priority = usual; }
    }

    /// <summary>On a thread of its own with high priority, so that it gets anywhere on a full processor.</summary>
    private static Task<T> Aside<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>();
        new Thread(() => { try { done.SetResult(work()); } catch (Exception ex) { done.SetException(ex); } }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Volt.Look" }.Start();
        _ = done.Task.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); // whoever gave up waiting does not hear of it any more
        return done.Task;
    }

    /// <summary>The answer, or the other value when it takes too long or fails.</summary>
    private static T Soon<T>(Task<T> task, TimeSpan patience, CancellationToken token, T otherwise)
    {
        try { return task.Wait((int)patience.TotalMilliseconds, token) ? task.Result : otherwise; }
        catch (AggregateException) { return otherwise; }
    }

    /// <summary>The busiest drive over the time until <paramref name="watched"/> is set, and for one second at least.</summary>
    private static (string Instance, double Busy) DrivesBusy(ManualResetEventSlim watched, CancellationToken token)
    {
        using var query = new PdhQuery();
        IntPtr idle = query.Add(@"\PhysicalDisk(*)\% Idle Time");
        query.Collect();
        token.WaitHandle.WaitOne(1000);
        watched.Wait(token);
        query.Collect();
        (string Instance, double Busy) most = ("", 0);
        foreach (var (instance, free) in PdhQuery.ReadArray(idle))
            if (instance != "_Total" && Math.Clamp(100 - free, 0, 100) is var busy && busy > most.Busy) most = (instance, busy);
        return most;
    }

    /// <param name="Cpu">Percent of the whole processor, and below what of it went to interrupts and what they leave behind.</param>
    /// <param name="Seconds">How long was really watched.</param>
    /// <param name="Own">Percent of the processor that Volt itself took.</param>
    /// <param name="Short">Percent that went to programs which began and ended while it was watched.</param>
    /// <param name="Starter">Who started most of those.</param>
    internal sealed record Watched(List<BusyProgram> Programs, double Cpu, double Drivers, double Seconds, double Own, double Short, BusyProgram? Starter);

    /// <summary>
    /// Watches the programs alone. On a processor that is full, which is when people ask, Windows sets a thread aside for a second and more:
    /// then short programs came and went unseen, and the time by which everything is divided ran on after the last look. So it looks with
    /// high priority (it needs next to nothing), five times a second, and the time is taken together with the values.
    /// </summary>
    /// <param name="edge">Called at the very beginning and the very end.</param>
    internal static Watched Watch(TimeSpan time, CancellationToken token, Action? edge = null)
    {
        var usual = Thread.CurrentThread.Priority;
        Thread.CurrentThread.Priority = ThreadPriority.Highest;
        try
        {
            edge?.Invoke();
            var first0 = Times();
            var (last, begin) = Stamped();
            // Compilers and installers start hundreds of programs that live for a second or two; looking only at both ends would miss them.
            var used = new Dictionary<(int Pid, string Name), (long Cpu, long Memory, long Asked, long Moved)>();
            var born = new Dictionary<int, int>(); // process and who started it
            var names = last.ToDictionary(p => p.Key, p => p.Value.Name);
            long end = begin;
            while (System.Diagnostics.Stopwatch.GetElapsedTime(begin, end) is var gone && gone < time)
            {
                token.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Clamp((time - gone).TotalMilliseconds, 1, 200)));
                token.ThrowIfCancellationRequested();
                (var now, end) = Stamped();
                foreach (var (pid, p) in now)
                {
                    bool known = last.TryGetValue(pid, out var old) && old.Name == p.Name && old.Created == p.Created;
                    if (!known) { born[pid] = now.TryGetValue(p.Parent, out var by) ? ParentOf(p.Parent, p.Created, by.Created) : p.Parent; names[pid] = p.Name; }
                    var before = known ? old : default;
                    var sum = used.GetValueOrDefault((pid, p.Name));
                    used[(pid, p.Name)] = (sum.Cpu + Math.Max(0, p.Cpu - before.Cpu), p.Memory, p.Asked, sum.Moved + Math.Max(0, p.Moved - before.Moved));
                }
                // What has ended uses no memory any more, but its work counts.
                foreach (var key in used.Keys.Where(k => !now.ContainsKey(k.Pid)).ToList()) used[key] = (used[key].Cpu, 0, 0, used[key].Moved);
                last = now;
            }
            edge?.Invoke();
            var (busy, drivers) = Share(first0, Times());
            double ticks = System.Diagnostics.Stopwatch.GetElapsedTime(begin, end).Ticks, whole = ticks * Sources.WindowsNativeSource.ProcessorCount() / 100;
            var programs = used.Where(p => p.Key.Pid != Environment.ProcessId)
                .Select(p => (p.Key.Pid, Name: Family(p.Key.Name), p.Value.Memory, Used: p.Value.Cpu, p.Value.Asked, p.Value.Moved))
                // The services of Windows share one program, and only the single process tells which of them it is.
                .GroupBy(p => p.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) ? $"{p.Name}|{p.Pid}" : p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => new BusyProgram(g.First().Name, g.Sum(p => p.Used) / whole, g.Sum(p => p.Used) / ticks, g.Sum(p => p.Memory), g.MaxBy(p => p.Used).Pid)
                    { OneCore = g.Max(p => p.Used) / ticks, Asked = g.Sum(p => p.Asked), Moved = g.Sum(p => p.Moved) / ticks * TimeSpan.TicksPerSecond })
                .OrderByDescending(p => p.Cpu).ToList();
            var brief = used.Where(p => born.ContainsKey(p.Key.Pid) && !last.ContainsKey(p.Key.Pid)).Select(p => (By: Starter(p.Key.Pid, born), p.Value.Cpu)).ToList();
            double spent = brief.Sum(p => p.Cpu);
            var first = brief.GroupBy(p => p.By).Select(g => (Pid: g.Key, Cpu: g.Sum(p => p.Cpu))).DefaultIfEmpty().MaxBy(g => g.Cpu);
            return new(programs, busy, drivers, ticks / TimeSpan.TicksPerSecond, used.Where(p => p.Key.Pid == Environment.ProcessId).Sum(p => p.Value.Cpu) / whole, spent / whole,
                spent > 0 && first.Cpu >= spent / 2 && names.GetValueOrDefault(first.Pid) is { Length: > 0 } name ? new(name, first.Cpu / whole, first.Cpu / ticks, 0, first.Pid) : null);
        }
        finally { Thread.CurrentThread.Priority = usual; }
    }

    /// <summary>Time of all processors since the start: idle, all of it, and for devices.</summary>
    private static (long Idle, long All, long Devices) Times()
    {
        // All groups of processors: the plain question is answered for the group this thread happens to run in, 64 of them at most.
        var all = new Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[Sources.WindowsNativeSource.ProcessorCount()];
        if (!Sources.WindowsNativeSource.ReadProcessorTimes(all)) return default;
        (long Idle, long All, long Devices) sum = default;
        foreach (var p in all) sum = (sum.Idle + p.IdleTime, sum.All + p.KernelTime + p.UserTime, sum.Devices + p.DpcTime + p.InterruptTime); // the kernel time holds the idle one
        return sum;
    }

    internal static (double Cpu, double Drivers) Share((long Idle, long All, long Devices) from, (long Idle, long All, long Devices) to)
    {
        double all = to.All - from.All;
        return all <= 0 ? (0, 0) : (Math.Clamp(100 - (to.Idle - from.Idle) / all * 100, 0, 100), Math.Clamp((to.Devices - from.Devices) / all * 100, 0, 100));
    }

    /// <summary>The list and the moment it is from: in the middle between before and after.</summary>
    private static (Dictionary<int, Counters> All, long At) Stamped()
    {
        long before = System.Diagnostics.Stopwatch.GetTimestamp();
        var all = Processes();
        return (all, before + (System.Diagnostics.Stopwatch.GetTimestamp() - before) / 2);
    }

    /// <summary>Windows gives the number of a process that has ended to a new one. Whoever is younger than the program cannot have started it; 0 then.</summary>
    internal static int ParentOf(int parent, long created, long parentCreated) => parentCreated > created ? 0 : parent;

    /// <summary>A build starts a shell, the shell a compiler: named is the first one that was there before all of them.</summary>
    internal static int Starter(int pid, IReadOnlyDictionary<int, int> born)
    {
        for (int i = 0; i < 20 && born.TryGetValue(pid, out int parent); i++) pid = parent;
        return pid;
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
            return disks.Exists(d => d.Number == number) && disks.Find(d => d.Number == number) is var own ? DiskErrors.OfDrive(DiskErrors.OfConnected(errors, seen, disks), number, own.Model, own.Size) : (0, false);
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
                    if (pid != 0) found[pid] = new(new string(*(char**)(p + 64), 0, *(ushort*)(p + 56) / 2), *(long*)(p + 40) + *(long*)(p + 48), *(long*)(p + 8), *(long*)(p + 200), *(long*)(p + 232) + *(long*)(p + 240), (int)*(long*)(p + 88), *(long*)(p + 32)); // 0 is the idle process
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
