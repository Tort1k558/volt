using System.Diagnostics;

namespace Volt.Windows.Recovery;

/// <summary>
/// FAT forgets the pieces of a deleted file. A picture taken after others had been deleted lies in their gaps, and around
/// pictures that still existed then. Those can be recognised: beginning and end are right with nothing left out. So a newer
/// file, whose space seems to run through them, has gone around them. Only files that claim the same space are looked at.
/// </summary>
/// <param name="free">Whether the cluster exists and belongs to no existing file.</param>
/// <param name="offset">Place of a cluster on the drive.</param>
/// <param name="reading">How long space without an owner is read in search of the ends of pictures.</param>
internal sealed class Neighbours(IBlockSource source, uint clusters, int cluster, Func<uint, bool> free, Func<uint, long> offset, TimeSpan patience, CancellationToken token, TimeSpan reading, Action<double>? progress = null)
{
    public readonly record struct Lost(uint Start, long Size, string Extension, DateTime? Written);

    /// <summary>Clusters with the lists of folders, which lie between the files.</summary>
    public IReadOnlySet<uint> Lists { get; init; } = new HashSet<uint>();

    /// <summary>Clusters whose owner is certain.</summary>
    public ClusterSet Taken { get; } = new(clusters);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<Lost> _open = [];
    private long _told = 1000;
    /// <summary>First and last cluster of what is certain, and when it was written.</summary>
    private readonly List<(uint From, uint To, DateTime? Written)> _owners = [];
    private List<(Lost File, uint End)> _runs = [];
    private bool[] _seen = [];
    private readonly Dictionary<uint, List<int>> _begins = [];

    /// <summary>Finds the files that are whole and lie in one piece among those that claim space of others.</summary>
    public void FindWhole(IEnumerable<Lost> files)
    {
        Taken.UnionWith(Lists);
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
        // Without a known end it counts when the next file, or the list of a folder, begins right behind it.
        if (!(Ends(file, own) ?? (_begins.ContainsKey(own[^1] + 1) || Lists.Contains(own[^1] + 1))) || !Begins(file)) return false;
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
                if (_clock.Elapsed >= patience) return found;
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
        bool picture = Picture(file), sums = FileCheck.HasSums(file.Extension);
        if (!picture && !sums) return null;
        long need = (file.Size + cluster - 1) / cluster;
        var own = First(file, gaps, need);
        if (own.Count >= need) return null;
        JpegTrail? trail = null;
        JpegTrail.State state = default;
        if (picture)
        {
            trail = new(source, offset, cluster, own, file.Size);
            if (!trail.Begin(out state)) return null;
            sure = true;
            if (trail.Go(ref state, (long)own.Count * cluster) != JpegTrail.Outcome.Reached) return null;
        }
        sure = true;
        // Data of another picture may look right for long, because decoding falls into step again. What counts is the whole: the
        // picture has to end at its very last byte, with all its blocks, and there must be one way only to get there. The mark of
        // the end never occurs inside of the data, so the few places that have it at the right offset are where the last piece ends.
        List<uint>? answer = null;
        int ways = 0, first = own.Count;
        long rest = need - first;
        foreach (uint end in EndsOf(file, gaps))
        {
            int g = gaps.FindIndex(x => x.From <= end && end < x.To);
            if (g < 0 || gaps[g].From == file.Start + 1) continue;
            long room = end - gaps[g].From + 1, between = rest - room;
            if (middles == 0) { if (between <= 0) Try((end - (uint)rest + 1, rest)); continue; }
            if (between <= 0) continue;
            for (int h = 0; h < gaps.Count && ways < 2; h++)
            {
                long length = gaps[h].To - gaps[h].From;
                if (h == g || gaps[h].From == file.Start + 1) continue;
                if (middles == 1)
                {
                    if (length < between) continue;
                    Try((gaps[h].From, between), (gaps[g].From, room));
                    if (length > between) Try((gaps[h].To - (uint)between, between), (gaps[g].From, room));
                }
                else if (length < between)
                    for (int k = 0; k < gaps.Count && ways < 2; k++)
                        if (k != h && k != g && gaps[k].From != file.Start + 1 && gaps[k].To - gaps[k].From == between - length) Try((gaps[h].From, length), (gaps[k].From, between - length), (gaps[g].From, room));
            }
        }
        return ways == 1 ? answer : null;

        void Try(params (uint At, long Length)[] pieces)
        {
            token.ThrowIfCancellationRequested();
            if (ways > 1 || _clock.Elapsed >= patience) { ways = 2; return; }
            foreach (var (at, length) in pieces) for (uint k = 0; k < length; k++) own.Add(at + k);
            bool right;
            if (trail is not null)
            {
                var s = state;
                trail.Forget();
                right = trail.Go(ref s, file.Size) == JpegTrail.Outcome.Finished && s.At == file.Size;
            }
            else right = Sums(file, own); // archives and PNG carry checksums of all they hold
            if (right) { ways++; answer = [.. own]; }
            own.RemoveRange(first, own.Count - first);
        }
    }

    private bool Sums(Lost file, List<uint> own)
    {
        var pieces = new List<Extent>();
        long left = file.Size;
        foreach (uint c in own)
        {
            long at = offset(c), length = Math.Min(left, cluster);
            if (pieces.Count > 0 && pieces[^1] is var last && last.Offset + last.Length == at) pieces[^1] = last with { Length = last.Length + length }; else pieces.Add(new(at, length));
            left -= length;
        }
        using var stream = new ExtentStream(source, pieces, file.Size);
        return FileCheck.Complete(file.Extension, stream) == true;
    }

    /// <summary>By which mark a file ends and how many bytes before its end that begins.</summary>
    private static (int Mark, int Before) EndOf(Lost file) => Picture(file) ? (0, 2) : file.Extension == "png" ? (1, 8) : (2, 22);
    private static readonly byte[][] Marks = [[0xFF, 0xD9], [.. "IEND"u8, 0xAE, 0x42, 0x60, 0x82], [0x50, 0x4B, 5, 6]];
    private Dictionary<(int Mark, int Inside), List<uint>>? _ends;

    /// <summary>Clusters where a picture of this size may end. The space without a known owner is read once for this, small gaps first.</summary>
    private List<uint> EndsOf(Lost file, List<(uint From, uint To)> gaps)
    {
        if (_ends is null)
        {
            _ends = [];
            var chunk = new byte[Math.Max(cluster, 4 << 20)];
            var until = _clock.Elapsed + reading;
            foreach (var (from, to) in gaps.OrderBy(g => g.To - g.From))
                for (uint c = from; c < to && _clock.Elapsed < until; )
                {
                    token.ThrowIfCancellationRequested();
                    int n = (int)Math.Min(to - c, chunk.Length / cluster);
                    var data = chunk.AsSpan(0, n * cluster);
                    source.Read(offset(c), data);
                    for (int mark = 0; mark < Marks.Length; mark++)
                        for (int at = 0; data[at..].IndexOf(Marks[mark]) is >= 0 and var next; at += next + 2)
                        {
                            int inside = (at + next) % cluster;
                            if (!_ends.TryGetValue((mark, inside), out var here)) _ends[(mark, inside)] = here = [];
                            here.Add(c + (uint)((at + next) / cluster));
                        }
                    c += (uint)n;
                }
        }
        var (kind, before) = EndOf(file);
        // The mark may lie in the cluster before the last one.
        uint later = (uint)((file.Size - 1) / cluster - (file.Size - before) / cluster);
        return _ends.GetValueOrDefault((kind, (int)((file.Size - before) % cluster)))?.ConvertAll(c => c + later) ?? [];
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
        for (int i = 0, from = 0; i < own.Count; i++)
            if (i == own.Count - 1 || own[i + 1] != own[i] + 1) { _owners.Add((own[from], own[i], file.Written)); from = i + 1; }
    }

    private bool NewerThanAll(Lost file, List<uint> around)
    {
        return !_owners.Exists(o => o.From < around[^1] && o.To > around[0] && !(o.Written < file.Written));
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

    private readonly byte[] _block = new byte[64 << 10];
    private long _blockAt = -1;

    /// <summary>The end of one file and the beginning of the next are mostly in the same block.</summary>
    private void Read(long at, Span<byte> to)
    {
        long block = at / _block.Length * _block.Length;
        if (at + to.Length > block + _block.Length || block + _block.Length > source.Length) { source.Read(at, to); return; }
        if (block != _blockAt) { _blockAt = -1; source.Read(block, _block); _blockAt = block; }
        _block.AsSpan((int)(at - block), to.Length).CopyTo(to);
    }

    private bool Begins(Lost file)
    {
        var head = new byte[Math.Min(512, cluster)];
        Read(offset(file.Start), head);
        // Texts have no mark, but whether something else has been written over them can be seen all the same.
        return FileCheck.HeaderFits(file.Extension, head) != false && head.AsSpan().ContainsAnyExcept((byte)0) && FileCheck.IsText(file.Extension, head.AsSpan(0, (int)Math.Min(head.Length, file.Size))) != false;
    }

    private bool? Ends(Lost file, List<uint> own) => FileCheck.KnowsEnd(file.Extension) && file.Size >= 64 ? Ends(file, i => own[i], own.Count) : null;

    private bool Ends(Lost file, Func<int, uint> at, int count)
    {
        int inside = (int)((file.Size - 1) % cluster) + 1, length = Math.Min(64, inside);
        var tail = new byte[64];
        Read(offset(at(count - 1)) + inside - length, tail.AsSpan(64 - length));
        if (length < 64) Read(offset(at(count - 2)) + cluster - (64 - length), tail.AsSpan(0, 64 - length));
        return FileCheck.EndFits(file.Extension, tail);
    }
}
