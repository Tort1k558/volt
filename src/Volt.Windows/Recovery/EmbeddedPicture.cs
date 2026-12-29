namespace Volt.Windows.Recovery;

/// <summary>
/// Raw files of cameras hold a finished JPEG for the screen of the camera, and Photoshop puts a small one into its files. It
/// can be shown when Windows has no codec. It says nothing about the picture itself: it lies in front and stays intact when the rest is overwritten.
/// </summary>
public static class EmbeddedPicture
{
    private const int Wide = 640;

    public static bool Expected(string extension) => extension is "cr2" or "cr3" or "nef" or "nrw" or "arw" or "sr2" or "dng" or "raf" or "orf" or "rw2" or "pef" or "srw" or "psd" or "psb";

    /// <summary>The smallest picture that is large enough to be looked at, otherwise the largest; null when there is none.</summary>
    public static ReadOnlyMemory<byte>? Find(ReadOnlyMemory<byte> file)
    {
        var d = file.Span;
        (int At, int Width)? best = null;
        for (int at = 0; ;)
        {
            int next = d[at..].IndexOf((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]);
            if (next < 0) break;
            at += next;
            if (Width(d[at..]) is { } width && (best is not { } b || (b.Width < Wide ? width > b.Width : width >= Wide && width < b.Width))) best = (at, width);
            at += 3;
        }
        if (best is not { } found) return null; // not "? :", which would turn null into an empty picture
        return file[found.At..];
    }

    /// <summary>
    /// How the camera was held, 1 to 8 as in every photo; 0 when the file does not tell. The picture inside often has no note of its
    /// own, because the raw file around it has one: in its first table, which newer Canon cameras keep in a box called CMT1.
    /// </summary>
    public static int Held(ReadOnlySpan<byte> file)
    {
        var d = file;
        if (!Table(d))
        {
            int box = d[..Math.Min(d.Length, 1 << 16)].IndexOf("CMT1"u8);
            if (box < 0 || !Table(d = d[(box + 4)..])) return 0;
        }
        bool little = d[0] == 'I';
        int Two(ReadOnlySpan<byte> s) => little ? s[0] | s[1] << 8 : s[0] << 8 | s[1];
        uint first = little ? BitConverter.ToUInt32(d[4..8]) : System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(d[4..8]);
        if (first > d.Length - 2) return 0;
        int count = Two(d[(int)first..]);
        for (int i = 0; i < count; i++)
        {
            long at = first + 2L + i * 12L;
            if (at + 12 > d.Length) return 0;
            var entry = d.Slice((int)at, 12);
            if (Two(entry) == 274) return Two(entry[2..]) == 3 && Two(entry[8..]) is >= 1 and <= 8 and var held ? held : 0;
        }
        return 0;

        // "II*" and "MM*" as in TIFF; Olympus and Panasonic have a mark of their own and the same table behind it.
        static bool Table(ReadOnlySpan<byte> d) => d.Length > 16 && (d[..2].SequenceEqual("II"u8) && (d[2] is (byte)'*' or (byte)'U' && d[3] == 0 || d[2] == 'R' && d[3] is (byte)'O' or (byte)'S')
            || d[..2].SequenceEqual("MM"u8) && (d[2] == 0 && d[3] == '*' || d[2] == 'O' && d[3] == 'R'));
    }

    /// <summary>Width of the JPEG that begins here. Null when it is none, or one of the lossless kind that holds raw data.</summary>
    private static int? Width(ReadOnlySpan<byte> d)
    {
        for (int at = 2; at + 9 < d.Length;)
        {
            if (d[at] != 0xFF) return null;
            byte marker = d[at + 1];
            if (marker == 0xFF) { at++; continue; }
            if (marker is 0xC0 or 0xC1 or 0xC2) return d[at + 4] == 8 && (d[at + 7] << 8 | d[at + 8]) is > 0 and var width ? width : null;
            if (marker is < 0xC0 or 0xC3 or 0xD8 or 0xD9 or 0xDA) return null;
            int length = d[at + 2] << 8 | d[at + 3];
            if (length < 2) return null;
            at += 2 + length;
        }
        return null;
    }
}
