namespace Volt.Core.Analysis;

/// <summary>A processor switched from one thread to another. Thread 0 is the idle thread.</summary>
/// <param name="OldWaits">True when the old thread went to wait; false when it was only pushed off the processor.</param>
/// <param name="ForMessage">The old thread waits for window messages, which is how an idle program looks.</param>
public readonly record struct SwitchEvent(double T, int Cpu, int OldThread, int NewThread, bool OldWaits, bool ForMessage);

/// <summary>A waiting thread was made runnable. The waker is whatever ran on that processor, unless it was an interrupt.</summary>
public readonly record struct ReadyEvent(double T, int Cpu, int Woken, bool ByInterrupt);

/// <param name="Thread">The thread Windows did it with; it may have waited for it.</param>
/// <param name="For">The thread that wanted it, when that is another one: what a program writes, Windows itself brings to the drive later. 0 = the same.</param>
public readonly record struct DiskEvent(double Start, double End, int Thread, string File, long Bytes, bool Write, int Disk = 0, int For = 0);

/// <summary>A presented frame: when and by which thread.</summary>
public readonly record struct PresentMark(double T, int Process, int Thread);

public readonly record struct ThreadOwner(int Process, string Name);

/// <summary>A time in which drivers held a processor without a break, above every thread. The thread counts as running all the same.</summary>
/// <param name="Parts">Driver and ms; "" where the driver is not known.</param>
/// <param name="Many">Not without a break: many short calls within this time, added up.</param>
public sealed record DriverStretch(int Cpu, double Start, double End, IReadOnlyList<(string Name, double Ms)> Parts, bool Many = false);

/// <summary>Everything the flight recorder kept, ordered by time (milliseconds from the start of the trace).</summary>
public sealed class TraceData
{
    public List<SwitchEvent> Switches { get; init; } = [];
    public List<ReadyEvent> Readies { get; init; } = [];
    public List<DiskEvent> Disk { get; init; } = [];
    public List<PresentMark> Presents { get; init; } = [];
    public Dictionary<int, ThreadOwner> Threads { get; init; } = [];
    public List<DriverStretch> Drivers { get; init; } = [];
    /// <summary>Calls of drivers were recorded. Without them nobody can say that no driver was in the way.</summary>
    public bool DriversSeen { get; set; }
    /// <summary>The program with the most memory of its own at that moment besides the delayed one, and its bytes.</summary>
    public IReadOnlyList<(string Name, int Process, long Bytes)> Memory { get; init; } = [];
    public double Start { get; set; }
    public double End { get; set; }
    /// <summary>Wall-clock time of the zero point of the time axis.</summary>
    public DateTime StartUtc { get; set; }
}

/// <remarks>Stored with the findings as numbers, so a new kind belongs at the end.</remarks>
public enum ChainKind
{
    /// <summary>The thread was computing.</summary>
    Cpu,
    /// <summary>The thread could run, but every processor it may use was taken.</summary>
    Queue,
    Disk,
    /// <summary>A timer, a device or the graphics card ended the wait; the trace shows no thread behind it.</summary>
    Device,
    /// <summary>The program waited for a window message: it was idle.</summary>
    Idle,
    Unknown,
    /// <summary>The thread waited for a drive that another program kept busy; that program is the detail.</summary>
    DiskBusy,
    /// <summary>A driver held the processor; the thread seemed to run, or to wait for its turn. The driver is the detail.</summary>
    Driver,
}

/// <summary>A part of the delay with one reason. Path leads from the delayed thread to the one that held it up.</summary>
public sealed record ChainPart(ChainKind Kind, double Ms, int Thread, string Detail, IReadOnlyList<int> Path);

/// <param name="Parts">Largest first; together they cover the whole delay.</param>
public sealed record ChainResult(int Thread, double From, double To, IReadOnlyList<ChainPart> Parts)
{
    public double Ms => To - From;
    public ChainPart? Main => Parts.Count > 0 ? Parts[0] : null;
}

/// <summary>
/// Finds what a delayed thread really waited for. It walks the delay backwards: while the thread ran, it is itself the
/// reason; while it waited, the reason is what the thread that woke it was doing at that time, and so on. Every
/// millisecond of the delay ends up with exactly one reason.
/// </summary>
public sealed class WaitChain
{
    private const int MaxDepth = 16;
    private readonly TraceData _data;
    /// <summary>Per thread: indexes of the switches that touch it, in time order.</summary>
    private readonly Dictionary<int, List<int>> _switches = [];
    private readonly Dictionary<int, List<int>> _readies = [];
    private readonly Dictionary<int, List<int>> _cpus = [];
    private readonly Dictionary<int, List<DiskEvent>> _disk;
    private readonly Dictionary<(int Cpu, bool Many), List<DriverStretch>> _drivers;
    private (double From, double To) _asked;
    private readonly Dictionary<(int Disk, int Process), string> _busy = [];

    public WaitChain(TraceData data)
    {
        _data = data;
        static void Add(Dictionary<int, List<int>> map, int key, int i)
        {
            if (!map.TryGetValue(key, out var list)) map[key] = list = [];
            list.Add(i);
        }
        for (int i = 0; i < data.Switches.Count; i++)
        {
            var s = data.Switches[i];
            if (s.OldThread != 0) Add(_switches, s.OldThread, i);
            if (s.NewThread != 0 && s.NewThread != s.OldThread) Add(_switches, s.NewThread, i);
            Add(_cpus, s.Cpu, i);
        }
        for (int i = 0; i < data.Readies.Count; i++) Add(_readies, data.Readies[i].Woken, i);
        _drivers = data.Drivers.GroupBy(d => (d.Cpu, d.Many)).ToDictionary(g => g.Key, g => g.OrderBy(d => d.Start).ToList());
        _disk = data.Disk.GroupBy(d => d.Thread).ToDictionary(g => g.Key, g => g.OrderBy(d => d.End).ToList());
    }

    public ChainResult Explain(int thread, double from, double to)
    {
        var parts = new List<ChainPart>();
        _asked = (from, to);
        _busy.Clear();
        Walk(thread, from, to, [thread], parts);
        var merged = parts.GroupBy(p => (p.Kind, p.Thread, p.Detail, string.Join('>', p.Path)))
            .Select(g => g.First() with { Ms = g.Sum(p => p.Ms) }).OrderByDescending(p => p.Ms).ToList();
        return new(thread, from, to, merged);
    }

    private void Walk(int thread, double from, double to, List<int> path, List<ChainPart> parts)
    {
        void Take(ChainKind kind, double a, double b, string detail = "")
        {
            if (b > a) parts.Add(new(kind, b - a, thread, detail, path.ToArray()));
        }
        // What drivers took of this time on that processor is theirs, the rest has the other reason.
        void TakeOn(int cpu, ChainKind kind, double a, double b, string detail = "")
        {
            double theirs = 0;
            foreach (var (driver, ms) in DriversOn(cpu, a, b)) { theirs += ms; parts.Add(new(ChainKind.Driver, ms, thread, driver, path.ToArray())); }
            if (b - a - theirs > 1e-6) parts.Add(new(kind, b - a - theirs, thread, detail, path.ToArray()));
        }
        int got = -1; // the processor it got in the end, when it had to queue
        if (!_switches.TryGetValue(thread, out var list)) { Take(ChainKind.Unknown, from, to); return; }

        double t = to;
        int k = Before(list, i => _data.Switches[i].T, to);
        while (t > from)
        {
            if (k < 0) { Take(ChainKind.Unknown, from, t); return; }
            var s = _data.Switches[list[k--]];
            double a = Math.Max(from, s.T);
            if (s.NewThread == thread) { TakeOn(s.Cpu, ChainKind.Cpu, a, t); got = s.Cpu; t = a; continue; }
            if (!s.OldWaits) { TakeOn(got < 0 ? s.Cpu : got, ChainKind.Queue, a, t, Occupant(s.Cpu, a, t)); t = a; continue; }

            // Waited from s.T until somebody made it runnable, then stood in the queue until t.
            ReadyEvent? ready = null;
            if (_readies.TryGetValue(thread, out var woken) && Before(woken, i => _data.Readies[i].T, t, inclusive: true) is >= 0 and var r && _data.Readies[woken[r]] is var candidate && candidate.T >= s.T) ready = candidate;
            double end = ready is { } found ? Math.Clamp(found.T, a, t) : t;
            // A thread that was ready before the examined moment may still be queued.
            if (ready is not null) TakeOn(got < 0 ? ready.Value.Cpu : got, ChainKind.Queue, end, t, Occupant(ready.Value.Cpu, end, t));

            if (DiskWait(thread, a, end) is { } io)
            {
                string rival = PageFile(io.File) ? "" : Rival(io.Disk, thread);
                Take(rival.Length > 0 ? ChainKind.DiskBusy : ChainKind.Disk, Math.Max(a, io.Start), end, rival.Length > 0 ? rival : io.File);
                end = Math.Max(a, Math.Min(end, io.Start));
                Take(ChainKind.Unknown, a, end);
            }
            else if (s.ForMessage) Take(ChainKind.Idle, a, end);
            else if (ready is null) Take(ChainKind.Unknown, a, end);
            else
            {
                int waker = ready.Value.ByInterrupt ? 0 : Running(ready.Value.Cpu, ready.Value.T);
                if (waker == 0) Take(ChainKind.Device, a, end);
                // A thread already on the path would lead in a circle: two threads that take turns.
                else if (path.Count >= MaxDepth || path.Contains(waker)) Take(ChainKind.Unknown, a, end);
                else Walk(waker, a, end, [.. path, waker], parts);
            }
            t = a;
        }
    }

    /// <summary>How long each driver held this processor between two moments, in ms.</summary>
    private Dictionary<string, double> DriversOn(int cpu, double from, double to)
    {
        var all = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (to <= from) return all;
        // Apart from each other, because the ends of each kind follow in order and those of both together do not.
        Add(false);
        Add(true);
        double sum = all.Values.Sum();
        if (sum > to - from) foreach (string name in all.Keys.ToList()) all[name] *= (to - from) / sum;
        return all;

        void Add(bool many)
        {
            if (!_drivers.TryGetValue((cpu, many), out var list)) return;
            int low = 0, high = list.Count;
            while (low < high) { int mid = (low + high) / 2; if (list[mid].End <= from) low = mid + 1; else high = mid; }
            for (int i = low; i < list.Count && list[i].Start < to; i++)
            {
                var d = list[i];
                double whole = d.Parts.Sum(p => p.Ms), inside = Math.Min(to, d.End) - Math.Max(from, d.Start);
                if (whole <= 0 || inside <= 0) continue;
                // Between two calls that count as one stretch there is next to nothing, so the parts are laid over all of it.
                foreach (var (name, ms) in d.Parts) all[name] = all.GetValueOrDefault(name) + (many ? ms * inside / (d.End - d.Start) : ms / whole * inside);
            }
        }
    }

    /// <summary>The drive operation of this thread that ended the wait: it finished just before the thread was woken.</summary>
    private DiskEvent? DiskWait(int thread, double from, double to)
    {
        if (!_disk.TryGetValue(thread, out var list)) return null;
        DiskEvent? best = null;
        foreach (var d in list)
        {
            if (d.End < from || d.Start > to) continue;
            if (d.End <= to + 0.2 && d.End >= to - 0.5 && (best is null || d.Start < best.Value.Start)) best = d;
        }
        return best;
    }

    /// <summary>Memory that Windows had moved out. Then it is not the drive that is to blame, however busy it is.</summary>
    public static bool PageFile(string file) => file.EndsWith("\\pagefile.sys", StringComparison.OrdinalIgnoreCase) || file.EndsWith("\\swapfile.sys", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Another program that kept this drive busy during the whole delay, or "". It has to have moved at least four times as much as the
    /// waiting program, at least half of what all others moved, and the drive must have been at work for the others most of the time.
    /// A single small request does not count: when the drive itself stands still, everybody waits.
    /// </summary>
    private string Rival(int disk, int thread)
    {
        int process = _data.Threads.TryGetValue(thread, out var own) ? own.Process : 0;
        if (_busy.TryGetValue((disk, process), out string? known)) return known;
        var bytes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var requests = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // Windows reads ahead with a thread of its own for whoever reads a file from front to back.
        var files = _data.Disk.Where(d => d.File.Length > 0 && process != 0 && _data.Threads.TryGetValue(d.Thread, out var o) && o.Process == process).Select(d => d.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        long mine = 0;
        var times = new List<(double From, double To)>();
        foreach (var d in _data.Disk)
        {
            if (d.Disk != disk || d.End <= _asked.From || d.Start >= _asked.To) continue;
            var by = _data.Threads.TryGetValue(d.For != 0 ? d.For : d.Thread, out var o) ? o : default;
            if (by.Process == process || by.Process == 4 && !d.Write && files.Contains(d.File)) { mine += d.Bytes; continue; }
            bytes[by.Name ?? ""] = bytes.GetValueOrDefault(by.Name ?? "") + d.Bytes;
            requests[by.Name ?? ""] = requests.GetValueOrDefault(by.Name ?? "") + 1;
            times.Add((Math.Max(d.Start, _asked.From), Math.Min(d.End, _asked.To)));
        }
        string answer = "";
        if (bytes.Count > 0)
        {
            double busy = 0, until = double.NegativeInfinity;
            foreach (var (from, to) in times.OrderBy(t => t.From)) { busy += Math.Max(0, to - Math.Max(from, until)); until = Math.Max(until, to); }
            var top = bytes.MaxBy(b => b.Value);
            long others = bytes.Values.Sum();
            if (others >= mine * 4 && top.Value * 2 >= others && (top.Value >= 1 << 20 || requests[top.Key] >= 8) && busy >= (_asked.To - _asked.From) * 0.6) answer = top.Key;
        }
        return _busy[(disk, process)] = answer;
    }

    /// <summary>Thread on a processor at a moment; 0 when idle or unknown.</summary>
    private int Running(int cpu, double t)
    {
        if (!_cpus.TryGetValue(cpu, out var list)) return 0;
        int k = Before(list, i => _data.Switches[i].T, t); // a switch at the same moment is already the reaction to the wake-up
        return k < 0 ? 0 : _data.Switches[list[k]].NewThread;
    }

    /// <summary>Program that held the processor for most of the time a thread stood in the queue.</summary>
    private string Occupant(int cpu, double from, double to)
    {
        if (to <= from || !_cpus.TryGetValue(cpu, out var list)) return "";
        var time = new Dictionary<string, double>();
        double end = to;
        for (int k = Before(list, i => _data.Switches[i].T, to); k >= 0 && end > from; k--)
        {
            var s = _data.Switches[list[k]];
            double start = Math.Max(from, s.T);
            string name = _data.Threads.TryGetValue(s.NewThread, out var o) ? o.Name : "";
            if (name.Length > 0) time[name] = time.GetValueOrDefault(name) + end - start;
            end = start;
        }
        return time.Count == 0 ? "" : time.MaxBy(p => p.Value).Key;
    }

    /// <summary>Position of the last item before a moment (or at it, when inclusive), or -1.</summary>
    private static int Before(List<int> list, Func<int, double> time, double t, bool inclusive = false)
    {
        int low = 0, high = list.Count;
        while (low < high) { int mid = (low + high) / 2; if (time(list[mid]) < t || inclusive && time(list[mid]) == t) low = mid + 1; else high = mid; }
        return low - 1;
    }

    private List<PresentMark> Frames(int process) =>
        _data.Presents.Where(p => p.Process == process).GroupBy(p => p.Thread).OrderByDescending(g => g.Count()).FirstOrDefault()?.ToList() ?? [];

    /// <summary>Draws all the time, like a game. Other programs draw only when something changes, so their gaps mean nothing.</summary>
    public bool PresentsSteadily(int process)
    {
        var frames = Frames(process);
        if (frames.Count < 30) return false;
        var gaps = frames.Zip(frames.Skip(1), (a, b) => b.T - a.T).Order().ToList();
        double typical = gaps[gaps.Count / 2];
        return typical < 40 && typical * frames.Count >= (_data.End - _data.Start) * 0.4;
    }

    /// <summary>
    /// The longest delay of a program: the longest gap between frames when it presents frames, otherwise the longest
    /// time its window thread did not return to waiting for messages (that is when Windows shows "not responding").
    /// </summary>
    public (int Thread, double From, double To)? LongestDelay(int process, int windowThread, double minMs, double? at = null)
    {
        (int Thread, double From, double To)? best = null;
        void Offer(int thread, double from, double to)
        {
            // The clocks of the two sources agree to a few milliseconds.
            if (at is { } moment && (moment < from - 30 || moment > to + 30)) return;
            if (to - from >= minMs && (best is null || to - from > best.Value.To - best.Value.From)) best = (thread, from, to);
        }
        if (PresentsSteadily(process))
        {
            var frames = Frames(process);
            for (int i = 1; i < frames.Count; i++) Offer(frames[i].Thread, frames[i - 1].T, frames[i].T);
            // Frozen until the end of the trace: the last frame has no successor.
            Offer(frames[^1].Thread, frames[^1].T, _data.End);
            return best;
        }
        if (!_switches.TryGetValue(windowThread, out var list)) return null;
        double? busySince = null;
        bool idle = false;
        foreach (int i in list)
        {
            var s = _data.Switches[i];
            if (s.OldThread == windowThread && s.ForMessage) { if (busySince is { } b) Offer(windowThread, b, s.T); busySince = null; idle = true; }
            // The start of work already running when the trace begins is unknown, so it is not measured.
            else if (s.NewThread == windowThread && idle && busySince is null) busySince = s.T;
        }
        if (busySince is { } open) Offer(windowThread, open, _data.End);
        return best;
    }
}
