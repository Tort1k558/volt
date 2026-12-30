using System.Buffers.Binary;

namespace Volt.Windows.Recovery;

/// <summary>Documents, archives and sound: where does a file of this kind end? All of them give the end that the file itself names.</summary>
public static partial class FileCheck
{
    private static readonly byte[] Asf = [0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11, 0xA6, 0xD9, 0x00, 0xAA, 0x00, 0x62, 0xCE, 0x6C];

    /// <summary>
    /// A document of today's Office with a password is kept in the old container. Which program it belongs to is encrypted as well, so
    /// it gets the most frequent extension, and the page says that it may be another one.
    /// </summary>
    internal const string Locked = "docx";

    /// <summary>
    /// Office until 2003, Outlook messages, installers: a small file system in a file. The last sector in use is its end. The
    /// names of the streams tell which program wrote it.
    /// </summary>
    private static (long End, string Kind)? Ole2(Reader r)
    {
        int shift = r[30] | r[31] << 8;
        if (shift is not (9 or 12)) return null;
        long size = 1L << shift, tables = r.UInt(44);
        if (tables is 0 or > 100_000) return null;
        long At(long sector) => (sector + 1) * size;
        // The places of the allocation tables: 109 in the header, more in a chain of their own.
        var places = new List<long>();
        for (int i = 0; i < 109 && places.Count < tables; i++) places.Add(r.UInt(76 + 4 * i));
        for (long next = r.UInt(68), n = 0; places.Count < tables && next < 0xFFFFFFFA && n < 2000; n++)
        {
            for (long k = 0; k < size / 4 - 1 && places.Count < tables; k++) places.Add(r.UInt(At(next) + 4 * k));
            next = r.UInt(At(next) + size - 4);
        }
        if (places.Count < tables || places.Any(p => p >= 0xFFFFFFFA)) return null;
        long last = -1;
        // Unused entries are marked; some programs leave zeros instead.
        for (int t = places.Count - 1; t >= 0 && last < 0; t--)
            for (long k = size / 4 - 1; k >= 0; k--) if (r.UInt(At(places[t]) + 4 * k) is not (0xFFFFFFFF or 0)) { last = t * (size / 4) + k; break; }
        if (last < 0) return null;
        // Some programs mark unused entries like the last sector of a stream. A long row of them at the end is no content.
        long Entry(long k) => r.UInt(At(places[(int)(k / (size / 4))]) + 4 * (k % (size / 4)));
        long row = last;
        while (row > 0 && Entry(row) == 0xFFFFFFFE) row--;
        if (last - row > 16) last = row + 1;

        string kind = "ole";
        long folder = r.UInt(48);
        for (int n = 0; n < 64 && folder < 0xFFFFFFFA && kind == "ole"; n++)
        {
            for (long e = At(folder); e < At(folder) + size && kind == "ole"; e += 128)
            {
                int length = r[e + 64] | r[e + 65] << 8;
                if (length is < 4 or > 64) continue;
                string name = string.Concat(Enumerable.Range(0, length / 2 - 1).Select(i => (char)(r[e + 2 * i] | r[e + 2 * i + 1] << 8)));
                // Office does not mind in which case the names are written, and some programs write them in another.
                kind = name.ToUpperInvariant() switch
                {
                    "WORDDOCUMENT" => "doc", "WORKBOOK" or "BOOK" => "xls", "POWERPOINT DOCUMENT" => "ppt", "VISIODOCUMENT" => "vsd", "__PROPERTIES_VERSION1.0" => "msg",
                    "ENCRYPTEDPACKAGE" => Locked,
                    "ROOT ENTRY" when r.UInt(e + 80) == 0x000C1084 => "msi", _ => kind,
                };
            }
            long place = folder / (size / 4);
            folder = place < places.Count ? r.UInt(At(places[(int)place]) + 4 * (folder % (size / 4))) : 0xFFFFFFFE;
        }
        return (At(last) + size, kind);
    }

    private static long? Rar(Reader r)
    {
        if (r[6] == 1) return Rar5(r);
        long at = 7;
        for (int n = 0; n < 1_000_000; n++)
        {
            int kind = r[at + 2], flags = r[at + 3] | r[at + 4] << 8, head = r[at + 5] | r[at + 6] << 8;
            if (n == 0 && kind != 0x73) return null; // an archive begins with its own header
            const int namesLocked = 0x80;
            if (n == 0 && (flags & namesLocked) != 0) return LockedEnd(r, at + head);
            if (kind is < 0x72 or > 0x7B || head < 7) return n > 1 ? at : null; // very old archives have no end mark
            long data = (flags & 0x8000) != 0 ? r.UInt(at + 7) : 0;
            if (kind == 0x74 && (flags & 0x100) != 0) data += (long)r.UInt(at + 32) << 32;
            at += head + data;
            if (kind == 0x7B) return at;
            if (at == r.Length) return at;
            if (at > r.Length) return at;
        }
        return null;
    }

    /// <summary>
    /// An archive whose names are encrypted hides its length as well. But everything in it looks like noise, so it goes on until something
    /// else is seen: zeros, text, or the beginning of another file. What is taken too much lies behind the end mark, where RAR does not look.
    /// </summary>
    private static long? LockedEnd(Reader r, long from)
    {
        const int sector = 512, cluster = 4096;
        const int noisy = 170; // 512 bytes of noise hold about 221 different values
        const long fewest = 64;
        var d = new byte[sector];
        for (long at = (from + sector - 1) / sector * sector; ; at += sector)
        {
            int n = (int)Math.Min(sector, r.Length - at);
            if (n <= 0) return r.Length;
            for (int i = 0; i < n; i++) d[i] = r[at + i];
            var s = d.AsSpan(0, n);
            // Only beginnings that hardly ever come about by chance.
            if (at % cluster == 0 && Detect(s) is { } other && other is not ("exe" or "mp3" or "bmp" or "ts")) return at - from >= fewest ? at : null;
            if (n < sector) return r.Length;
            var seen = new HashSet<byte>();
            foreach (byte b in s) seen.Add(b);
            if (seen.Count >= noisy) continue;
            // The rest of the last sector is filled up with zeros. A few of them more do no harm.
            int last = s.LastIndexOfAnyExcept((byte)0) + 1;
            long end = last < sector - 16 ? at + last : at;
            while (end > from && r[end - 1] == 0) end--;
            return end - from >= fewest ? Math.Min(end + 16, r.Length) : null;
        }
    }

    private static long? Rar5(Reader r)
    {
        long at = 8;
        long Number(ref long p) { long v = 0; for (int s = 0; s < 63; s += 7) { byte b = r[p++]; v |= (long)(b & 0x7F) << s; if ((b & 0x80) == 0) break; } return v; }
        for (int n = 0; n < 1_000_000; n++)
        {
            long p = at + 4, head = Number(ref p), begin = p, kind = Number(ref p), flags = Number(ref p);
            if (head is < 2 or > 2 << 20 || kind is < 1 or > 5) return null;
            if (n == 0 && kind == 4 && head < 256) return LockedEnd(r, begin + head);
            if (n == 0 && kind != 1) return null; // no archive at all
            if (kind == 4) return LockedEnd(r, begin + head);
            if ((flags & 1) != 0) Number(ref p);
            long data = (flags & 2) != 0 ? Number(ref p) : 0;
            at = begin + head + data;
            if (kind == 5 || at >= r.Length) return at;
        }
        return null;
    }

    private static long? Rtf(Reader r)
    {
        if (r.Text(0, 5) != "{\\rtf") return null;
        int depth = 0;
        for (long at = 0; at < 256L << 20; at++)
        {
            byte c = r[at];
            if (c == '\\')
            {
                at++;
                if (r[at] != 'b' || r[at + 1] != 'i' || r[at + 2] != 'n' || !char.IsAsciiDigit((char)r[at + 3])) continue;
                long skip = 0;
                for (at += 3; char.IsAsciiDigit((char)r[at]) && skip < 1 << 28; at++) skip = skip * 10 + r[at] - '0';
                at += skip; // raw data in which braces mean nothing
            }
            else if (c == '{') depth++;
            else if (c == '}' && --depth == 0) { at++; while (at < r.Length && r[at] is (byte)'\r' or (byte)'\n') at++; return at; }
            else if (c == 0) return null; // never in such a text: it was overwritten here
        }
        return null;
    }

    private static long? Photoshop(Reader r)
    {
        bool large = r[5] == 2;
        int channels = r.Big16(12), depth = r.Big16(22);
        long height = r.Big(14), width = r.Big(18), at = 26;
        if (channels is 0 or > 56 || height is 0 or > 300_000 || width is 0 or > 300_000 || depth is not (1 or 8 or 16 or 32)) return null;
        at += 4 + r.Big(at);
        at += 4 + r.Big(at);
        at += large ? 8 + ((long)r.Big(at) << 32 | r.Big(at + 4)) : 4 + r.Big(at);
        int packing = r.Big16(at);
        at += 2;
        if (packing == 0) return at + height * ((width * depth + 7) / 8) * channels;
        if (packing != 1) return null;
        long rows = height * channels, all = 0;
        for (long i = 0; i < rows; i++) all += large ? r.Big(at + 4 * i) : r.Big16(at + 2 * i);
        return at + rows * (large ? 4 : 2) + all;
    }

    /// <summary>Windows Media: the description names the length of the whole file.</summary>
    private static long? Windowsmedia(Reader r)
    {
        long end = r.Long(16);
        for (long at = 30, n = r.UInt(24); n > 0 && at < end; n--)
        {
            if (r.UInt(at) == 0x8CABDCA1) return r.Long(at + 40) is > 0 and var size ? size : null;
            at += Math.Max(24, r.Long(at + 16));
        }
        return null;
    }

    private static bool HasPictures(Reader r)
    {
        long end = r.Long(16);
        for (long at = 30, n = r.UInt(24); n > 0 && at < end; n--)
        {
            if (r.UInt(at) == 0xB7DC0791 && r.UInt(at + 24) == 0xBC19EFC0) return true; // description of a stream, kind: video
            at += Math.Max(24, r.Long(at + 16));
        }
        return false;
    }

    /// <summary>MPEG of DVDs and older camcorders: one packet after the other, each with its length.</summary>
    private static long? Program(Reader r)
    {
        long at = 0;
        int packets = 0;
        try
        {
            while (r[at] == 0 && r[at + 1] == 0 && r[at + 2] == 1)
            {
                byte kind = r[at + 3];
                if (kind == 0xB9) { at += 4; packets++; if (at < r.Length && r[at] == 0) break; continue; }
                if (kind < 0xBA) break;
                long next = at + (kind == 0xBA ? (r[at + 4] & 0xC0) == 0x40 ? 14 + (r[at + 13] & 7) : 12 : 6 + r.Big16(at + 4));
                if (next > r.Length) break;
                at = next;
                packets++;
            }
        }
        catch (EndOfStreamException) { }
        return packets >= 50 ? at : null;
    }

    private static readonly int[] Rates1 = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320], Rates2 = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];

    /// <summary>Length of the MP3 frame that begins here, 0 when none does. Kind stays the same within a file.</summary>
    private static (int Length, int Kind) Frame(byte first, byte a, byte b)
    {
        int version = a >> 3 & 3, rate = b >> 4, frequency = b >> 2 & 3;
        if (first != 0xFF || (a & 0xE6) != 0xE2 || version == 1 || rate is 0 or 15 || frequency == 3) return (0, 0);
        int hz = new[] { 44100, 48000, 32000 }[frequency] >> (version == 3 ? 0 : version == 2 ? 1 : 2);
        return ((version == 3 ? 144 : 72) * (version == 3 ? Rates1 : Rates2)[rate] * 1000 / hz + (b >> 1 & 1), (a & 0xFE) << 8 | frequency);
    }

    /// <summary>
    /// Two bytes are little to go by: on a large drive they would turn up by chance a hundred thousand times. With enough of the
    /// file at hand a second frame must follow where the first one ends.
    /// </summary>
    private static bool Sound(ReadOnlySpan<byte> h)
    {
        var (length, kind) = Frame(h[0], h[1], h[2]);
        return length > 0 && (h.Length < 512 || length + 2 < h.Length && Frame(h[length], h[length + 1], h[length + 2]) is { Length: > 0 } next && next.Kind == kind);
    }

    private static long? Mp3(Reader r)
    {
        long at = 0;
        if (r[0] == 'I') at = 10 + ((r[6] & 0x7FL) << 21 | (r[7] & 0x7FL) << 14 | (r[8] & 0x7FL) << 7 | r[9] & 0x7FL) + ((r[5] & 0x10) != 0 ? 10 : 0);
        for (int gap = 0; gap < 4096 && at < r.Length && r[at] == 0; gap++) at++; // some programs leave room behind the description
        int frames = 0, kind = -1;
        try
        {
            while (true)
            {
                var (length, same) = Frame(r[at], r[at + 1], r[at + 2]);
                if (length == 0 || kind >= 0 && kind != same) break;
                kind = same;
                if (at + length > r.Length) break;
                at += length;
                frames++;
            }
        }
        catch (EndOfStreamException) { }
        if (frames < 20) return null;
        try { while (Label(r, at) is { } next) at = next; } catch (EndOfStreamException) { }
        return Math.Min(at, r.Length);
    }

    /// <summary>What music programs write behind the sound: cover, loudness and lyrics. Null when nothing of the kind begins here.</summary>
    private static long? Label(Reader r, long at)
    {
        const int largest = 16 << 20;
        if (r.Text(at, 3) == "TAG") return at + 128;
        if (r.Text(at, 8) == "APETAGEX") return r.UInt(at + 12) is >= 32 and < largest and var size && at + 32 + size <= r.Length ? at + 32 + size : null;
        if (r.Text(at, 11) == "LYRICSBEGIN") return r.Find("LYRICS200"u8, at, Math.Min(r.Length, at + (1 << 20))) is >= 0 and var end ? end + 9 : null;
        return null;
    }

    private static readonly uint[] OggTable = [.. Enumerable.Range(0, 256).Select(i => { uint c = (uint)i << 24; for (int k = 0; k < 8; k++) c = (c & 0x80000000) != 0 ? c << 1 ^ 0x04C11DB7 : c << 1; return c; })];

    /// <summary>Ogg and Opus, also voice messages: pages with a checksum each.</summary>
    private static long? Ogg(Reader r)
    {
        long at = 0, end = 0;
        try
        {
            while (r.Text(at, 4) == "OggS" && r[at + 4] == 0)
            {
                int parts = r[at + 26];
                long length = 27 + parts;
                for (int i = 0; i < parts; i++) length += r[at + 27 + i];
                uint sum = 0;
                for (long i = 0; i < length; i++) sum = sum << 8 ^ OggTable[(byte)(sum >> 24) ^ (i is >= 22 and < 26 ? (byte)0 : r[at + i])];
                if (sum != r.UInt(at + 22)) break;
                end = at += length;
            }
        }
        catch (EndOfStreamException) { }
        return end > 0 ? end : null;
    }

    private static readonly ushort[] FlacTable = [.. Enumerable.Range(0, 256).Select(i => { int c = i << 8; for (int k = 0; k < 8; k++) c = (c & 0x8000) != 0 ? c << 1 ^ 0x8005 : c << 1; return (ushort)c; })];

    /// <summary>
    /// FLAC does not say how long it is, but every piece of sound carries its number, how much it holds and a checksum. So the file is
    /// followed from piece to piece, and what is reached at the end is whole.
    /// </summary>
    private static long? Flac(Reader r)
    {
        long at = 4, total = 0;
        int depth = 0;
        for (bool last = false; !last;)
        {
            last = (r[at] & 0x80) != 0;
            int type = r[at] & 0x7F, length = r[at + 1] << 16 | r[at + 2] << 8 | r[at + 3];
            if (type == 127) return null;
            if (type == 0)
            {
                if (length < 34) return null;
                depth = ((r[at + 16] & 1) << 4 | r[at + 17] >> 4) + 1;
                total = (long)(r[at + 17] & 0x0F) << 32 | r.Big(at + 18);
            }
            at += 4 + length;
        }
        if (depth == 0 || FlacPiece(r, at) is not { } piece) return null;
        for (long done = 0; ;)
        {
            // Where the next piece begins is quickly seen: the sum over a piece with its own checksum is zero, and the next one bears the next number.
            const int farthest = 2 << 20;
            long next = -1, stop = total == 0 || done + piece.Samples < total ? Math.Min(r.Length - 1, at + farthest) : 0;
            int sum = 0;
            for (long p = at; p < stop && next < 0; p++)
            {
                sum = (ushort)(sum << 8) ^ FlacTable[sum >> 8 ^ r[p]];
                if (sum == 0 && p > at + piece.Header && Follows(p + 1) is not null) next = p + 1;
            }
            // The last piece has nothing behind it to be known by, so it is gone through as for playing.
            if (next < 0)
            {
                if (FlacEnd(r, at, piece, depth) is not { } end) return null;
                if (Follows(end) is null)
                {
                    if (total == 0 || done + piece.Samples >= total) return end;
                    // A recording that was broken off promises more than there is, but then nothing follows. Here something else does.
                    long z = end;
                    while (z < r.Length && z < end + farthest && r[z] == 0) z++;
                    return z == r.Length ? end : null;
                }
                next = end;
            }
            done += piece.Samples;
            (at, piece) = (next, Follows(next)!.Value);
        }

        // Before 2007 pieces of different lengths were counted by sound without saying so.
        (int Header, int Samples, long Number, long Follows, int Channels, int Depth)? Follows(long place) =>
            place + 1 < r.Length && r[place] == 0xFF && FlacPiece(r, place) is { } f && (f.Number == piece.Follows || f.Number == piece.Number + piece.Samples) ? f : null;
    }

    /// <summary>The place behind a piece of sound, found by going through its bits. Null when they make no sense or the checksum is wrong.</summary>
    private static long? FlacEnd(Reader r, long at, (int Header, int Samples, long Number, long Follows, int Channels, int Depth) piece, int depth)
    {
        long bit = (at + piece.Header) * 8;
        int Bits(int count) { int v = 0; for (; count > 0; count--, bit++) v = v << 1 | r[bit >> 3] >> (int)(7 - (bit & 7)) & 1; return v; }
        int Zeros()
        {
            int n = 0;
            while (true)
            {
                int left = 8 - (int)(bit & 7), rest = r[bit >> 3] & (1 << left) - 1;
                if (rest != 0) { int zeros = left - (32 - System.Numerics.BitOperations.LeadingZeroCount((uint)rest)); bit += zeros + 1; return n + zeros; }
                n += left;
                bit += left;
                if (n > 1 << 22) return n;
            }
        }
        if (piece.Depth != 0) depth = piece.Depth;
        int channels = piece.Channels < 8 ? piece.Channels + 1 : 2;
        try
        {
            for (int c = 0; c < channels; c++)
            {
                // One of two channels may hold the difference to the other, which needs a bit more.
                int width = depth + (piece.Channels == 9 && c == 0 || piece.Channels is 8 or 10 && c == 1 ? 1 : 0);
                if (Bits(1) != 0) return null;
                int kind = Bits(6);
                if (Bits(1) != 0) width -= Zeros() + 1;
                if (width < 1) return null;
                if (kind == 0) { bit += width; continue; }
                if (kind == 1) { bit += (long)width * piece.Samples; continue; }
                int order = kind is >= 8 and <= 12 ? kind - 8 : kind >= 32 ? kind - 31 : -1;
                if (order < 0 || order > piece.Samples) return null;
                bit += (long)order * width;
                if (kind >= 32)
                {
                    int precision = Bits(4) + 1;
                    if (precision == 16) return null;
                    bit += 5 + order * precision;
                }
                int method = Bits(2), parts = 1 << Bits(4);
                if (method > 1 || piece.Samples % parts != 0 || piece.Samples / parts < order) return null;
                for (int i = 0; i < parts; i++)
                {
                    int parameter = Bits(4 + method), count = piece.Samples / parts - (i == 0 ? order : 0);
                    if (parameter == (method == 0 ? 15 : 31)) { bit += (long)Bits(5) * count; continue; }
                    for (; count > 0; count--) { Zeros(); bit += parameter; }
                }
            }
            long end = (bit + 7) / 8 + 2;
            int sum = 0;
            for (long p = at; p < end; p++) sum = (ushort)(sum << 8) ^ FlacTable[sum >> 8 ^ r[p]];
            return sum == 0 ? end : null;
        }
        catch (EndOfStreamException) { return null; }
    }

    /// <summary>The header of one piece of sound, which has a checksum of its own.</summary>
    private static (int Header, int Samples, long Number, long Follows, int Channels, int Depth)? FlacPiece(Reader r, long at)
    {
        if (at + 6 > r.Length) return null; // the shortest header
        const int longest = 16;
        if (at + longest <= r.Length) return Header(r, at);
        try { return Header(r, at); }
        catch (EndOfStreamException) { return null; }
    }

    private static (int Header, int Samples, long Number, long Follows, int Channels, int Depth)? Header(Reader r, long at)
    {
        if (r[at] != 0xFF || (r[at + 1] & 0xFE) != 0xF8) return null;
        bool counted = (r[at + 1] & 1) != 0; // by sound and not by pieces
        int size = r[at + 2] >> 4, rate = r[at + 2] & 15, channels = r[at + 3] >> 4, bits = r[at + 3] >> 1 & 7;
        if (size == 0 || rate == 15 || channels > 10 || bits == 3 || (r[at + 3] & 1) != 0) return null;
        long p = at + 4, number = r[p++];
        if (number >= 0x80)
        {
            int length = System.Numerics.BitOperations.LeadingZeroCount((uint)(byte)~number << 24);
            if (length is < 2 or > 7) return null;
            number &= 0x7F >> length;
            for (; length > 1; length--) { if ((r[p] & 0xC0) != 0x80) return null; number = number << 6 | (uint)(r[p++] & 0x3F); }
        }
        int samples = size switch { 1 => 192, <= 5 => 576 << (size - 2), 6 => r[p++] + 1, 7 => (r[p++] << 8 | r[p++]) + 1, _ => 256 << (size - 8) };
        p += rate switch { 12 => 1, 13 or 14 => 2, _ => 0 };
        int sum = 0;
        for (long i = at; i < p; i++) { sum ^= r[i]; for (int k = 0; k < 8; k++) sum = (sum & 0x80) != 0 ? sum << 1 & 0xFF ^ 0x07 : sum << 1; }
        return sum == r[p] ? ((int)(p + 1 - at), samples, number, counted ? number + samples : number + 1, channels, bits switch { 1 => 8, 2 => 12, 4 => 16, 5 => 20, 6 => 24, 7 => 32, _ => 0 }) : null;
    }

    /// <summary>Outlook data file: the header holds the length.</summary>
    private static long? Outlook(Reader r) => (r[10] | r[11] << 8) switch { 14 or 15 => r.UInt(0xA8), >= 23 and < 40 => r.Long(0xB8), _ => null };
}
