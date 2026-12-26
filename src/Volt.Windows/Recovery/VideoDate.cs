using System.Buffers.Binary;

namespace Volt.Windows.Recovery;

/// <summary>
/// When a film was taken, as phones and cameras write it into MP4 and MOV files. The block with the date may stand at the
/// beginning or at the very end, so the way goes from block to block; the pictures in between are not read.
/// </summary>
internal static class VideoDate
{
    private static readonly DateTime Beginning = new(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static bool Has(string extension) => extension is "mp4" or "mov" or "m4v" or "3gp" or "cr3" or "lrv" or "lrf" or "insv" or "360";

    /// <returns>UTC, as the format demands. Some cameras write their local time instead, which cannot be told from it: the day may then be the neighbouring one.</returns>
    public static DateTime? Read(Stream film, DateTime nowUtc)
    {
        if (Block(film, 0, film.Length, "moov"u8) is not { } moov || Block(film, moov.From, moov.To, "mvhd"u8) is not { } head || head.To - head.From < 20) return null;
        Span<byte> d = stackalloc byte[12];
        film.Position = head.From;
        film.ReadExactly(d);
        // Behind version and flags: 32 bits, or 64 in version 1.
        ulong seconds = d[0] == 1 ? BinaryPrimitives.ReadUInt64BigEndian(d[4..]) : BinaryPrimitives.ReadUInt32BigEndian(d[4..]);
        if (seconds is 0 or > 10_000_000_000) return null; // "not known"
        var taken = Beginning.AddSeconds(seconds);
        // Programs without a clock count from 1970 or write their own beginning.
        return taken.Year >= 1990 && taken <= nowUtc.AddDays(1) ? taken : null;
    }

    private static (long From, long To)? Block(Stream film, long from, long to, ReadOnlySpan<byte> name)
    {
        Span<byte> d = stackalloc byte[16];
        for (int i = 0; i < 1000 && from + 8 <= to; i++)
        {
            film.Position = from;
            int n = film.ReadAtLeast(d[..(int)Math.Min(16, to - from)], 8, throwOnEndOfStream: false);
            if (n < 8) return null;
            long size = BinaryPrimitives.ReadUInt32BigEndian(d), header = 8;
            if (size == 1) { if (n < 16) return null; size = BinaryPrimitives.ReadInt64BigEndian(d[8..]); header = 16; }
            else if (size == 0) size = to - from; // the last one reaches to the end
            if (size < header || size > to - from) return null;
            if (d.Slice(4, 4).SequenceEqual(name)) return (from + header, from + size);
            from += size;
        }
        return null;
    }
}
