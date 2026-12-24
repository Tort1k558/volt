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
