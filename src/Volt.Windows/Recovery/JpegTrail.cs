namespace Volt.Windows.Recovery;

/// <summary>
/// Follows the compressed data of a JPEG picture from block to block without making a picture of it. Foreign data often give
/// themselves away: a code that does not exist, too many values in a block, a marker where none belongs. Not always, for decoding
/// falls into step again; but then the number of blocks at the end is wrong. Ordinary (baseline) pictures only, as cameras write them.
/// </summary>
internal sealed class JpegTrail(IBlockSource source, Func<uint, long> offset, int cluster, List<uint> own, long size)
{
    public enum Outcome { Reached, Wrong, Finished }

    /// <summary>A place between two blocks from which it can go on, also with other clusters behind.</summary>
    public struct State { public long At; internal uint Bits; internal int Count, Padding, Block, Marker; }

    private readonly byte[] _buffer = new byte[Math.Max(cluster, 64 << 10)];
    private long _from = -1, _to = -1, _limit;
    private bool _short;
    private readonly ushort[]?[] _codes = new ushort[]?[8];
    private readonly List<(int Dc, int Ac)> _blocks = [];
    private int _total, _interval;

    private int Byte(long at)
    {
        if (at >= _limit) { _short = true; return 0; }
        if (at < _from || at >= _to)
        {
            int first = (int)(at / cluster), n = 1;
            while ((n + 1) * cluster <= _buffer.Length && first + n < own.Count && own[first + n] == own[first] + n) n++;
            source.Read(offset(own[first]), _buffer.AsSpan(0, n * cluster));
            (_from, _to) = ((long)first * cluster, (long)(first + n) * cluster);
        }
        return _buffer[at - _from];
    }
    private int Word(long at) => Byte(at) << 8 | Byte(at + 1);

    /// <summary>The clusters behind the end have changed.</summary>
    public void Forget() => _from = _to = -1;

    /// <summary>Reads everything in front of the compressed data. False when it is no picture of the ordinary kind.</summary>
    public bool Begin(out State state)
    {
        state = default;
        (_limit, _short) = (Math.Min(size, (long)own.Count * cluster), false);
        if (Word(0) != 0xFFD8) return false;
        var parts = new Dictionary<int, (int H, int V)>();
        int width = 0, height = 0;
        for (long at = 2; !_short;)
        {
            while (Byte(at) == 0xFF && Byte(at + 1) == 0xFF && !_short) at++;
            if (Byte(at) != 0xFF) return false;
            int marker = Byte(at + 1), length = Word(at + 2);
            if (length < 2) return false;
            long p = at + 4, end = at + 2 + length;
            switch (marker)
            {
                case 0xC0 or 0xC1:
                    if (Byte(p) != 8) return false;
                    (height, width) = (Word(p + 1), Word(p + 3));
                    for (int i = 0, n = Byte(p + 5); i < n; i++) parts[Byte(p + 6 + i * 3)] = (Byte(p + 7 + i * 3) >> 4, Byte(p + 7 + i * 3) & 15);
                    break;
                case > 0xC1 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC: return false; // progressive and rarer kinds
                case 0xC4:
                    while (p < end && !_short)
                    {
                        int id = Byte(p++);
                        if ((id & 0xEC) != 0) return false;
                        var table = new ushort[65536];
                        long value = p + 16;
                        for (int bits = 1, code = 0; bits <= 16; bits++, code <<= 1)
                            for (int i = 0, n = Byte(p + bits - 1); i < n; i++, code++)
                            {
                                if (code >> bits != 0) return false;
                                table.AsSpan(code << 16 - bits, 1 << 16 - bits).Fill((ushort)(bits << 8 | Byte(value++)));
                            }
                        _codes[id >> 4 << 2 | id & 3] = table;
                        p = value;
                    }
                    break;
                case 0xDD: _interval = Word(p); break;
                case 0xDA:
                    int count = Byte(p);
                    if (count != parts.Count || width == 0 || height == 0) return false;
                    for (int i = 0; i < count; i++)
                    {
                        if (!parts.TryGetValue(Byte(p + 1 + i * 2), out var part) || part.H is 0 or > 4 || part.V is 0 or > 4) return false;
                        int tables = Byte(p + 2 + i * 2);
                        if (_codes[tables >> 4 & 3] is null || _codes[4 | tables & 3] is null) return false;
                        for (int k = 0; k < (count == 1 ? 1 : part.H * part.V); k++) _blocks.Add((tables >> 4 & 3, 4 | tables & 3));
                    }
                    int h = count == 1 ? 1 : parts.Values.Max(x => x.H), v = count == 1 ? 1 : parts.Values.Max(x => x.V);
                    _total = (width + 8 * h - 1) / (8 * h) * ((height + 8 * v - 1) / (8 * v));
                    state.At = end;
                    return !_short;
            }
            at = end;
        }
        return false;
    }

    /// <summary>Goes on up to the last whole block of what belongs to the picture by now.</summary>
    public Outcome Go(ref State s, long limit)
    {
        (_limit, _short) = (Math.Min(size, limit), false);
        while (true)
        {
            var before = s;
            bool right = s.Block < _total ? Block(ref s) : Byte(s.At) == 0xFF && Byte(s.At + 1) == 0xD9;
            if (_short) { s = before; return Outcome.Reached; }
            if (!right) return Outcome.Wrong;
            if (before.Block == _total) { s.At += 2; return Outcome.Finished; }
        }
    }

    private bool Block(ref State s)
    {
        if (_interval > 0 && s.Block > 0 && s.Block % _interval == 0)
        {
            if (Byte(s.At) != 0xFF || Byte(s.At + 1) != 0xD0 + s.Marker) return false;
            (s.At, s.Bits, s.Count, s.Padding, s.Marker) = (s.At + 2, 0, 0, 0, s.Marker + 1 & 7);
        }
        foreach (var (dc, ac) in _blocks)
        {
            if (!Code(ref s, _codes[dc]!, out int bits) || bits > 11) return false;
            Skip(ref s, bits);
            for (int k = 1; k < 64; k++)
            {
                if (!Code(ref s, _codes[ac]!, out int code)) return false;
                int zeros = code >> 4, length = code & 15;
                if (length == 0) { if (zeros == 0) break; if (zeros != 15) return false; k += 15; if (k > 63) return false; continue; }
                k += zeros;
                if (k > 63 || length > 10) return false;
                Skip(ref s, length);
            }
        }
        s.Block++;
        return s.Count >= s.Padding; // it may not have used what is not there
    }

    private void Fill(ref State s)
    {
        while (s.Count <= 16)
        {
            int b = s.Padding > 0 ? 0 : Byte(s.At);
            if (s.Padding > 0 || b == 0xFF && Byte(s.At + 1) != 0) { s.Bits = s.Bits << 8 | 0xFF; s.Padding += 8; }
            else { s.Bits = s.Bits << 8 | (uint)b; s.At += b == 0xFF ? 2 : 1; }
            s.Count += 8;
        }
    }
    private bool Code(ref State s, ushort[] table, out int value)
    {
        Fill(ref s);
        int found = table[s.Bits >> s.Count - 16 & 0xFFFF];
        value = found & 255;
        s.Count -= found >> 8;
        return found != 0;
    }
    private void Skip(ref State s, int bits) { if (bits == 0) return; Fill(ref s); s.Count -= bits; }
}
