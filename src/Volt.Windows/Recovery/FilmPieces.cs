using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Volt.Windows.Recovery;

/// <summary>
/// Puts an MP4 or MOV film together whose pieces lie apart. Action and dash cameras write two films at the same time, so their
/// pieces alternate, and FAT forgets the pieces when a file is deleted. The film itself knows better: its index (moov) says where
/// every picture begins and how long it is. Where no picture begins at the expected place, the film goes on somewhere further.
/// </summary>
/// <param name="read">Reads from the free cluster with this number in the list, beginning at an offset inside it.</param>
/// <param name="free">How many free clusters there are, counted from the first one of the film; they are in the order of the drive.</param>
/// <param name="begins">Whether another file begins in the free cluster with this number.</param>
/// <param name="candidate">The next cluster, from this one on, that may hold the index at this offset, or -1; null = look into every one.</param>
/// <param name="tired">Whether it has taken too long already.</param>
internal sealed class FilmPieces(FilmPieces.Reader read, int free, int cluster, Func<int, bool> begins, Func<int, int, int>? candidate = null, Func<bool>? tired = null)
{
    /// <param name="ahead">The clusters behind it are wanted next.</param>
    public delegate void Reader(int number, int offset, Span<byte> to, bool ahead);
    private const int MostIndex = 64 << 20;
    private readonly record struct Sample(long At, int Size, bool Hevc, bool Mpeg4);

    public long Size { get; private set; }

    /// <summary>Of a film whose free clusters lie at these places of a drive.</summary>
    public static FilmPieces On(IBlockSource source, List<long> places, int cluster, Func<int, bool> begins, FilmSearch? search = null)
    {
        var ahead = new byte[Math.Max(256 << 10, cluster)];
        long at = -1;
        return new((n, offset, to, more) =>
        {
            long place = places[n] + offset;
            if (!more) { source.Read(place, to); return; }
            if (at < 0 || place < at || place + to.Length > at + ahead.Length) source.Read(at = places[n], ahead);
            if (place + to.Length <= at + ahead.Length) ahead.AsSpan((int)(place - at), to.Length).CopyTo(to); else source.Read(place, to);
        }, places.Count, cluster, begins, search is null ? null : (from, inside) => search.Next(places, from, inside), search is null ? null : () => search.Tired);
    }

    /// <summary>How long the part with the pictures is, as the film tells at its beginning; 0 when it does not.</summary>
    public long Pictures() => Beginning(long.MaxValue) ?? 0;

    public static bool Has(string extension) => extension is "mp4" or "mov" or "m4v" or "lrv" or "3gp" or "insv" or "360";

    /// <returns>The numbers of the clusters in the order of the film; one after the other when the index is where it is expected then; null when it cannot be told.</returns>
    /// <param name="size">Length of the film; 0 = not known, then it is taken from the index and noted in <see cref="Size"/>.</param>
    public int[]? Find(long size, CancellationToken token)
    {
        Size = size;
        if (free < 2 || Beginning(size > 0 ? size : long.MaxValue) is not { } index || index / cluster >= free) return null;
        long most = size > 0 ? size - index : MostIndex;
        int first = (int)(index / cluster), inside = (int)(index % cluster);
        if (inside > cluster - 8) return null; // the name of the index itself is cut in two
        int place = IsIndex(first, inside, most) ? first : -1;
        for (int n = first + 1; place < 0; n++)
        {
            if (candidate is not null) n = candidate(n, inside);
            if (n < 0 || n >= free) break;
            if ((n & 255) == 0) token.ThrowIfCancellationRequested();
            if (IsIndex(n, inside, most)) place = n;
        }
        if (place < 0) return null;
        if (size <= 0)
        {
            Span<byte> d = stackalloc byte[4];
            read(place, inside, d, true);
            Size = size = index + BinaryPrimitives.ReadUInt32BigEndian(d);
        }
        int count = (int)((size + cluster - 1) / cluster);
        if (count < 2 || place + count - first > free) return null;
        if (place == first) return [.. Enumerable.Range(0, count)];
        var moov = new byte[(int)Math.Min(MostIndex, size - index)];
        for (int done = 0, n = place, at = inside; done < moov.Length; n++, at = 0)
        {
            int part = Math.Min(cluster - at, moov.Length - done);
            read(n, at, moov.AsSpan(done, part), true);
            done += part;
        }
        var samples = Samples(moov, index);
        if (samples.Count < 4) return null;

        var result = new int[count];
        int shift = 0, sure = 0, last = place - first, missed = 0, jump = 32;
        for (int i = 0; i < samples.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            int at = (int)(samples[i].At / cluster);
            if (Fits(samples[i], shift)) { for (int k = sure; k <= at; k++) result[k] = k + shift; sure = Math.Max(sure, at + 1); continue; }
            int next = -1, alone = -1;
            for (int s = shift + 1; s <= last && next < 0; s++)
            {
                if ((s & 255) == 0 && tired?.Invoke() == true) return null;
                if (!Fits(samples[i], s, ahead: true)) continue;
                if (i + 1 >= samples.Count || Fits(samples[i + 1], s)) next = s;
                // The last picture of a piece has no neighbour there. By chance hardly anything looks like a picture, so one that is
                // about as far away as the piece before was is taken alone; small pieces consist of little else.
                else if (alone < 0 && s - shift <= jump * 2) alone = s;
            }
            if (alone > 0 && (next < 0 || alone < next)) next = alone;
            if (next < 0) { if (++missed > 2 + samples.Count / 20) return null; continue; }
            int cut = Cut(sure, at, shift);
            for (int k = sure; k <= at; k++) result[k] = k + (k < cut ? shift : next);
            (sure, shift, jump) = (at + 1, next, Math.Max(32, next - shift));
        }
        if (sure <= first)
        {
            int cut = shift == last ? first : Cut(sure, first, shift);
            for (int k = sure; k < first; k++) result[k] = k + (k < cut ? shift : last);
            sure = first;
        }
        for (int k = sure; k < count; k++) result[k] = k + last;
        return result;
    }

    /// <summary>
    /// The cut lies somewhere between two pictures. It is certain where another file begins; otherwise programs write in blocks
    /// of a power of two, so the roundest place is the likeliest. A wrong choice spoils one picture.
    /// </summary>
    private int Cut(int from, int to, int shift)
    {
        for (int k = from; k <= to; k++) if (k + shift < free && begins(k + shift)) return k;
        int best = to;
        for (int k = from; k <= to; k++) if (k > 0 && BitOperations.TrailingZeroCount(k) >= BitOperations.TrailingZeroCount(best)) best = k;
        return best;
    }

    /// <summary>Where the index has to be: behind the block with the pictures. Null when the film is built in another way.</summary>
    private long? Beginning(long size)
    {
        Span<byte> d = stackalloc byte[16];
        long at = 0;
        for (int i = 0; i < 12 && at + 16 <= cluster; i++)
        {
            read(0, (int)at, d, false);
            long length = BinaryPrimitives.ReadUInt32BigEndian(d);
            if (length == 1) length = BinaryPrimitives.ReadInt64BigEndian(d[8..]);
            if (length < 8 || i == 0 && !d.Slice(4, 4).SequenceEqual("ftyp"u8)) return null;
            at += length;
            if (d.Slice(4, 4).SequenceEqual("mdat"u8)) return at > 0 && at < size - 8 ? at : null;
        }
        return null;
    }

    private bool IsIndex(int number, int inside, long most)
    {
        if (number >= free) return false;
        Span<byte> d = stackalloc byte[8];
        read(number, inside, d, true);
        return d[4..].SequenceEqual("moov"u8) && BinaryPrimitives.ReadUInt32BigEndian(d) is >= 100 and var length && length <= most;
    }

    private bool Fits(Sample s, int shift, bool ahead = false)
    {
        int number = (int)(s.At / cluster) + shift;
        if (number >= free) return false;
        Span<byte> d = stackalloc byte[6];
        read(number, (int)(s.At % cluster), d, ahead);
        if (s.Mpeg4) return d[0] == 0 && d[1] == 0 && d[2] == 1 && d[3] is 0xB0 or 0xB3 or 0xB6;
        // Every part of a picture begins with its length; it cannot be longer than the picture.
        uint length = BinaryPrimitives.ReadUInt32BigEndian(d);
        if (length < 2 || length > s.Size - 4 || (d[4] & 0x80) != 0) return false;
        return s.Hevc ? (d[4] >> 1 & 63) <= 40 && (d[5] & 7) != 0 : (d[4] & 31) is >= 1 and <= 21;
    }

    // ---- the index ----
    private List<Sample> Samples(byte[] moov, long end)
    {
        var all = new List<Sample>();
        try
        {
            foreach (var trak in Boxes(moov, 8, moov.Length, "trak"))
            {
                if (One(moov, trak, "mdia") is not { } mdia || One(moov, mdia, "minf") is not { } minf || One(moov, minf, "stbl") is not { } stbl) continue;
                if (One(moov, stbl, "stsd") is not { } kinds || One(moov, stbl, "stsz") is not { } sizes || One(moov, stbl, "stsc") is not { } map) continue;
                bool wide = One(moov, stbl, "co64") is not null;
                if (One(moov, stbl, wide ? "co64" : "stco") is not { } chunks) continue;
                string kind = Encoding.ASCII.GetString(moov, kinds.From + 12, 4);
                bool hevc = kind is "hvc1" or "hev1", mpeg4 = kind == "mp4v";
                if (!hevc && !mpeg4 && kind is not ("avc1" or "avc3")) continue;
                int same = U(moov, sizes.From + 4), n = U(moov, sizes.From + 8), chunkCount = U(moov, chunks.From + 4), rows = U(moov, map.From + 4);
                if (n is <= 0 or > 20_000_000 || chunkCount <= 0 || rows <= 0) continue;
                int sample = 0, row = 0;
                for (int c = 0; c < chunkCount && sample < n; c++)
                {
                    while (row + 1 < rows && U(moov, map.From + 8 + (row + 1) * 12) <= c + 1) row++;
                    long at = wide ? BinaryPrimitives.ReadInt64BigEndian(moov.AsSpan(chunks.From + 8 + c * 8)) : (uint)U(moov, chunks.From + 8 + c * 4);
                    int here = U(moov, map.From + 8 + row * 12 + 4);
                    for (int k = 0; k < here && sample < n; k++, sample++)
                    {
                        int size = same > 0 ? same : U(moov, sizes.From + 12 + sample * 4);
                        if (size < 0) return [];
                        if (size > 8 && at > 0 && at + size <= end && at % cluster <= cluster - 6) all.Add(new(at, size, hevc, mpeg4));
                        at += size;
                    }
                }
            }
        }
        catch (ArgumentOutOfRangeException) { return []; } // the index is damaged itself
        catch (IndexOutOfRangeException) { return []; }
        return all.OrderBy(s => s.At).ToList();
    }

    private static int U(byte[] d, int at) => BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(at));
    private static (int From, int To)? One(byte[] d, (int From, int To) inside, string name) { foreach (var b in Boxes(d, inside.From, inside.To, name)) return b; return null; }
    private static IEnumerable<(int From, int To)> Boxes(byte[] d, int from, int to, string name)
    {
        while (from + 8 <= to)
        {
            int size = U(d, from);
            if (size < 8 || size > to - from) yield break;
            if (Encoding.ASCII.GetString(d, from + 4, 4) == name) yield return (from + 8, from + size);
            from += size;
        }
    }
}
