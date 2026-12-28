namespace Volt.Windows.Recovery;

/// <summary>
/// Films of packets (TS, MTS) whose places the table knows for certain. Such a film seems to begin wherever a packet begins, so each of
/// its pieces would be listed as a film of its own. A piece of it is in step with it; another film that was written over a part of it
/// is so only by chance, once in 47 places (TS) or 3 (MTS).
/// </summary>
internal sealed class PacketFilms
{
    private readonly List<(long From, long To, long Inside, int Packet)> _pieces = [];

    public PacketFilms(IBlockSource source, IEnumerable<LostFile> known)
    {
        Span<byte> head = stackalloc byte[200];
        foreach (var f in known)
        {
            if (f.Guessed || f.State == LostState.Lost || f.Extension is not ("ts" or "mts" or "m2ts" or "m2t") || f.Size < 4096 || f.Extents.Count == 0 || f.Extents[0].Offset < 0) continue;
            source.Read(f.Extents[0].Offset, head);
            int packet = head[0] == 0x47 && head[188] == 0x47 ? 188 : head[4] == 0x47 && head[196] == 0x47 ? 192 : 0;
            if (packet == 0) continue; // a text of a program, or its beginning was overwritten
            long inside = 0;
            foreach (var e in f.Extents)
            {
                if (e.Offset >= 0) _pieces.Add((e.Offset, e.Offset + e.Length, inside, packet));
                inside += e.Length;
            }
        }
        _pieces.Sort();
    }

    /// <summary>Whether a film that seems to begin here is only the continuation of a known one.</summary>
    public bool Continue(long place)
    {
        int low = 0, high = _pieces.Count;
        while (low < high) { int middle = (low + high) / 2; if (_pieces[middle].From <= place) low = middle + 1; else high = middle; }
        return low > 0 && _pieces[low - 1] is var p && place < p.To && (p.Inside + place - p.From) % p.Packet == 0;
    }
}
