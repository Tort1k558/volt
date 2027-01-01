namespace Volt.Core.Analysis;

public sealed record FreezePart(ChainKind Kind, string Who, double Ms);

/// <summary>One explained freeze, ready to be stored: program names as Windows reports them, no thread numbers.</summary>
/// <param name="Key">other, self, disk, diskOther, diskBusy, paging, queue, driver, device, idle, unknown or mixed.</param>
/// <param name="Culprit">The program to blame; for paging the one with the most memory, when there is one; for other keys the program that waited last.</param>
/// <param name="Detail">File (disk) or empty.</param>
/// <param name="Drivers">What drivers did was recorded as well. False in everything found before 1.0.0-beta.35: then "its own work" may be that of a driver.</param>
/// <param name="Frame">A long frame of a game; otherwise a window that did not respond.</param>
public sealed record FreezeFinding(string Key, string Program, string Culprit, string Detail, IReadOnlyList<string> Path, double TotalMs, double MainMs, bool Frame, IReadOnlyList<FreezePart> Parts, bool Drivers = false)
{
    /// <summary>Something outside the program itself is named.</summary>
    public bool Blames => Key is "other" or "diskOther" or "diskBusy" or "queue" or "driver" && Culprit.Length > 0;
}

public static class FreezeExplainer
{
    /// <param name="at">Moment of the freeze on the time axis of the trace, when it is known.</param>
    public static FreezeFinding? Explain(TraceData data, int process, int windowThread, double minMs, double? at = null)
    {
        var chain = new WaitChain(data);
        if (chain.LongestDelay(process, windowThread, minMs, at) is not { } d) return null;
        string program = data.Threads.Values.FirstOrDefault(o => o.Process == process).Name ?? "";
        return Describe(program, chain.PresentsSteadily(process), chain.Explain(d.Thread, d.From, d.To), data);
    }

    public static FreezeFinding Describe(string program, bool frame, ChainResult result, TraceData data)
    {
        string Name(int thread) => data.Threads.TryGetValue(thread, out var o) ? o.Name : "";
        bool Own(string name) => name.Equals(program, StringComparison.OrdinalIgnoreCase);
        // Threads of one program count as one step.
        var groups = result.Parts.Select(p =>
        {
            var path = new List<string>();
            foreach (int t in p.Path) if (Name(t) is var n && (path.Count == 0 || path[^1] != n)) path.Add(n);
            return (p.Kind, p.Detail, Path: path, p.Ms);
        }).Select(g =>
        {
            string last = g.Path[^1];
            (string Key, string Who) verdict = g.Kind switch
            {
                // A thread nobody knows is no other program: it may have been one of the game that has ended since.
                ChainKind.Cpu => (Own(last) ? "self" : last.Length == 0 ? "unknown" : "other", last),
                ChainKind.Disk when WaitChain.PageFile(g.Detail) => ("paging", ""),
                ChainKind.Disk => (Own(last) ? "disk" : last.Length == 0 ? "unknown" : "diskOther", last),
                ChainKind.DiskBusy => Own(g.Detail) ? ("disk", last) : ("diskBusy", g.Detail),
                // More threads than processors, and all of them of the same program: it stands in its own way.
                ChainKind.Queue => Own(g.Detail) ? ("self", program) : ("queue", g.Detail),
                ChainKind.Driver => ("driver", g.Detail),
                ChainKind.Device => ("device", last), ChainKind.Idle => ("idle", last), _ => ("unknown", last),
            };
            return (g.Kind, g.Detail, g.Path, g.Ms, verdict.Key, verdict.Who);
        }).ToList();
        // What counts is the reason, not the single file or thread: a game that reads forty small files waits for the drive as well.
        var main = groups.GroupBy(g => (g.Key, Who: g.Who.ToLowerInvariant())).OrderByDescending(g => g.Sum(x => x.Ms)).First().ToList();
        double ms = main.Sum(g => g.Ms);
        var strongest = main.GroupBy(g => (g.Kind, g.Detail, string.Join('>', g.Path))).OrderByDescending(g => g.Sum(x => x.Ms)).First();
        string file = main[0].Key is "disk" or "diskOther" && strongest.Key.Detail is var d && main.Where(g => g.Detail == d).Sum(g => g.Ms) * 2 >= ms ? d : "";
        // A name is given only when it explains at least half of the delay.
        string key = ms < result.Ms * 0.5 ? "mixed" : main[0].Key;
        // For memory that was moved out, the one who took it; only when it is worth closing.
        string hungry = key == "paging" ? data.Memory.Where(m => !Own(m.Name) && m.Bytes >= 1L << 30).OrderByDescending(m => m.Bytes).Select(m => m.Name).FirstOrDefault() ?? "" : "";
        var parts = groups.GroupBy(g => (g.Kind, Who: g.Kind == ChainKind.Driver || g.Kind is ChainKind.Queue or ChainKind.DiskBusy && g.Detail.Length > 0 ? g.Detail : g.Path[^1])).Select(g => new FreezePart(g.Key.Kind, g.Key.Who, g.Sum(x => x.Ms)))
            .Where(p => p.Ms >= result.Ms * 0.02).OrderByDescending(p => p.Ms).Take(6).ToList();
        return new(key, program, key == "paging" ? hungry : main[0].Who, file, strongest.First().Path, result.Ms, ms, frame, parts, data.DriversSeen);
    }
}

/// <summary>
/// Decides which long frames of a game are worth a dump. Measured with tools/dev/fakegame-test.ps1, a dump does not lengthen
/// the following frames; the pause between two and the limit per game only keep the files small. In a real game (Dota 2, 24 December 2026) 18 turns
/// were gone after 11 minutes. So the limit is for what is kept: a clearly stronger stutter takes the place of the weakest.
/// </summary>
public sealed class StutterTrigger
{
    public const int MaxPerGame = 30;
    /// <summary>How much stronger than the weakest one kept a stutter must be once the allowance is used up.</summary>
    public const double Stronger = 1.25;
    public const double MinMs = 50, GapMs = 20_000, ShortGapMs = 1_000;
    private readonly double[] _recent = new double[240];
    private readonly List<double> _kept = [];
    private int _count, _taken;
    private double _median = double.NaN, _last = double.NegativeInfinity, _lastMs;

    public int Taken => _taken;

    /// <param name="offsetMs">Start of the frame on any steady time axis.</param>
    /// <param name="busy">The previous stutter is still being saved; this one is let go without using up a turn.</param>
    public bool Offer(double offsetMs, double frameMs, bool busy = false)
    {
        if (!(frameMs > 0)) return false;
        _recent[_count++ % _recent.Length] = frameMs;
        if (_count < 120) return false;
        if (double.IsNaN(_median) || _count % 60 == 0)
        {
            var sorted = _recent.Take(Math.Min(_count, _recent.Length)).Order().ToArray();
            _median = sorted[sorted.Length / 2];
        }
        if (frameMs < Math.Max(MinMs, _median * FrameStats.StutterFactor) || busy) return false;
        bool full = _kept.Count >= MaxPerGame;
        if (full && frameMs < _kept.Min() * Stronger) return false;
        // A small stutter must not use up the turn of a big one right behind it.
        if (offsetMs - _last < (frameMs >= _lastMs * 2 ? ShortGapMs : GapMs)) return false;
        (_last, _lastMs) = (offsetMs, frameMs);
        if (full) _kept.Remove(_kept.Min());
        _kept.Add(frameMs);
        _taken++;
        return true;
    }
}
