namespace Volt.Core.Analysis;

public sealed record FreezePart(ChainKind Kind, string Who, double Ms);

/// <summary>One explained freeze, ready to be stored: program names as Windows reports them, no thread numbers.</summary>
/// <param name="Key">other, self, disk, diskOther, queue, device, idle, unknown or mixed.</param>
/// <param name="Culprit">The program to blame; for other keys the program that waited last.</param>
/// <param name="Detail">File (disk) or empty.</param>
/// <param name="Frame">A long frame of a game; otherwise a window that did not respond.</param>
public sealed record FreezeFinding(string Key, string Program, string Culprit, string Detail, IReadOnlyList<string> Path, double TotalMs, double MainMs, bool Frame, IReadOnlyList<FreezePart> Parts)
{
    /// <summary>Something outside the program itself is named.</summary>
    public bool Blames => Key is "other" or "diskOther" or "queue" && Culprit.Length > 0;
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
        // Threads of one program count as one step.
        var groups = result.Parts.Select(p =>
        {
            var path = new List<string>();
            foreach (int t in p.Path) if (Name(t) is var n && (path.Count == 0 || path[^1] != n)) path.Add(n);
            return (p.Kind, p.Detail, Path: path, p.Ms);
        }).GroupBy(g => (g.Kind, g.Detail, string.Join('>', g.Path))).Select(g => (g.First().Kind, g.First().Detail, g.First().Path, Ms: g.Sum(x => x.Ms))).OrderByDescending(g => g.Ms).ToList();
        var main = groups[0];
        string last = main.Path[^1];
        bool other = !last.Equals(program, StringComparison.OrdinalIgnoreCase);
        // A name is given only when it explains at least half of the delay.
        string key = main.Ms < result.Ms * 0.5 ? "mixed" : main.Kind switch
        {
            ChainKind.Cpu => other ? "other" : "self",
            ChainKind.Disk => other ? "diskOther" : "disk",
            ChainKind.Queue => "queue", ChainKind.Device => "device", ChainKind.Idle => "idle", _ => "unknown",
        };
        var parts = groups.GroupBy(g => (g.Kind, Who: g.Kind == ChainKind.Queue && g.Detail.Length > 0 ? g.Detail : g.Path[^1])).Select(g => new FreezePart(g.Key.Kind, g.Key.Who, g.Sum(x => x.Ms)))
            .Where(p => p.Ms >= result.Ms * 0.02).OrderByDescending(p => p.Ms).Take(6).ToList();
        return new(key, program, main.Kind == ChainKind.Queue ? main.Detail : last, main.Kind == ChainKind.Disk ? main.Detail : "", main.Path, result.Ms, main.Ms, frame, parts);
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
