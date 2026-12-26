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
