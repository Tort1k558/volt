namespace Volt.Windows.Recovery;

/// <summary>
/// The free room of a volume in order. Thousands of files begin in it, and for each the room ahead is asked for; counted anew
/// every time, that alone took longer than reading the files. Each cluster is looked at once, and only as far as needed.
/// </summary>
internal sealed class FreeRoom(LostVolume volume, CancellationToken token)
{
    /// <summary>More pieces than this say nothing about one file any more.</summary>
    internal const int MostPieces = 64;
    private readonly List<(long From, long To)> _runs = [];
    private long _seen;

    /// <summary>Free clusters from here on; space of existing files in between is left out.</summary>
    public List<Extent> From(long cluster, long most)
    {
        var list = new List<Extent>();
        for (int i = First(cluster); most > 0 && list.Count < MostPieces && Known(i); i++)
        {
            long from = Math.Max(cluster, _runs[i].From), length = Math.Min((_runs[i].To - from) * volume.Cluster, (most + volume.Cluster - 1) / volume.Cluster * volume.Cluster);
            list.Add(new(volume.ClusterBase + from * volume.Cluster, length));
            most -= length;
        }
        return list;
    }

    /// <summary>The run that holds this cluster, or the next one.</summary>
    private int First(long cluster)
    {
        while (_seen <= cluster && Next()) { }
        int low = 0, high = _runs.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_runs[middle].To <= cluster) low = middle + 1; else high = middle;
        }
        return low;
    }

    private bool Known(int i)
    {
        while (_runs.Count <= i) if (!Next()) return false;
        return true;
    }

    private bool Next()
    {
        long c = _seen, end = volume.Clusters;
        void Look() { if ((c & 0xFFFFF) == 0) token.ThrowIfCancellationRequested(); }
        while (c < end && !volume.IsFree(c)) { c++; Look(); }
        long from = c;
        while (c < end && volume.IsFree(c)) { c++; Look(); }
        _seen = c;
        if (c > from) _runs.Add((from, c));
        return c > from;
    }
}
