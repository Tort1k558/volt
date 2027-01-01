namespace Volt.Core.Analysis;

/// <summary>A time in which one processor was held by drivers without a break.</summary>
/// <param name="Parts">Time of each routine in it, without what others took in the middle of it.</param>
public sealed record BlockedStretch(int Cpu, double StartUs, double LengthUs, IReadOnlyDictionary<ulong, double> Parts);

/// <summary>
/// Joins driver calls that follow each other at once. Windows works off everything that has queued up before any program gets the
/// processor again: twenty calls of 0.3 ms make the sound wait for 6 ms, although each of them looks harmless. An interrupt in the
/// middle of a call belongs to its own driver and not to the one that was interrupted.
/// </summary>
/// <param name="keepUs">Shorter stretches are not kept.</param>
/// <param name="poolUs">The shorter ones are added up for every so many µs instead; 0 = they are left out.</param>
public sealed class BlockedStretches(double keepUs, double poolUs = 0)
{
    /// <summary>With less time between two calls no program has got anywhere.</summary>
    public const double GapUs = 10;
    private const int Foldable = 64;

    private sealed class Cpu
    {
        public double Start = double.NaN, End;
        /// <summary>The last calls one by one, because a longer call that surrounds them may still end.</summary>
        public readonly List<(double Start, ulong Routine, double Own)> Last = [];
        public readonly Dictionary<ulong, double> Folded = [];
    }

    private readonly Dictionary<int, Cpu> _cpus = [];
    public List<BlockedStretch> Found { get; } = [];
    private readonly Dictionary<(int Cpu, long Slot), Dictionary<ulong, double>> _pool = [];
    /// <summary>What the short ones took together, slot by slot. A busy network card makes a hundred thousand of them in a second.</summary>
    public IEnumerable<BlockedStretch> Pooled => _pool.Select(p => new BlockedStretch(p.Key.Cpu, p.Key.Slot * poolUs, poolUs, p.Value));
    /// <summary>Time of every routine without what others took in the middle of it, for the whole measurement.</summary>
    public Dictionary<ulong, double> OwnUs { get; } = [];

    /// <summary>Calls come in the order in which they ended, as Windows reports them.</summary>
    public void Add(int processor, double startUs, double endUs, ulong routine)
    {
        if (!_cpus.TryGetValue(processor, out var c)) _cpus[processor] = c = new();
        if (!double.IsNaN(c.Start) && startUs > c.End + GapUs) Close(processor, c);
        double own = endUs - startUs;
        for (int i = c.Last.Count - 1; i >= 0 && c.Last[i].Start >= startUs; i--) own -= c.Last[i].Own;
        own = Math.Max(0, own);
        c.Last.Add((startUs, routine, own));
        OwnUs[routine] = OwnUs.GetValueOrDefault(routine) + own;
        c.Start = double.IsNaN(c.Start) ? startUs : Math.Min(c.Start, startUs);
        c.End = Math.Max(c.End, endUs);
        if (c.Last.Count >= Foldable * 2) Fold(c, Foldable);
    }

    /// <summary>The measurement has ended.</summary>
    public void Finish() { foreach (var (processor, c) in _cpus) if (!double.IsNaN(c.Start)) Close(processor, c); }

    private static void Fold(Cpu c, int count)
    {
        for (int i = 0; i < count; i++) c.Folded[c.Last[i].Routine] = c.Folded.GetValueOrDefault(c.Last[i].Routine) + c.Last[i].Own;
        c.Last.RemoveRange(0, count);
    }

    private void Close(int processor, Cpu c)
    {
        if (c.End - c.Start >= keepUs)
        {
            Fold(c, c.Last.Count);
            Found.Add(new(processor, c.Start, c.End - c.Start, new Dictionary<ulong, double>(c.Folded)));
        }
        else if (poolUs > 0)
        {
            Fold(c, c.Last.Count);
            var key = (processor, (long)Math.Floor(c.Start / poolUs));
            if (!_pool.TryGetValue(key, out var sum)) _pool[key] = sum = [];
            foreach (var (routine, own) in c.Folded) sum[routine] = sum.GetValueOrDefault(routine) + own;
        }
        c.Last.Clear();
        c.Folded.Clear();
        (c.Start, c.End) = (double.NaN, 0);
    }
}
