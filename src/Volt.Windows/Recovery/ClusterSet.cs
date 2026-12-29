namespace Volt.Windows.Recovery;

/// <summary>Clusters of a drive, one bit each. A set of numbers takes some thirty bytes for each: hundreds of megabytes with millions of clusters.</summary>
internal sealed class ClusterSet(long clusters)
{
    private readonly byte[] _bits = new byte[(clusters + 7) / 8];

    public bool Contains(uint c) => c >> 3 < _bits.Length && (_bits[c >> 3] & 1 << (int)(c & 7)) != 0;
    public void Add(uint c) { if (c >> 3 < _bits.Length) _bits[c >> 3] |= (byte)(1 << (int)(c & 7)); }
    public void UnionWith(IEnumerable<uint> all) { foreach (uint c in all) Add(c); }
    public ClusterSet Copy() { var copy = new ClusterSet(_bits.Length * 8L); _bits.CopyTo(copy._bits, 0); return copy; }
}

/// <summary>
/// The links from cluster to cluster. Two kinds of pieces take no memory: those without any link, and those where each cluster leads to
/// the next one. A drive consists of little else, and as a plain array, once more while it was read, the table of an 8 TB drive took
/// more than two gigabytes.
/// </summary>
internal sealed class ClusterTable(long length)
{
    private const int Shift = 14, Mask = (1 << Shift) - 1; // 64 KB, small enough not to be a large object
    /// <summary>Stands for a piece where every cluster leads to the next one.</summary>
    private static readonly uint[] Straight = [];
    private readonly uint[]?[] _pages = new uint[]?[(length + Mask) >> Shift];

    public long Length { get; } = length;

    public uint this[long i]
    {
        get => (ulong)i >= (ulong)Length ? throw new ArgumentOutOfRangeException(nameof(i)) : _pages[i >> Shift] is not { } page ? 0 : page.Length == 0 ? (uint)(i + 1) : page[i & Mask];
        set
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((ulong)i, (ulong)Length, nameof(i));
            var page = _pages[i >> Shift];
            if (page is null)
            {
                if (value == 0) return;
                page = _pages[i >> Shift] = new uint[1 << Shift];
            }
            else if (page.Length == 0)
            {
                if (value == (uint)(i + 1)) return;
                page = new uint[1 << Shift];
                for (int k = 0; k < page.Length; k++) page[k] = (uint)((i & ~(long)Mask) + k + 1);
                _pages[i >> Shift] = page;
            }
            page[i & Mask] = value;
        }
    }

    /// <summary>Pieces that take memory.</summary>
    internal int Held => _pages.Count(p => p is { Length: > 0 });

    /// <summary>At least this many clusters are in use; the first two entries are none.</summary>
    public bool Uses(int count)
    {
        for (int k = 0; k < _pages.Length && count > 0; k++)
            if (_pages[k] is { } page)
                if (page.Length == 0) count -= 1 << Shift;
                else for (int i = k == 0 ? 2 : 0; i < page.Length && count > 0; i++) if (page[i] != 0) count--;
        return count <= 0;
    }

    /// <summary>Entries of four bytes, as they lie on the drive.</summary>
    /// <param name="first">Number of the first one; a multiple of a piece.</param>
    public void Take(long first, ReadOnlySpan<byte> raw, uint mask)
    {
        for (; raw.Length >= 4 && first < Length; first += 1 << Shift, raw = raw.Length > 4 << Shift ? raw[(4 << Shift)..] : default)
        {
            var part = raw[..Math.Min(4 << Shift, raw.Length)];
            if (!part.ContainsAnyExcept((byte)0)) continue;
            int count = (int)Math.Min(part.Length / 4, Length - first), k = 0;
            uint At(ReadOnlySpan<byte> from, int n) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(from[(n * 4)..]) & mask;
            while (k < count && At(part, k) == (uint)(first + k + 1)) k++;
            if (k == 1 << Shift) { _pages[first >> Shift] = Straight; continue; }
            var page = new uint[1 << Shift];
            for (k = 0; k < count; k++) page[k] = At(part, k);
            _pages[first >> Shift] = page;
        }
    }

    public static ClusterTable Read(IBlockSource source, long at, long count, uint mask)
    {
        var table = new ClusterTable(count);
        var raw = new byte[1 << 20];
        for (long from = 0; from < count * 4; from += raw.Length)
        {
            var part = raw.AsSpan(0, (int)Math.Min(raw.Length, count * 4 - from));
            source.Read(at + from, part);
            table.Take(from / 4, part, mask);
        }
        return table;
    }
}

/// <summary>
/// A yes or no for every cluster. Pieces that are all "no" or all "yes" take no memory: with 4 KB clusters, the usual ones of NTFS, one such
/// map has 256 MB for 8 TB, and a search needs up to three. More than two thousand million are possible, which a BitArray cannot hold.
/// </summary>
internal sealed class ClusterBits(long length)
{
    private const int Shift = 19, Mask = (1 << Shift) - 1, Bytes = 1 << (Shift - 3); // 64 KB
    /// <summary>Stands for a piece where everything is "yes".</summary>
    private static readonly byte[] Full = [];
    private readonly byte[]?[] _pages = new byte[]?[(length + Mask) >> Shift];

    public bool this[long i]
    {
        get => _pages[i >> Shift] is { } page && (page.Length == 0 || (page[(i & Mask) >> 3] & 1 << (int)(i & 7)) != 0);
        set
        {
            var page = _pages[i >> Shift];
            if (page is null) { if (!value) return; page = _pages[i >> Shift] = new byte[Bytes]; }
            else if (page.Length == 0) { if (value) return; page = _pages[i >> Shift] = new byte[Bytes]; page.AsSpan().Fill(0xFF); }
            if (value) page[(i & Mask) >> 3] |= (byte)(1 << (int)(i & 7)); else page[(i & Mask) >> 3] &= (byte)~(1 << (int)(i & 7));
            // Mostly they are set in order, so this is the moment when a piece is complete.
            if (value && (i & Mask) == Mask && !page.AsSpan().ContainsAnyExcept((byte)0xFF)) _pages[i >> Shift] = Full;
        }
    }

    /// <summary>"Yes" for all from here up to, and without, the end.</summary>
    public void Set(long from, long end)
    {
        for (end = Math.Min(end, length); from < end;)
            if ((from & Mask) == 0 && end - from > Mask) { _pages[from >> Shift] = Full; from += Mask + 1; }
            else this[from++] = true;
    }

    /// <summary>Pieces that take memory.</summary>
    internal int Held => _pages.Count(p => p is { Length: > 0 });

    /// <summary>A map as it lies on the drive, one bit for each.</summary>
    public static ClusterBits Read(Stream map, long length)
    {
        var bits = new ClusterBits(length);
        var raw = new byte[Bytes];
        for (long left = (length + 7) / 8, page = 0; left > 0; left -= Bytes, page++)
        {
            var part = raw.AsSpan(0, (int)Math.Min(Bytes, left));
            int n = map.ReadAtLeast(part, part.Length, throwOnEndOfStream: false);
            part[n..].Clear();
            if (part.Length == Bytes && !part.ContainsAnyExcept((byte)0xFF)) bits._pages[page] = Full;
            else if (part.ContainsAnyExcept((byte)0)) part.CopyTo(bits._pages[page] = new byte[Bytes]);
            if (n < part.Length) break;
        }
        return bits;
    }
}
