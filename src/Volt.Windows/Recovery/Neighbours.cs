using System.Diagnostics;

namespace Volt.Windows.Recovery;

/// <summary>
/// FAT forgets the pieces of a deleted file. A picture taken after others had been deleted lies in their gaps, and around
/// pictures that still existed then. Those can be recognised: beginning and end are right with nothing left out. So a newer
/// file, whose space seems to run through them, has gone around them. Only files that claim the same space are looked at.
/// </summary>
/// <param name="free">Whether the cluster exists and belongs to no existing file.</param>
/// <param name="offset">Place of a cluster on the drive.</param>
/// <param name="hard">Until when files in three and more pieces are tried; null = as long as there is patience.</param>
internal sealed class Neighbours(IBlockSource source, uint clusters, int cluster, Func<uint, bool> free, Func<uint, long> offset, TimeSpan patience, CancellationToken token, TimeSpan? hard = null, Action<double>? progress = null)
{
    public readonly record struct Lost(uint Start, long Size, string Extension, DateTime? Written);

    /// <summary>Clusters whose owner is certain.</summary>
    public HashSet<uint> Taken { get; } = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<Lost> _open = [];
    private long _told = 1000;
    private readonly Dictionary<uint, DateTime?> _owner = [];
    private List<(Lost File, uint End)> _runs = [];
    private bool[] _seen = [];
    private readonly Dictionary<uint, List<int>> _begins = [];

    /// <summary>Finds the files that are whole and lie in one piece among those that claim space of others.</summary>
    public void FindWhole(IEnumerable<Lost> files)
    {
        _runs = files.Where(f => f.Size > 0 && free(f.Start)).Distinct().Select(f => (File: f, End: End(f))).OrderBy(r => r.File.Start).ToList();
        _seen = new bool[_runs.Count];
        var disputed = new bool[_runs.Count];
        for (int i = 0, last = -1; i < _runs.Count; i++)
        {
            if (!_begins.TryGetValue(_runs[i].File.Start, out var here)) _begins[_runs[i].File.Start] = here = [];
            here.Add(i);
            if (last >= 0 && _runs[i].File.Start <= _runs[last].End) disputed[i] = disputed[last] = true;
            if (last < 0 || _runs[i].End > _runs[last].End) last = i;
        }
        for (int i = 0; i < _runs.Count; i++) if (disputed[i] && !Whole(i)) _open.Add(_runs[i].File);
    }

    /// <summary>Looks at a file once; true when it has just turned out to be whole.</summary>
    private bool Whole(int i)
    {
        if (_seen[i]) return false;
        _seen[i] = true;
        token.ThrowIfCancellationRequested();
        var (file, end) = _runs[i];
        // Whatever begins inside of it later than it was written has taken its space.
        for (int k = _begins[file.Start][0]; k < _runs.Count && _runs[k].File.Start <= end; k++) if (k != i && !Older(_runs[k].File, file)) return false;
        if (_clock.Elapsed >= patience || Run(file, false) is not { } own) return false;
        // Without a known end it counts when the next file begins right behind it.
        if (!(Ends(file, own) ?? _begins.ContainsKey(own[^1] + 1)) || !Begins(file)) return false;
        Take(file, own);
        return true;
    }

    /// <summary>The clusters of a file that goes around whatever is certain, also around what it meets only then.</summary>
    private List<uint>? Around(Lost file)
    {
        while (true)
        {
            if (Run(file, true) is not { } own) return null;
            bool more = false;
            foreach (uint c in own) if (c != file.Start && _begins.TryGetValue(c, out var here)) foreach (int i in here) more |= Whole(i);
            if (!more) return own;
        }
    }

    /// <summary>Marks what films have turned out to consist of.</summary>
    public void Take(IEnumerable<uint> own) => Taken.UnionWith(own);

    /// <returns>The clusters of files that went around others, by start and size.</returns>
    public Dictionary<(uint, long), List<uint>> GoAround()
    {
        var found = new Dictionary<(uint, long), List<uint>>();
        bool Settle(Lost file, List<uint> own)
        {
            found[(file.Start, file.Size)] = own;
            Take(file, own);
            return _open.Remove(file);
        }
        // The newest first: where it lies, an older one is gone. Each one found may be in the way of another or show where its rest begins.
        // What needs many pieces is looked at only when nothing simpler is left: it takes long, and many of these files are gone.
        for (int middles = _open.Count > 0 ? 0 : 3, round = 0; middles <= 2 && round < 40; round++)
        {
            bool more = false;
            if (middles > 0 && _clock.Elapsed >= (hard ?? patience)) return found;
            var files = _open.Where(f => f.Written is not null && !Taken.Contains(f.Start)).OrderByDescending(f => f.Written).ToList();
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                if (_clock.Elapsed >= patience) return found;
                if (Taken.Contains(file.Start) || Around(file) is not { } around || around[^1] - around[0] == around.Count - 1) continue; // nothing was in the way
                bool? ends = Ends(file, around);
                if (ends == false || ends is null && !NewerThanAll(file, around) || !Begins(file) || Right(file, around) == false) continue;
                more |= Settle(file, around);
            }
            // Cameras fill a card from gap to gap. Windows takes the largest gap first and puts the rest into another one.
            var alive = files.Where(f => !Taken.Contains(f.Start) && Begins(f)).DistinctBy(f => f.Start).ToList();
            // Files nobody argued with have an owner as well: their ends must not be taken for others.
            if (alive.Exists(f => FileCheck.KnowsEnd(f.Extension))) for (int i = 0; i < _runs.Count; i++) Whole(i);
            var gaps = Gaps(alive.Select(f => f.Start).ToHashSet());
            foreach (var file in alive)
            {
                token.ThrowIfCancellationRequested();
                if (_clock.Elapsed >= (middles > 0 ? hard ?? patience : patience)) return found;
                if (_clock.ElapsedMilliseconds >= _told) { _told = _clock.ElapsedMilliseconds + 200; progress?.Invoke(Math.Min(1, _clock.Elapsed / patience)); }
                if (FileCheck.KnowsEnd(file.Extension) && (Trail(file, gaps, middles, out bool sure) ?? (sure || middles > 0 ? null : InTwo(file, gaps))) is { } own) more |= Settle(file, own);
            }
            middles = more ? 0 : middles + 1;
        }
        return found;
    }

    /// <summary>Stretches of space whose owner is not known: first cluster and the one behind the last.</summary>
    private List<(uint From, uint To)> Gaps(HashSet<uint> begins)
    {
        var gaps = new List<(uint, uint)>();
        uint from = 0;
        for (uint c = 2; c <= clusters; c++)
        {
            bool open = c < clusters && free(c) && !Taken.Contains(c) && !begins.Contains(c);
            if (open && from == 0) from = c;
            if (!open && from != 0) { gaps.Add((from, c)); from = 0; }
        }
        return gaps;
    }

    private static bool Picture(Lost file) => file.Extension is "jpg" or "jpeg" or "jfif" or "mpo" or "insp" or "thm";

    /// <summary>Whether the picture can be followed to its end; null when it is of another kind.</summary>
    private bool? Right(Lost file, List<uint> own)
    {
        if (!Picture(file)) return null;
        var trail = new JpegTrail(source, offset, cluster, own, file.Size);
        return trail.Begin(out var state) ? trail.Go(ref state, file.Size) == JpegTrail.Outcome.Finished : null;
    }

    /// <summary>What the file has in the gap it begins in.</summary>
    private List<uint> First(Lost file, List<(uint From, uint To)> gaps, long need)
    {
        var own = new List<uint> { file.Start };
        int next = gaps.BinarySearch((file.Start + 1, 0));
        next = next < 0 ? ~next : next;
        if (next < gaps.Count && gaps[next].From == file.Start + 1) for (uint c = gaps[next].From; c < gaps[next].To && own.Count < need; c++) own.Add(c);
        return own;
    }

    /// <summary>A picture in any number of pieces: at the end of each one its data say in which gap it goes on.</summary>
    /// <param name="middles">How many pieces lie between the first and the last.</param>
    /// <param name="sure">The picture could be followed, so there is nothing to guess when this finds nothing.</param>
    private List<uint>? Trail(Lost file, List<(uint From, uint To)> gaps, int middles, out bool sure)
    {
        sure = false;
        if (!Picture(file)) return null;
        long need = (file.Size + cluster - 1) / cluster;
        var own = First(file, gaps, need);
        var trail = new JpegTrail(source, offset, cluster, own, file.Size);
        if (own.Count >= need || !trail.Begin(out var state)) return null;
        sure = true;
        if (trail.Go(ref state, (long)own.Count * cluster) != JpegTrail.Outcome.Reached) return null;
        // Data of another picture may look right for long, because decoding falls into step again. What counts is the whole: the
        // picture has to end at its very last byte, with all its blocks, and there must be one way only to get there.
        List<uint>? answer = null;
        int left = 20_000, ways = 0;
        var used = new HashSet<uint> { file.Start + 1 };
        Search(state, middles);
        return left > 0 && ways == 1 ? answer : null;

        void Search(JpegTrail.State from, int between)
        {
            long rest = need - own.Count;
            int before = own.Count;
            if (between == 0) foreach (var (first, to) in gaps)
            {
                if (used.Contains(first) || to - first < rest) continue;
                foreach (uint at in to - first > rest ? [first, (uint)(to - rest)] : new[] { first })
                {
                    if (--left <= 0 || ways > 1) return;
                    token.ThrowIfCancellationRequested();
                    if (!Ends(file, i => i < before ? own[i] : at + (uint)(i - before), (int)need)) continue;
                    for (uint k = 0; k < rest; k++) own.Add(at + k);
                    var s = from;
                    trail.Forget();
                    if (trail.Go(ref s, file.Size) == JpegTrail.Outcome.Finished && s.At >= file.Size - 64) { ways++; answer = [.. own]; }
                    own.RemoveRange(before, own.Count - before);
                }
            }
            if (between == 0) return;
            // A piece in the middle fills its gap.
            foreach (var (first, to) in gaps)
            {
                if (used.Contains(first) || to - first >= rest) continue;
                if (--left <= 0 || ways > 1 || _clock.Elapsed >= (hard ?? patience)) return;
                token.ThrowIfCancellationRequested();
                for (uint c = first; c < to; c++) own.Add(c);
                var s = from;
                trail.Forget();
                if (trail.Go(ref s, (long)own.Count * cluster) == JpegTrail.Outcome.Reached) { used.Add(first); Search(s, between - 1); used.Remove(first); }
                own.RemoveRange(before, own.Count - before);
            }
        }
    }

    /// <summary>The file fills the gap it begins in, and its rest lies at one edge of another gap: where its end is, and nowhere else.</summary>
    private List<uint>? InTwo(Lost file, List<(uint From, uint To)> gaps)
    {
        long need = (file.Size + cluster - 1) / cluster;
        var own = First(file, gaps, need);
        long rest = need - own.Count;
        if (rest <= 0) return null;
        uint? place = null;
        foreach (var (from, to) in gaps)
        {
            if (to - from < rest || from == file.Start + 1 && own.Count > 1) continue;
            foreach (uint at in to - from == rest ? new[] { from } : [from, (uint)(to - rest)])
            {
                token.ThrowIfCancellationRequested();
                if (!Ends(file, i => i < own.Count ? own[i] : at + (uint)(i - own.Count), (int)need)) continue;
                if (place is not null) return null; // it could be either
                place = at;
            }
        }
        if (place is not { } start) return null;
        for (uint k = 0; k < rest; k++) own.Add(start + k);
        return own;
    }

    private static bool Older(Lost one, Lost than) => one.Written is { } a && than.Written is { } b && a < b;

    private void Take(Lost file, List<uint> own)
    {
        Taken.UnionWith(own);
        foreach (uint c in own) _owner[c] = file.Written;
    }

    private bool NewerThanAll(Lost file, List<uint> around)
    {
        for (uint c = around[0]; c < around[^1]; c++) if (_owner.TryGetValue(c, out var written) && !(written < file.Written)) return false;
        return true;
    }

    /// <summary>Its last cluster when it lies in one piece; the first when there is not enough room.</summary>
    private uint End(Lost file)
    {
        long need = (file.Size + cluster - 1) / cluster;
        for (uint c = file.Start; c < clusters; c++) if (free(c) && --need == 0) return c;
        return file.Start;
    }

    private List<uint>? Run(Lost file, bool aside)
    {
        long need = (file.Size + cluster - 1) / cluster;
        var own = new List<uint>((int)Math.Min(need, 1 << 20));
        for (uint c = file.Start; c < clusters && own.Count < need; c++) if (free(c) && !(aside && Taken.Contains(c))) own.Add(c);
        return own.Count == need ? own : null;
    }

    private bool Begins(Lost file)
    {
        var head = new byte[Math.Min(512, cluster)];
        source.Read(offset(file.Start), head);
        return FileCheck.HeaderFits(file.Extension, head) != false && head.AsSpan().ContainsAnyExcept((byte)0);
    }

    private bool? Ends(Lost file, List<uint> own) => FileCheck.KnowsEnd(file.Extension) && file.Size >= 64 ? Ends(file, i => own[i], own.Count) : null;

    private bool Ends(Lost file, Func<int, uint> at, int count)
    {
        int inside = (int)((file.Size - 1) % cluster) + 1, length = Math.Min(64, inside);
        var tail = new byte[64];
        source.Read(offset(at(count - 1)) + inside - length, tail.AsSpan(64 - length));
        if (length < 64) source.Read(offset(at(count - 2)) + cluster - (64 - length), tail.AsSpan(0, 64 - length));
        return FileCheck.EndFits(file.Extension, tail);
    }
}
