using System.Diagnostics;

namespace Volt.Windows.Recovery;

/// <summary>
/// Where indexes of films ("moov") lie on a drive. Many films may look for theirs, and each would read gigabytes: ten films of
/// 2 GB without an index took 77 seconds instead of one. So every place is read once for all of them, and not for ever.
/// </summary>
/// <param name="known">Places already found by going through the whole drive, in order; null = look for them when they are needed.</param>
internal sealed class FilmSearch(IBlockSource source, long clusterBase, int cluster, List<long>? known, TimeSpan patience, CancellationToken token = default, Action<double>? progress = null)
{
    /// <summary>For the quick search, and for the thorough one, where nothing has to be read for this any more.</summary>
    public static readonly TimeSpan Quick = TimeSpan.FromSeconds(30), Thorough = TimeSpan.FromMinutes(5);

    private readonly int _block = Math.Max(4 << 20, cluster);
    private readonly Dictionary<long, List<long>> _blocks = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private byte[]? _buffer;
    private long _told;

    /// <summary>What could not be put together by now stays as it was guessed.</summary>
    public bool Tired
    {
        get
        {
            token.ThrowIfCancellationRequested();
            if (progress is not null && _clock.ElapsedMilliseconds >= _told) { _told = _clock.ElapsedMilliseconds + 200; progress(Math.Min(1, _clock.Elapsed / patience)); }
            return _clock.Elapsed > patience;
        }
    }

    /// <param name="places">Free clusters of the drive, in order.</param>
    /// <param name="until">Only clusters before this one; 0 = all.</param>
    /// <returns>The next of these clusters, from this one on, that has an index at this offset; -1 when there is none.</returns>
    public int Next(List<long> places, int from, int inside, int until = 0)
    {
        if (until <= 0) until = places.Count;
        if (from >= until) return -1;
        long first = places[from] + inside, final = places[until - 1] + inside;
        if (known is not null)
        {
            int i = known.BinarySearch(first);
            for (i = i < 0 ? ~i : i; i < known.Count && known[i] <= final; i++) if (places.BinarySearch(known[i] - inside) is >= 0 and var n) return n;
            return -1;
        }
        for (long b = (places[from] - clusterBase) / _block, last = (final - clusterBase) / _block; b <= last && !Tired; b++)
            foreach (long at in In(b, places))
                if (at >= first && at <= final && places.BinarySearch(at - inside) is >= 0 and var n) return n;
        return -1;
    }

    private List<long> In(long block, List<long> places)
    {
        if (_blocks.TryGetValue(block, out var found)) return found;
        long begin = clusterBase + block * _block;
        int i = places.BinarySearch(begin);
        i = i < 0 ? ~i : i;
        if (i >= places.Count || places[i] >= begin + _block) return []; // nothing free in it
        _buffer ??= new byte[_block];
        token.ThrowIfCancellationRequested();
        source.Read(begin, _buffer);
        Collect(_buffer, begin, found = []);
        return _blocks[block] = found;
    }

    /// <summary>Adds the place of the length in front of every "moov".</summary>
    public static void Collect(ReadOnlySpan<byte> data, long begin, List<long> to)
    {
        for (int at = 0; data[at..].IndexOf("moov"u8) is >= 0 and var next; at += next + 4) if (at + next >= 4) to.Add(begin + at + next - 4);
    }
}
