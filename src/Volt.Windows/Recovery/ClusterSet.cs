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
/// The links from cluster to cluster. Pieces without any link take no memory: on exFAT nearly everything is such a piece, because files
/// that lie in one run are not entered at all. As a plain array, and once more while it was read, the table of an 8 TB drive took half a gigabyte.
/// </summary>
internal sealed class ClusterTable(long length)
{
    private const int Shift = 14, Mask = (1 << Shift) - 1; // 64 KB, small enough not to be a large object
    private readonly uint[]?[] _pages = new uint[]?[(length + Mask) >> Shift];

    public long Length { get; } = length;

    public uint this[long i]
    {
        get => (ulong)i < (ulong)Length ? _pages[i >> Shift] is { } page ? page[i & Mask] : 0 : throw new ArgumentOutOfRangeException(nameof(i));
        set
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((ulong)i, (ulong)Length, nameof(i));
            if (_pages[i >> Shift] is { } page) page[i & Mask] = value;
            else if (value != 0) (_pages[i >> Shift] = new uint[1 << Shift])[i & Mask] = value;
        }
    }

    /// <summary>Pieces of the table that are held.</summary>
    internal int Pages => _pages.Count(p => p is not null);

    /// <summary>At least this many clusters are in use; the first two entries are none.</summary>
    public bool Uses(int count)
    {
        for (int k = 0; k < _pages.Length && count > 0; k++)
            if (_pages[k] is { } page) for (int i = k == 0 ? 2 : 0; i < page.Length && count > 0; i++) if (page[i] != 0) count--;
        return count <= 0;
    }

    /// <summary>Entries of four bytes, as they lie on the drive.</summary>
    public void Take(long first, ReadOnlySpan<byte> raw, uint mask)
    {
        if (!raw.ContainsAnyExcept((byte)0)) return;
        for (int k = 0; k + 4 <= raw.Length && first + k / 4 < Length; k += 4)
            if (System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(raw[k..]) is not 0 and var v) this[first + k / 4] = v & mask;
    }

    public static ClusterTable Read(IBlockSource source, long at, long count, uint mask)
    {
        var table = new ClusterTable(count);
        var raw = new byte[1 << 20];
        for (long from = 0; from < count * 4; from += raw.Length)
        {
            var part = raw.AsSpan(0, (int)Math.Min(raw.Length, count * 4 - from));
            source.Read(at + from, part);
            for (int k = 0; k < part.Length; k += 4 << Shift) table.Take((from + k) / 4, part.Slice(k, Math.Min(4 << Shift, part.Length - k)), mask);
        }
        return table;
    }
}

/// <summary>A yes or no for every cluster; pieces that are all "no" take no memory. More than two thousand million are possible, which a BitArray cannot hold.</summary>
internal sealed class ClusterBits(long length)
{
    private const int Shift = 19, Mask = (1 << Shift) - 1; // 64 KB
    private readonly byte[]?[] _pages = new byte[]?[(length + Mask) >> Shift];

    public bool this[long i]
    {
        get => _pages[i >> Shift] is { } page && (page[(i & Mask) >> 3] & 1 << (int)(i & 7)) != 0;
        set
        {
            var page = _pages[i >> Shift];
            if (page is null) { if (!value) return; page = _pages[i >> Shift] = new byte[1 << (Shift - 3)]; }
            if (value) page[(i & Mask) >> 3] |= (byte)(1 << (int)(i & 7)); else page[(i & Mask) >> 3] &= (byte)~(1 << (int)(i & 7));
        }
    }
}
