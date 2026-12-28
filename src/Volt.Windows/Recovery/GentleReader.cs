namespace Volt.Windows.Recovery;

/// <summary>
/// Reads a drive that may be dying. Every attempt at a damaged place costs the drive seconds and a piece of its remaining
/// life, so no place is tried twice, and while searching large damaged zones are leapt over instead of being taken apart.
/// Only when a chosen file is saved are the pieces made as small as they can be.
/// </summary>
/// <param name="read">Fills the buffer or throws an IOException.</param>
/// <param name="alive">Whether the drive is still there at all.</param>
internal sealed class GentleReader(GentleReader.Raw read, Func<bool> alive)
{
    public delegate void Raw(long offset, Span<byte> buffer);

    public const int Smallest = 4096, Coarse = 64 << 10;
    /// <summary>After so many damaged bytes in a row a piece that fails is given up as a whole.</summary>
    public const long Zone = 1 << 20;
    /// <summary>After so many dead bytes in a row, also while a file is saved, only the end of the zone is looked for.</summary>
    private const long Long = 128 << 10;

    /// <summary>Places given up, beginning → end; sorted and never overlapping. The second kind was not looked at closely.</summary>
    private readonly SortedList<long, long> _dead = [], _skipped = [];
    private readonly object _lock = new();
    private volatile bool _any;
    private long _zeros;

    // ---- a drive that is gone without anybody saying so ----
    /// <summary>
    /// Given up since the last read that went well. For some seconds after a drive has been pulled out, Windows still says it
    /// is there while every read fails; all of this may be perfectly fine.
    /// </summary>
    private readonly List<(long From, long To)> _doubt = [];
    private long _good = -1, _doubted;
    private const long ProbeEvery = 1 << 20;

    private void Went(long offset)
    {
        Interlocked.Exchange(ref _good, offset);
        if (Interlocked.Read(ref _doubted) == 0) return;
        lock (_lock) { _doubt.Clear(); Interlocked.Exchange(ref _doubted, 0); }
    }

    private void Doubt(long from, long to)
    {
        long before, now;
        lock (_lock)
        {
            before = _doubted;
            now = before + to - from;
            Interlocked.Exchange(ref _doubted, now);
            if (_doubt.Count > 0 && _doubt[^1].To == from) _doubt[^1] = (_doubt[^1].From, to); else _doubt.Add((from, to));
        }
        if (before / ProbeEvery == now / ProbeEvery || Interlocked.Read(ref _good) < 0) return;
        // A place that was fine a moment ago: when it fails as well, it is not the place.
        try { read(Interlocked.Read(ref _good), new byte[Smallest]); }
        catch (IOException) { throw new DriveGoneException(); }
        // It is there, so the damage is real. A drive that keeps disappearing must not be sent over the same dead zone for ever.
        lock (_lock) { _doubt.Clear(); Interlocked.Exchange(ref _doubted, 0); }
    }

    /// <summary>Something could not be read just now: is it the place, or is the drive gone? Ends with <see cref="DriveGoneException"/> when it is.</summary>
    public void MakeSure()
    {
        long good = Interlocked.Read(ref _good);
        bool there = alive();
        if (there && good >= 0) try { read(good, new byte[Smallest]); } catch (IOException) { there = false; }
        if (there) return;
        TakeBack();
        throw new DriveGoneException();
    }

    /// <summary>After the drive has disappeared: what was given up since the last good read has not been looked at at all.</summary>
    public IReadOnlyList<(long From, long To)> TakeBack()
    {
        lock (_lock)
        {
            var back = _doubt.ToList();
            foreach (var (from, to) in back)
            {
                foreach (var (a, b) in _dead.Where(d => d.Key < to && d.Value > from).Select(d => (d.Key, d.Value)).ToList())
                {
                    _dead.Remove(a);
                    if (a < from) _dead[a] = from;
                    if (b > to) _dead[to] = b;
                }
            }
            _doubt.Clear();
            Interlocked.Exchange(ref _doubted, 0);
            return back;
        }
    }

    /// <summary>Set while files are saved: places that were leapt over get their one close look.</summary>
    public bool Closely { get; set; }

    /// <summary>Bytes that were handed out as zeros because they could not be read; counts every time.</summary>
    public long Zeros => Interlocked.Read(ref _zeros);

    public IReadOnlyList<(long From, long To)> Dead { get { lock (_lock) return _dead.Select(x => (x.Key, x.Value)).ToList(); } }
    /// <summary>The worst that is known of a range.</summary>
    public Reading How(long offset, long length)
    {
        if (!_any) return Reading.Fine;
        lock (_lock) return Touches(_dead) ? Reading.Dead : Touches(_skipped) ? Reading.Leapt : Reading.Fine;
        bool Touches(SortedList<long, long> list) => After(list, offset + length - 1) is > 0 and var i && list.Values[i - 1] > offset;
    }

    /// <summary>Leapt over and not looked at closely yet.</summary>
    public IReadOnlyList<(long From, long To)> Skipped { get { lock (_lock) return _skipped.Select(x => (x.Key, x.Value)).ToList(); } }
    /// <summary>Places known to be dead from an earlier attempt.</summary>
    public void Assume(IEnumerable<(long From, long To)> dead) { foreach (var (from, to) in dead) Mark(_dead, from, to); }

    public void Read(long offset, Span<byte> buffer)
    {
        if (!_any) { Try(offset, buffer); return; }
        for (int at = 0; at < buffer.Length;)
        {
            var (known, end) = Known(offset + at, offset + buffer.Length);
            int n = (int)(end - offset - at);
            if (known) Give(buffer.Slice(at, n)); else Try(offset + at, buffer.Slice(at, n));
            at += n;
        }
    }

    private void Give(Span<byte> part) { part.Clear(); Interlocked.Add(ref _zeros, part.Length); }

    private void Try(long offset, Span<byte> buffer)
    {
        try { read(offset, buffer); Went(offset); return; }
        catch (IOException) { if (!alive()) throw new DriveGoneException(); }
        bool closely = Closely;
        if (buffer.Length <= (closely ? Smallest : Coarse) || !closely && RunBefore(offset) >= Zone)
        {
            Mark(closely || buffer.Length <= Smallest ? _dead : _skipped, offset, offset + buffer.Length);
            Doubt(offset, offset + buffer.Length);
            Give(buffer);
            return;
        }
        if (closely && RunBefore(offset, deadOnly: true) is >= Long and var run) { Along(offset, buffer, run); return; }
        int half = Math.Max(Smallest, buffer.Length / 2 / Smallest * Smallest);
        Try(offset, buffer[..half]);
        Try(offset + half, buffer[half..]);
    }

    /// <summary>
    /// Follows a long dead zone to its end. Only the last sector of every step is tried; when the drive gives it, the edge lies in
    /// that step and is found by halving. Sound places shorter than a step may be passed over, so the steps are short at first.
    /// </summary>
    private void Along(long offset, Span<byte> buffer, long run)
    {
        for (int at = 0; at < buffer.Length;)
        {
            int n = Math.Min(run + at >= Zone ? Coarse : 4 * Smallest, buffer.Length - at), bad = -1, good = (n - 1) / Smallest;
            if (Gives(offset + at, good, buffer.Slice(at, n)))
            {
                while (good - bad > 1) { int middle = (bad + good) / 2; if (Gives(offset + at, middle, buffer.Slice(at, n))) good = middle; else bad = middle; }
                if (good > 0) GiveUp(offset + at, buffer.Slice(at, good * Smallest));
                // The first good sector is in the buffer already. Going on behind it ends the run, so this cannot call itself for ever.
                int next = at + (good + 1) * Smallest;
                if (next < buffer.Length) Try(offset + next, buffer[next..]);
                return;
            }
            GiveUp(offset + at, buffer.Slice(at, n));
            at += n;
        }
    }

    private void GiveUp(long offset, Span<byte> part)
    {
        Mark(_dead, offset, offset + part.Length);
        Doubt(offset, offset + part.Length);
        Give(part);
    }

    private bool Gives(long offset, int piece, Span<byte> all)
    {
        int from = piece * Smallest;
        try { read(offset + from, all.Slice(from, Math.Min(Smallest, all.Length - from))); Went(offset + from); return true; }
        catch (IOException) { if (!alive()) throw new DriveGoneException(); return false; }
    }

    /// <summary>Whether the place is given up, and how far that holds.</summary>
    private (bool Known, long End) Known(long at, long limit)
    {
        lock (_lock)
        {
            long end = limit;
            foreach (var list in Closely ? new[] { _dead } : [_dead, _skipped])
            {
                int i = After(list, at);
                if (i > 0 && list.Values[i - 1] > at) return (true, Math.Min(limit, list.Values[i - 1]));
                if (i < list.Count) end = Math.Min(end, list.Keys[i]);
            }
            return (false, end);
        }
    }

    private long RunBefore(long at, bool deadOnly = false)
    {
        lock (_lock)
        {
            long from = at;
            for (bool more = true; more;)
            {
                more = false;
                foreach (var list in deadOnly ? new[] { _dead } : [_dead, _skipped])
                {
                    int i = After(list, from - 1);
                    if (i > 0 && list.Values[i - 1] >= from && list.Keys[i - 1] < from) { from = list.Keys[i - 1]; more = true; }
                }
            }
            return at - from;
        }
    }

    private void Mark(SortedList<long, long> list, long from, long to)
    {
        lock (_lock)
        {
            int i = After(list, from);
            if (i > 0 && list.Values[i - 1] >= from) { i--; from = list.Keys[i]; to = Math.Max(to, list.Values[i]); list.RemoveAt(i); }
            while (i < list.Count && list.Keys[i] <= to) { to = Math.Max(to, list.Values[i]); list.RemoveAt(i); }
            list[from] = to;
        }
        _any = true;
    }

    /// <summary>Index of the first entry that begins behind the place.</summary>
    private static int After(SortedList<long, long> list, long at)
    {
        int low = 0, high = list.Count;
        while (low < high) { int mid = (low + high) / 2; if (list.Keys[mid] <= at) low = mid + 1; else high = mid; }
        return low;
    }
}
