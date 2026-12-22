using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Volt.Windows.Recovery;

/// <summary>
/// Knows how common files begin and, for some, how they are built up to their end. Used to tell whether a lost file is
/// what its name says, and to find files that no file table knows any more.
/// </summary>
public static class FileCheck
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], SevenZip = [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C], Ole = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    /// <summary>Format of the content by its first bytes, or null.</summary>
    public static string? Detect(ReadOnlySpan<byte> h)
    {
        if (h.Length < 16) return null;
        if (h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF && h[3] >= 0xC0) return "jpg";
        if (h.StartsWith(Png)) return "png";
        if (h.StartsWith("GIF87a"u8) || h.StartsWith("GIF89a"u8)) return "gif";
        if (h.StartsWith("%PDF-"u8)) return "pdf";
        if (h.StartsWith("PK\u0003\u0004"u8)) return "zip";
        if (h.StartsWith(SevenZip)) return "7z";
        if (h.StartsWith("Rar!\u001A\u0007"u8)) return "rar";
        if (h[4..].StartsWith("ftyp"u8)) return "mp4";
        if (h.StartsWith("RIFF"u8)) return h[8..].StartsWith("WEBP"u8) ? "webp" : h[8..].StartsWith("WAVE"u8) ? "wav" : h[8..].StartsWith("AVI "u8) ? "avi" : null;
        if (h.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3])) return "mkv";
        if (h.StartsWith(Ole)) return "ole";
        if (h.StartsWith("SQLite format 3\0"u8)) return "sqlite";
        if (h.StartsWith("ID3"u8) || h[0] == 0xFF && (h[1] & 0xE6) == 0xE2) return "mp3";
        if (h.StartsWith("fLaC"u8)) return "flac";
        if (h.StartsWith("OggS"u8)) return "ogg";
        if (h[0] == 'M' && h[1] == 'Z') return "exe";
        if (h.StartsWith("BM"u8) && BinaryPrimitives.ReadInt32LittleEndian(h[6..]) == 0) return "bmp";
        return null;
    }

    private static string? Expected(string extension) => extension switch
    {
        "jpg" or "jpeg" or "jfif" => "jpg", "png" => "png", "gif" => "gif", "pdf" => "pdf", "7z" => "7z", "rar" => "rar", "webp" => "webp", "wav" => "wav", "avi" => "avi",
        "zip" or "docx" or "xlsx" or "pptx" or "odt" or "ods" or "odp" or "epub" or "apk" or "jar" => "zip", "mp4" or "m4a" or "m4v" or "mov" or "heic" or "3gp" => "mp4",
        "mkv" or "webm" => "mkv", "doc" or "xls" or "ppt" or "msi" => "ole", "sqlite" => "sqlite", "mp3" => "mp3", "flac" => "flac", "ogg" or "opus" => "ogg", "exe" or "dll" or "sys" => "exe", "bmp" => "bmp",
        _ => null,
    };

    /// <summary>Whether content can be text; null for types that are none.</summary>
    internal static bool? IsText(string extension, ReadOnlySpan<byte> content)
    {
        if (extension is not ("txt" or "md" or "csv" or "log" or "json" or "xml" or "ini" or "srt" or "html" or "htm" or "css" or "js" or "py" or "cs" or "sql" or "bat" or "ps1")) return null;
        if (content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || content.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return true;
        return !content.IsEmpty && !content.ContainsAnyInRange((byte)0, (byte)8) && !content.ContainsAnyInRange((byte)14, (byte)26) && content.IndexOf((byte)127) < 0;
    }

    public static bool Knows(string extension) => Expected(extension) is not null;

    /// <summary>True or false when the type is known, null when nothing can be said.</summary>
    public static bool? HeaderFits(string extension, ReadOnlySpan<byte> head)
    {
        if (Expected(extension) is not { } expected) return null;
        if (head.Length < 16) return null;
        string? found = Detect(head);
        if (found == expected) return true;
        // MP3 files may begin with anything, old MOV files without "ftyp".
        if (expected == "mp3" || extension == "mov" && (head[4..].StartsWith("moov"u8) || head[4..].StartsWith("mdat"u8) || head[4..].StartsWith("wide"u8) || head[4..].StartsWith("free"u8))) return null;
        // A picture with the wrong extension is still a complete picture.
        return found is null ? false : null;
    }

    /// <summary>Reads the whole structure. True = complete to the end, false = broken, null = the type does not allow it.</summary>
    public static bool? Complete(string extension, Stream stream)
    {
        var head = new byte[16];
        stream.Position = 0;
        if (stream.ReadAtLeast(head, 16, throwOnEndOfStream: false) < 16) return null;
        string? format = Detect(head);
        if (HeaderFits(extension, head) == false) return false;
        if (format == "zip" && Expected(extension) == "zip") return ZipIntact(stream);
        if (format is null || !Structured.Contains(format)) return null;
        return Measure(format, stream) is not null;
    }

    private static readonly HashSet<string> Structured = ["jpg", "png", "gif", "webp", "wav", "avi", "mp4", "7z", "mkv", "sqlite", "bmp"];

    private static bool ZipIntact(Stream stream)
    {
        try
        {
            stream.Position = 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var buffer = new byte[1 << 16];
            foreach (var entry in zip.Entries)
            {
                if (entry.IsEncrypted) continue;
                using var s = entry.Open();
                var crc = new Crc32();
                long length = 0;
                for (int n; (n = s.Read(buffer)) > 0; length += n) crc.Append(buffer.AsSpan(0, n));
                if (length != entry.Length || crc.GetCurrentHashAsUInt32() != entry.Crc32) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or ArgumentException) { return false; }
    }

    // ---- length of a file whose end nobody has written down ----

    public static readonly string[] Searchable = ["jpg", "png", "gif", "pdf", "zip", "7z", "mp4", "webp", "wav", "avi", "mkv", "sqlite"];

    /// <summary>Length of a file that begins at the start of the stream, or null when its structure does not reach an end.</summary>
    public static long? Measure(string format, Stream stream)
    {
        stream.Position = 0;
        var r = new Reader(stream);
        try
        {
            long? length = format switch
            {
                "jpg" => Jpeg(r), "png" => PngLength(r), "gif" => Gif(r), "pdf" => Pdf(r), "zip" => Zip(r), "mp4" => Mp4(r), "mkv" => Mkv(r),
                "7z" => 32 + r.Long(12) + r.Long(20), "webp" or "wav" or "avi" => 8L + r.UInt(4), "sqlite" => Sqlite(r), "bmp" => r.UInt(2), _ => null,
            };
            return length is > 16 && length <= stream.Length ? length : null;
        }
        catch (EndOfStreamException) { return null; }
    }

    private sealed class Reader(Stream stream)
    {
        private readonly byte[] _buffer = new byte[256 << 10];
        private long _start = -1;
        private int _count;
        public long Length => stream.Length;
        public byte this[long at]
        {
            get
            {
                if (_start < 0 || at < _start || at >= _start + _count)
                {
                    if (at < 0 || at >= stream.Length) throw new EndOfStreamException();
                    _start = at / 4096 * 4096;
                    stream.Position = _start;
                    _count = stream.ReadAtLeast(_buffer, _buffer.Length, throwOnEndOfStream: false);
                    if (at >= _start + _count) throw new EndOfStreamException();
                }
                return _buffer[at - _start];
            }
        }
        public uint UInt(long at) => (uint)(this[at] | this[at + 1] << 8 | this[at + 2] << 16 | this[at + 3] << 24);
        public long Long(long at) => (long)((ulong)UInt(at + 4) << 32 | UInt(at));
        public uint Big(long at) => BinaryPrimitives.ReverseEndianness(UInt(at));
        public int Big16(long at) => this[at] << 8 | this[at + 1];
        public string Text(long at, int count) { var s = new char[count]; for (int i = 0; i < count; i++) s[i] = (char)this[at + i]; return new(s); }
    }

    private static long? Jpeg(Reader r)
    {
        bool picture = false;
        for (long at = 2; at < 200 << 20;)
        {
            if (r[at] != 0xFF) return null;
            byte marker = r[at + 1];
            if (marker == 0xFF) { at++; continue; }
            if (marker == 0xD9) return picture ? at + 2 : null;
            if (marker < 0xC0 || marker is >= 0xD0 and <= 0xD8) return null;
            int length = r.Big16(at + 2);
            if (length < 2) return null;
            at += 2 + length;
            if (marker != 0xDA) continue;
            picture = true;
            while (r[at] != 0xFF || r[at + 1] is 0 or 0xFF or >= 0xD0 and <= 0xD7) at++;
        }
        return null;
    }

    private static long? PngLength(Reader r)
    {
        for (long at = 8; ;)
        {
            uint length = r.Big(at);
            if (length > 1 << 30) return null;
            var crc = new Crc32();
            var part = new byte[4096];
            for (long i = 0, all = length + 4L; i < all;)
            {
                int n = (int)Math.Min(part.Length, all - i);
                for (int k = 0; k < n; k++) part[k] = r[at + 4 + i + k];
                crc.Append(part.AsSpan(0, n));
                i += n;
            }
            if (crc.GetCurrentHashAsUInt32() != r.Big(at + 8 + length)) return null;
            bool last = r.Text(at + 4, 4) == "IEND";
            at += 12 + length;
            if (last) return at;
        }
    }

    private static long? Gif(Reader r)
    {
        long at = 13 + ((r[10] & 0x80) != 0 ? 3 << ((r[10] & 7) + 1) : 0);
        while (true)
        {
            byte kind = r[at++];
            if (kind == 0x3B) return at;
            if (kind == 0x21) at++;
            else if (kind == 0x2C) { byte flags = r[at + 8]; at += 9 + ((flags & 0x80) != 0 ? 3 << ((flags & 7) + 1) : 0) + 1; }
            else return null;
            while (r[at] != 0) at += 1 + r[at];
            at++;
        }
    }

    private static long? Pdf(Reader r)
    {
        long? end = null;
        long stop = Math.Min(r.Length, 512L << 20);
        try
        {
            for (long at = 5; at < stop; at++)
            {
                if (r[at] != '%' || r[at + 1] != '%' || r[at + 2] != 'E' || r[at + 3] != 'O' || r[at + 4] != 'F') continue;
                // In front of the end stands the place of the table of contents; it must really be there.
                string tail = r.Text(Math.Max(0, at - 64), (int)Math.Min(64, at));
                int word = tail.LastIndexOf("startxref", StringComparison.Ordinal);
                if (word < 0 || !long.TryParse(new string(tail[(word + 9)..].Where(char.IsAsciiDigit).ToArray()), out long table) || table > at) continue;
                if (table > 0 && r.Text(table, 4) != "xref" && !char.IsAsciiDigit((char)r[table])) continue;
                end = at + 5;
                if (table > 0) stop = Math.Min(r.Length, end.Value + (1 << 20)); // later changes are appended with an end of their own
            }
        }
        catch (EndOfStreamException) { }
        if (end is not { } e) return null;
        while (e < r.Length && r[e] is (byte)'\r' or (byte)'\n') e++;
        return e;
    }

    private static long? Zip(Reader r)
    {
        long limit = Math.Min(r.Length, 4L << 30);
        for (long at = 30; at + 22 <= limit; at++)
        {
            if (r[at] != 'P' || r[at + 1] != 'K' || r[at + 2] != 5 || r[at + 3] != 6) continue;
            if ((long)r.UInt(at + 12) + r.UInt(at + 16) == at) return at + 22 + (r[at + 20] | r[at + 21] << 8);
        }
        return null;
    }

    /// <summary>Office documents are ZIP archives; the names inside tell which.</summary>
    public static string ZipKind(Stream stream)
    {
        try
        {
            stream.Position = 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.GetEntry("mimetype") is { } mime)
            {
                using var text = new StreamReader(mime.Open(), Encoding.ASCII);
                string type = text.ReadToEnd();
                return type.Contains("epub") ? "epub" : type.Contains("text") ? "odt" : type.Contains("spreadsheet") ? "ods" : type.Contains("presentation") ? "odp" : "zip";
            }
            foreach (var e in zip.Entries)
            {
                if (e.FullName.StartsWith("word/", StringComparison.Ordinal)) return "docx";
                if (e.FullName.StartsWith("xl/", StringComparison.Ordinal)) return "xlsx";
                if (e.FullName.StartsWith("ppt/", StringComparison.Ordinal)) return "pptx";
                if (e.FullName == "AndroidManifest.xml") return "apk";
                if (e.FullName == "META-INF/MANIFEST.MF") return "jar";
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or ArgumentException) { }
        return "zip";
    }

    private static long? Mp4(Reader r)
    {
        bool index = false, media = false;
        long at = 0;
        while (at + 8 <= r.Length)
        {
            string kind = r.Text(at + 4, 4);
            if (kind is not ("ftyp" or "moov" or "mdat" or "free" or "skip" or "wide" or "uuid" or "moof" or "mfra" or "sidx" or "styp" or "meta" or "udta" or "pnot")) break;
            long size = r.Big(at);
            if (size == 1) size = (long)((ulong)r.Big(at + 8) << 32 | r.Big(at + 12));
            if (size < 8 || at + size > r.Length) return null;
            index |= kind is "moov" or "meta";
            media |= kind == "mdat";
            at += size;
        }
        return index && media ? at : null;
    }

    private static long? Mkv(Reader r)
    {
        (long Value, int Bytes) Number(long at)
        {
            byte first = r[at];
            int bytes = 1;
            while (bytes <= 8 && (first & 0x80 >> (bytes - 1)) == 0) bytes++;
            if (bytes > 8) throw new EndOfStreamException();
            long value = first & (0xFF >> bytes);
            bool unknown = value == 0xFF >> bytes;
            for (int i = 1; i < bytes; i++) { value = value << 8 | r[at + i]; unknown &= r[at + i] == 0xFF; }
            return (unknown ? -1 : value, bytes);
        }
        var (header, n) = Number(4);
        long segment = 4 + n + header;
        if (header < 0 || r.Big(segment) != 0x18538067) return null;
        var (size, m) = Number(segment + 4);
        return size < 0 ? null : segment + 4 + m + size;
    }

    private static long? Sqlite(Reader r)
    {
        int page = r.Big16(16);
        long pages = r.Big(28);
        return pages > 0 && (page == 1 || page >= 512 && (page & (page - 1)) == 0) ? pages * (page == 1 ? 65536 : page) : null;
    }
}
