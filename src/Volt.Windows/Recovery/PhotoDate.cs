using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Volt.Windows.Recovery;

/// <summary>
/// When a picture was taken, as the camera wrote it into the picture (EXIF). A picture found by its content has neither name nor
/// date otherwise. Anything odd gives no date; a wrong one would be worse.
/// </summary>
internal static class PhotoDate
{
    /// <summary>The block with the date stands at the very beginning and is never larger than this in a JPEG.</summary>
    private const int Beginning = 64 << 10;

    public static bool Has(string extension) => extension is "jpg" or "jpeg" or "tif" or "tiff" or "nef" or "cr2" or "arw" or "dng" or "orf" or "pef" or "srw" or "rw2" or "raf" or "heic" or "heif" or "hif" or "webp" or "png" or "mpo" or "insp" or "gpr";

    /// <returns>Local time of the camera; null when it is not told.</returns>
    public static DateTime? Read(Stream picture, DateTime now)
    {
        var buffer = new byte[(int)Math.Min(Beginning, picture.Length)];
        picture.Position = 0;
        return Find(buffer.AsSpan(0, picture.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false)), now);
    }

    internal static DateTime? Find(ReadOnlySpan<byte> d, DateTime now)
    {
        if (d.Length < 16) return null;
        if (!(d.StartsWith("II"u8) || d.StartsWith("MM"u8)))
        {
            int at = d.IndexOf("Exif\0\0"u8);
            if (at < 0) return null;
            d = d[(at + 6)..];
            if (d.Length < 16 || !(d.StartsWith("II"u8) || d.StartsWith("MM"u8))) return null;
        }
        bool big = d[0] == 'M';
        string changed = "", taken = "", digitized = "";
        long next = Number(d, 4, big);
        for (int depth = 0; depth < 2 && next >= 8; depth++)
        {
            long directory = next;
            next = 0;
            if (directory + 2 > d.Length) break;
            int n = Short(d, (int)directory, big);
            for (int i = 0; i < n && directory + 2 + 12L * (i + 1) <= d.Length; i++)
            {
                int e = (int)directory + 2 + 12 * i, tag = Short(d, e, big), type = Short(d, e + 2, big);
                long count = Number(d, e + 4, big), value = Number(d, e + 8, big);
                if (tag == 0x8769 && depth == 0) next = value;
                if (type != 2 || count is < 19 or > 24 || value + 19 > d.Length) continue;
                string text = Encoding.ASCII.GetString(d.Slice((int)value, 19));
                if (tag == 0x0132) changed = text; else if (tag == 0x9003) taken = text; else if (tag == 0x9004) digitized = text;
            }
        }
        foreach (string text in new[] { taken, digitized, changed })
            if (DateTime.TryParseExact(text, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) && t.Year >= 1985 && t <= now.AddDays(1)) return t;
        return null;
    }

    private static int Short(ReadOnlySpan<byte> d, int at, bool big) => big ? BinaryPrimitives.ReadUInt16BigEndian(d[at..]) : BinaryPrimitives.ReadUInt16LittleEndian(d[at..]);
    private static long Number(ReadOnlySpan<byte> d, int at, bool big) => big ? BinaryPrimitives.ReadUInt32BigEndian(d[at..]) : BinaryPrimitives.ReadUInt32LittleEndian(d[at..]);
}
