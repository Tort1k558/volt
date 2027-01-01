using System.Diagnostics;
using System.Runtime.InteropServices;
using Volt.Core.Analysis;

namespace Volt.Windows.Frames;

/// <summary>
/// Samples what the game and all other programs do several times a second while frames are recorded: processor time,
/// drive reads and page reads. One call returns the counters of every process (the same source Task Manager uses). The game
/// is never opened, so anti-cheat software has nothing to object to, and no administrator rights are needed. Only python, java
/// and the like are asked once for their path, because their own name does not tell which program it is.
/// </summary>
public sealed unsafe class ActivitySampler : IDisposable
{
    public const int PeriodMs = 200;
    private readonly record struct Counters(long Cpu, uint Faults, long Read, string Name);

    private readonly Func<int?> _target;
    private Dictionary<long, Counters> _previous = [];
    private Dictionary<long, long> _threads = [];
    private int _threadsOf;
    private double _previousMs;
    private byte* _buffer;
    private uint _size = 1 << 20;
    private Thread? _thread;
    private volatile bool _stop;

    /// <param name="target">Process id of the game, or null while it is unknown.</param>
    public ActivitySampler(Func<int?> target) => _target = target;

    /// <summary>Raised on the sampler thread; offsets are QueryPerformanceCounter milliseconds.</summary>
    public event Action<ActivitySample>? Sampled;

    public void Start()
    {
        if (_thread is not null) return;
        _stop = false;
        _previous = [];
        _thread = new Thread(Loop) { IsBackground = true, Name = "Volt.Activity" };
        _thread.Start();
    }

    public void Stop()
    {
        _stop = true;
        _thread?.Join(2000);
        _thread = null;
    }

    private void Loop()
    {
        while (!_stop)
        {
            if (Sample() is { } s) Sampled?.Invoke(s);
            Thread.Sleep(PeriodMs);
        }
    }

    /// <summary>Counters since the previous call; null on the first call or while the game is unknown.</summary>
    public ActivitySample? Sample()
    {
        const int systemProcessInformation = 5, lengthMismatch = unchecked((int)0xC0000004);
        if (_buffer is null) _buffer = (byte*)NativeMemory.Alloc(_size);
        int status;
        while ((status = NtQuerySystemInformation(systemProcessInformation, _buffer, _size, out uint needed)) == lengthMismatch)
        {
            _size = Math.Max(needed, _size) + (256 << 10);
            NativeMemory.Free(_buffer);
            _buffer = (byte*)NativeMemory.Alloc(_size);
        }
        double now = PresentMonCapture.NowQpcMs();
        if (status != 0) return null;

        int? target = _target();
        var current = new Dictionary<long, Counters>(_previous.Count + 16);
        var threads = new Dictionary<long, long>();
        for (byte* p = _buffer; ; p += *(uint*)p)
        {
            long pid = *(long*)(p + 80);
            if (pid != 0) // 0 is the idle process
            {
                // A process keeps its name; reading it once per process keeps the sample cheap.
                string name = _previous.TryGetValue(pid, out var known) ? known.Name : Named(pid, new string(*(char**)(p + 64), 0, *(ushort*)(p + 56) / 2), pid == target);
                current[pid] = new Counters(*(long*)(p + 40) + *(long*)(p + 48), *(uint*)(p + 16), *(long*)(p + 232), name);
                if (pid == target)
                    for (uint i = 0, n = *(uint*)(p + 4); i < n; i++)
                    {
                        byte* t = p + 256 + i * 80;
                        threads[*(long*)(t + 48)] = *(long*)t + *(long*)(t + 8);
                    }
            }
            if (*(uint*)p == 0) break;
        }

        var (previous, previousThreads, previousMs) = (_previous, _threadsOf == target ? _threads : [], _previousMs);
        (_previous, _threads, _previousMs, _threadsOf) = (current, threads, now, target ?? 0);
        double span = now - previousMs;
        if (previous.Count == 0 || target is not { } game || span < 20 || span > 5000 || !current.TryGetValue(game, out var g) || !previous.TryGetValue(game, out var g0)) return null;

        double ticks = span * TimeSpan.TicksPerMillisecond, all = ticks * Environment.ProcessorCount;
        double other = 0, top = 0;
        string topName = "";
        // Programs that consist of many processes (browsers) count as one.
        var byName = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pid, c) in current)
        {
            if (pid == game) continue;
            long used = previous.TryGetValue(pid, out var before) && c.Cpu >= before.Cpu ? c.Cpu - before.Cpu : 0;
            if (used == 0) continue;
            double share = used / all * 100;
            other += share;
            double sum = byName[c.Name] = byName.GetValueOrDefault(c.Name) + share;
            if (sum > top) { top = sum; topName = c.Name; }
        }
        double busiest = Busiest(threads, previousThreads, g.Cpu - g0.Cpu) / ticks * 100;
        return new ActivitySample(now, span, Math.Clamp((g.Cpu - g0.Cpu) / all * 100, 0, 100), Math.Clamp(busiest, 0, 100), Math.Max(0, (long)g.Faults - g0.Faults),
            Math.Max(0, g.Read - g0.Read), Math.Clamp(other, 0, 100), topName, Math.Clamp(top, 0, 100));
    }

    /// <summary>Processor time of the thread that worked most since the last look.</summary>
    /// <param name="all">That of the whole game.</param>
    internal static double Busiest(Dictionary<long, long> threads, Dictionary<long, long> before, long all)
    {
        if (before.Count == 0) return 0;
        long busiest = 0, listed = 0;
        foreach (var (id, time) in threads)
        {
            // One that was not there before has done all its work since. So has one with less time than before: Windows has given the number of an ended thread again.
            long used = before.TryGetValue(id, out long then) && then <= time ? time - then : time;
            listed += used;
            busiest = Math.Max(busiest, used);
        }
        // A thread that was started for one piece of work and has ended is in no list, but its time is in that of the game.
        return Math.Max(busiest, all - listed);
    }

    private static string Named(long pid, string name, bool game) => game ? name : ProgramNames.ShownFile((int)pid, name);

    /// <summary>Names of the programs seen last.</summary>
    internal IEnumerable<string> Names => _previous.Values.Select(c => c.Name);

    public void Dispose()
    {
        Stop();
        if (_buffer is not null) NativeMemory.Free(_buffer);
        _buffer = null;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int kind, byte* buffer, uint size, out uint needed);
}
