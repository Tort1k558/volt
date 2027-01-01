using System.Diagnostics;
using Volt.Core.Analysis;
using Volt.Windows.Interop;

namespace Volt.Windows.Frames;

/// <summary>
/// Notes which other programs use the graphics card while a game is recorded. Asks the counters behind Task Manager every
/// few seconds; the load is the average over that time, so nothing is missed in between.
/// </summary>
public sealed class GpuUsers(Func<int?> game) : IDisposable
{
    public const int PeriodMs = 5000;
    private readonly GpuUse _use = new();
    private readonly ManualResetEventSlim _stop = new(false);
    private Thread? _thread;

    public void Start()
    {
        if (_thread is not null) return;
        _use.Clear();
        _stop.Reset();
        _thread = new Thread(Loop) { IsBackground = true, Name = "Volt.GpuUsers", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>What the game did on each graphics card during the last watch.</summary>
    public IReadOnlyDictionary<string, double> GameByCard => _use.GameByCard;

    /// <summary>Ends the watch and returns what was seen; empty when it did not run.</summary>
    public IReadOnlyList<GpuUser> Stop()
    {
        if (_thread is not { } thread) return [];
        _stop.Set();
        thread.Join(3000);
        _thread = null;
        return _use.Top();
    }

    private void Loop()
    {
        try
        {
            using var query = new PdhQuery();
            IntPtr load = query.Add(@"\GPU Engine(*)\Utilization Percentage"), memory = query.Add(@"\GPU Process Memory(*)\Dedicated Usage");
            if (load == IntPtr.Zero || !query.Collect()) return;
            var names = new Dictionary<int, string>();
            while (!_stop.Wait(PeriodMs))
            {
                if (!query.Collect()) continue;
                // Until the game is known, its own load would be counted as that of another program.
                if (game() is not { } own) continue;
                _use.Add(PdhQuery.ReadArray(load), PdhQuery.ReadArray(memory), own, id => NameOf(id, names));
            }
        }
        catch (Exception) { /* an addition: the recording goes on without it */ }
    }

    /// <summary>Who uses a graphics card, as the average over some seconds. Empty when Windows does not count it.</summary>
    public static IReadOnlyList<GpuUser> Over(TimeSpan time, CancellationToken token)
    {
        using var query = new PdhQuery();
        IntPtr load = query.Add(@"\GPU Engine(*)\Utilization Percentage");
        if (load == IntPtr.Zero || !query.Collect()) return [];
        token.WaitHandle.WaitOne(time);
        token.ThrowIfCancellationRequested();
        if (!query.Collect()) return [];
        var use = new GpuUse();
        var names = new Dictionary<int, string>();
        use.Add(PdhQuery.ReadArray(load), [], -1, id => NameOf(id, names));
        return [.. use.Top().Where(u => u.Load >= 1).OrderByDescending(u => u.Load)];
    }

    /// <summary>Video memory of every program at this moment, without the game itself.</summary>
    public static IReadOnlyList<GpuUser> MemoryNow(int game)
    {
        using var query = new PdhQuery();
        IntPtr memory = query.Add(@"\GPU Process Memory(*)\Dedicated Usage");
        if (memory == IntPtr.Zero || !query.Collect()) return [];
        var use = new GpuUse();
        var names = new Dictionary<int, string>();
        use.Add([], PdhQuery.ReadArray(memory), game, id => NameOf(id, names));
        return use.Top();
    }

    private static string? NameOf(int id, Dictionary<int, string> known)
    {
        if (id == Environment.ProcessId) return null;
        if (known.TryGetValue(id, out string? name)) return name;
        try { using var p = Process.GetProcessById(id); name = ProgramNames.Shown(id, p.ProcessName); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; }
        return known[id] = name;
    }

    public void Dispose() { Stop(); _stop.Dispose(); }
}
