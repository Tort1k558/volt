using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Volt.Windows.Recovery;

/// <summary>
/// Knows how common files begin and, for some, how they are built up to their end. Used to tell whether a lost file is
/// what its name says, and to find files that no file table knows any more.
/// </summary>
public static partial class FileCheck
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
        // QuickTime before 2005 begins without saying so, with the index, a filler or the pictures themselves.
        if ((h[4..].StartsWith("moov"u8) || h[4..].StartsWith("wide"u8) || h[4..].StartsWith("mdat"u8)) && BinaryPrimitives.ReadUInt32BigEndian(h) is 1 or >= 8) return "mp4";
        if (h.StartsWith("RIFF"u8)) return h[8..].StartsWith("WEBP"u8) ? "webp" : h[8..].StartsWith("WAVE"u8) ? "wav" : h[8..].StartsWith("AVI "u8) || h[8..].StartsWith("AVI\u0019"u8) ? "avi" : null;
        if (h.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3])) return "mkv";
        if (h.StartsWith(Ole)) return "ole";
        if (h.StartsWith("{\\rtf"u8)) return "rtf";
        if (h.StartsWith("8BPS\0"u8) && h[5] is 1 or 2) return "psd";
        if (h.StartsWith(Asf)) return "asf";
        if (h.StartsWith((ReadOnlySpan<byte>)[0, 0, 1, 0xBA])) return "mpg";
        if (h.StartsWith("!BDN"u8)) return "pst";
        if (h.StartsWith("SQLite format 3\0"u8)) return "sqlite";
        if (h.StartsWith("ID3"u8) || Sound(h)) return "mp3";
        if (h.StartsWith("fLaC"u8)) return "flac";
        if (h.StartsWith("OggS"u8)) return "ogg";
        if (h[0] == 'M' && h[1] == 'Z') return "exe";
        if (Transport(h) > 0) return "ts";
        // Pictures of cameras. Most of their raw formats are TIFF files with a place for the raw data.
        if ((h.StartsWith("II*\0"u8) || h.StartsWith("MM\0*"u8)) && (h[0] == 'I' ? BinaryPrimitives.ReadUInt32LittleEndian(h[4..]) : BinaryPrimitives.ReadUInt32BigEndian(h[4..])) >= 8) return "tiff";
        if (h.StartsWith("IIRO"u8) || h.StartsWith("IIRS"u8) || h.StartsWith("MMOR"u8)) return "orf";
        if (h.StartsWith("IIU\0"u8)) return "rw2";
        if (h.StartsWith("FUJIFILMCCD-RAW "u8)) return "raf";
        if (h.StartsWith("BM"u8) && BinaryPrimitives.ReadInt32LittleEndian(h[6..]) == 0) return "bmp";
        return null;
    }

    /// <summary>
    /// Length of a packet when a film in transport packets begins here (dash cameras, camcorders with AVCHD), otherwise 0.
    /// Every packet begins with "G". Most files start with a table of contents, but not those that were cut or broadcast.
    /// </summary>
    private static int Transport(ReadOnlySpan<byte> h)
    {
        foreach (var (size, at) in new[] { (188, 0), (192, 4) })
        {
            if (h.Length < at + 2 * size + 1 || h[at] != 0x47 || h[at + size] != 0x47 || h[at + 2 * size] != 0x47) continue;
            // Neither marked as broken nor of the kind that is reserved.
            if ((h[at + 1] & 0x80) == 0 && (h[at + 3] & 0x30) != 0) return size;
        }
        return 0;
    }

    private static string? Expected(string extension) => extension switch
    {
        "jpg" or "jpeg" or "jfif" or "mpo" or "insp" or "thm" => "jpg", "png" => "png", "gif" => "gif", "pdf" => "pdf", "7z" => "7z", "rar" => "rar", "webp" => "webp", "wav" => "wav", "avi" => "avi",
        "zip" or "docx" or "xlsx" or "pptx" or "odt" or "ods" or "odp" or "epub" or "apk" or "jar" => "zip",
        // With macros, templates and shows: the same containers under other names.
        "docm" or "dotx" or "dotm" or "xlsm" or "xlsb" or "xltx" or "xltm" or "pptm" or "ppsx" or "ppsm" or "potx" or "potm" or "vsdx" or "vsdm" or "odg" or "cbz" or "kmz" => "zip",
        "m4b" or "m4r" or "3g2" or "f4v" => "mp4", "mka" => "mkv", "xlt" or "pot" or "pub" or "mpp" => "ole",
        "mp4" or "m4a" or "m4v" or "mov" or "heic" or "heif" or "hif" or "avif" or "cr3" or "3gp" => "mp4",
        // The small copy a GoPro or a DJI camera writes beside each film, and films of 360° cameras.
        "lrv" or "lrf" or "insv" or "360" => "mp4",
        "tif" or "tiff" or "dng" or "cr2" or "nef" or "nrw" or "arw" or "sr2" or "pef" or "srw" or "gpr" => "tiff", "orf" => "orf", "rw2" or "rwl" => "rw2", "raf" => "raf",
        "mkv" or "webm" => "mkv", "ts" or "mts" or "m2ts" or "m2t" => "ts", "doc" or "xls" or "ppt" or "pps" or "dot" or "msg" or "vsd" or "msi" => "ole", "rtf" => "rtf", "psd" or "psb" => "psd", "wmv" or "wma" or "asf" => "asf",
        "mpg" or "mpeg" or "vob" or "mod" => "mpg", "pst" or "ost" => "pst", "sqlite" => "sqlite", "mp3" => "mp3", "flac" => "flac", "ogg" or "oga" or "opus" => "ogg", "exe" or "dll" or "sys" => "exe", "bmp" => "bmp",
        _ => null,
    };

    /// <summary>Whether content can be text; null for types that are none.</summary>
    internal static bool? IsText(string extension, ReadOnlySpan<byte> content)
    {
        if (extension is not ("txt" or "md" or "csv" or "log" or "json" or "xml" or "ini" or "srt" or "html" or "htm" or "css" or "js" or "py" or "cs" or "sql" or "bat" or "ps1")) return null;
        if (content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || content.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return true;
        return !content.IsEmpty && !content.ContainsAnyInRange((byte)0, (byte)8) && !content.ContainsAnyInRange((byte)14, (byte)26) && content.IndexOf((byte)127) < 0;
    }

    /// <summary>
    /// Whether a text file certainly holds something else by now. Stricter than <see cref="IsText"/>: a good text must never be called
    /// damaged. Text in UTF-16 without its mark is full of such bytes too, but only at every second place. Files ending in
    /// ".log" and ".sql" are left out, because some programs keep binary data in them.
    /// </summary>
    internal static bool IsNoise(string extension, ReadOnlySpan<byte> content)
    {
        if (content.Length < 64 || extension is "log" or "sql" || IsText(extension, content) != false) return false;
        uint even = 0, odd = 0;
        int count = 0;
        for (int i = 0; i < content.Length; i++)
        {
            byte b = content[i];
            if (b is 0 or > 26 or (>= 9 and <= 13)) continue;
            count++;
            if (i % 2 == 0) even |= 1u << b; else odd |= 1u << b;
        }
        return count >= content.Length / 32 && System.Numerics.BitOperations.PopCount(even) >= 3 && System.Numerics.BitOperations.PopCount(odd) >= 3;
    }

    public static bool Knows(string extension) => Expected(extension) is not null;

    /// <summary>Types with checksums of all their content, so that a wrong piece cannot be overlooked.</summary>
    public static bool HasSums(string extension) => Expected(extension) is "zip" or "png";

    /// <summary>Types whose last bytes are always the same.</summary>
    public static bool KnowsEnd(string extension) => Expected(extension) is "jpg" or "png" or "zip" or "pdf";

    /// <param name="tail">The last 64 bytes. Some programs fill up with zeros or an empty line.</param>
    public static bool EndFits(string extension, ReadOnlySpan<byte> tail)
    {
        var end = tail.TrimEnd((ReadOnlySpan<byte>)[0, 10, 13]);
        return Expected(extension) switch
        {
            "jpg" => tail.TrimEnd((byte)0).EndsWith((ReadOnlySpan<byte>)[0xFF, 0xD9]),
            "png" => tail.IndexOf("IEND"u8) >= 0,
            "zip" => tail.IndexOf("PK\x05\x06"u8) >= 0,
            "pdf" => end.EndsWith("%%EOF"u8),
            _ => false,
        };
    }

    /// <summary>True or false when the type is known, null when nothing can be said.</summary>
    public static bool? HeaderFits(string extension, ReadOnlySpan<byte> head)
    {
        if (Expected(extension) is not { } expected) return null;
        if (head.Length < 16) return null;
        string? found = Detect(head);
        if (found == expected) return true;
        // MP3 files may begin with anything, old MOV files without "ftyp".
        // ".ts" is also the extension of program texts.
        // Web pages and plain text called ".doc" or ".xls" are common, and so are tables from before 1995.
        if (expected == "ole" && found is null && (!head.ContainsAnyInRange((byte)0, (byte)8) || head[0] == 9 && head[1] is 0 or 2 or 4 && head[3] == 0)) return null;
        if (expected == "rar" && head.StartsWith("RE~^"u8)) return null; // before version 1.5
        // Films called ".mpg" come in several wrappings.
        if (expected is "ts" or "mpg") return null;
        if (expected == "mp3" || extension == "mov" && (head[4..].StartsWith("moov"u8) || head[4..].StartsWith("mdat"u8) || head[4..].StartsWith("wide"u8) || head[4..].StartsWith("free"u8))) return null;
        // TIFF files beyond 4 GB and some old raw formats have a number of their own.
        if (expected == "tiff" && found is null && (head.StartsWith("II"u8) || head.StartsWith("MM"u8))) return null;
        // A picture with the wrong extension is still a complete picture.
        return found is null ? false : null;
    }

    /// <summary>Reads the whole structure. True = complete to the end, false = broken, null = the type does not allow it.</summary>
    public static bool? Complete(string extension, Stream stream)
    {
        var head = new byte[512];
        stream.Position = 0;
        if (stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < 16) return null;
        string? format = Detect(head);
        if (HeaderFits(extension, head) == false) return false;
        if (format == "zip" && Expected(extension) == "zip") return ZipIntact(stream);
        if (format == "png" && extension == "png") return PngIntact(stream);
        // The places of all pieces are known, but nothing tells whether the raw data in them are still the right ones.
        if (format is "tiff" or "orf")
        {
            stream.Position = 0;
            try { return Tiff(new Reader(stream)) is null ? false : null; }
            catch (EndOfStreamException) { return false; }
        }
        if (format == "ts")
        {
            stream.Position = 0;
            var r = new Reader(stream);
            return Packets(r, everyOne: true) is { } whole ? whole >= stream.Length * 0.99 : null;
        }
        // Documents with a password are kept in the old container, whatever they are called.
        if (format is "ole" or "rar" or "psd" or "asf" or "pst" && (HeaderFits(extension, head) == true || format == "ole" && Expected(extension) == "zip"))
        {
            // Where the file should end is known; what lies in between nobody checks.
            stream.Position = 0;
            try { return End(format, new Reader(stream)) > stream.Length + 4096 ? false : null; } // the last sector is not always filled up
            catch (EndOfStreamException) { return false; }
        }
        if (format == "rtf")
        {
            stream.Position = 0;
            try { return Rtf(new Reader(stream)) is { } last && last >= stream.Length * 0.99 ? true : null; }
            catch (EndOfStreamException) { return false; } // the last brace is missing
        }
        if (format is "mp3" or "mpg") return Measure(format, stream) >= stream.Length * 0.99 ? true : null;
        if (format == "ogg") return Measure(format, stream) is { } end && end >= stream.Length * 0.99 ? true : HeaderFits(extension, head) == true ? false : null;
        // Whole is only what ends with its last piece of sound. Some programs hang labels behind it, but a file cut in two looks alike.
        if (format == "flac") return Measure(format, stream) is { } sound ? sound == stream.Length ? true : null : HeaderFits(extension, head) == true ? false : null;
        if (format == "raf") return Measure(format, stream) is null ? false : null;
        if (format is null || !Structured.Contains(format)) return null;
        if (Measure(format, stream) is not { } measured) return false;
        try
        {
            if (format == "avi") return AviIntact(new Reader(stream), measured);
            // The header knows how long it was; whether the blocks really lead there, only following them tells.
            if (format == "mkv") { long? reached = Mkv(new Reader(stream), out long told, follow: true); return told == 0 || told <= stream.Length && reached >= told; }
        }
        catch (EndOfStreamException) { return false; }
        return true;
    }

    private static readonly HashSet<string> Structured = ["jpg", "png", "gif", "webp", "wav", "avi", "mp4", "7z", "mkv", "sqlite", "bmp"];

    /// <summary>Every part of a PNG carries a checksum.</summary>
    private static bool PngIntact(Stream stream)
    {
        stream.Position = 8;
        Span<byte> head = stackalloc byte[8];
        var buffer = new byte[1 << 16];
        while (stream.ReadAtLeast(head, 8, throwOnEndOfStream: false) == 8)
        {
            long left = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head);
            if (left > stream.Length - stream.Position - 4) return false;
            var crc = new Crc32();
            crc.Append(head[4..]);
            while (left > 0)
            {
                int n = stream.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                if (n == 0) return false;
                crc.Append(buffer.AsSpan(0, n));
                left -= n;
            }
            bool last = head[4..].SequenceEqual("IEND"u8);
            if (stream.ReadAtLeast(head[..4], 4, throwOnEndOfStream: false) < 4 || System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head) != crc.GetCurrentHashAsUInt32()) return false;
            if (last) return true;
        }
        return false;
    }

    private static bool ZipIntact(Stream stream)
    {
        try
        {
            stream.Position = 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var buffer = new byte[1 << 16];
            // The header in front of each part costs next to nothing and gives most wrong pieces away; then the small parts.
            foreach (var entry in zip.Entries) if (!entry.IsEncrypted) entry.Open().Dispose();
            foreach (var entry in zip.Entries.OrderBy(e => e.CompressedLength))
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

    public static readonly string[] Searchable = ["jpg", "png", "gif", "pdf", "zip", "7z", "mp4", "webp", "wav", "avi", "mkv", "sqlite", "tiff", "orf", "raf", "rw2", "ts",
        "ole", "rar", "rtf", "psd", "asf", "mpg", "mp3", "ogg", "flac", "pst"];

    /// <summary>Such files may end anywhere: found by content, nobody can tell whether there was more.</summary>
    public static bool OpenEnded(string format) => format is "ts" or "mp3" or "mpg" or "ogg";

    /// <summary>
    /// The end is only what the file itself claims, and nothing on the way to it was checked. A file that was cut off claims too
    /// much, and other files may lie in the rest of that room.
    /// </summary>
    public static bool Claimed(string format) => format is "ole" or "rar" or "psd" or "asf" or "pst" or "rw2";

    /// <summary>Olympus writes a few KB behind the end its files name; they are added when a file is found without its size.</summary>
    public static int Margin(string format) => format == "orf" ? 8192 : 0;

    private static long? End(string format, Reader r, IEnumerable<long>? ends = null) => format switch
            {
        "jpg" => Jpeg(r), "png" => PngLength(r), "gif" => Gif(r), "pdf" => Pdf(r, ends), "zip" => Zip(r), "mp4" => Mp4(r), "mkv" => Mkv(r),
        "7z" => SevenZipEnd(r), "webp" or "wav" => 8L + r.UInt(4), "avi" => Avi(r), "ts" => Packets(r, everyOne: false), "sqlite" => Sqlite(r), "bmp" => r.UInt(2),
        "tiff" or "orf" => Tiff(r)?.End, "raf" => Raf(r), "rw2" => Panasonic(r),
        "ole" => Ole2(r)?.End, "rar" => Rar(r), "rtf" => Rtf(r), "psd" => Photoshop(r), "asf" => Windowsmedia(r), "mpg" => Program(r), "mp3" => Mp3(r), "ogg" => Ogg(r), "flac" => Flac(r), "pst" => Outlook(r), _ => null,
    };

    /// <summary>
    /// Kinds of files that are often longer than 8 GB. MP4 is one of them, but its long films are put together by the search for
    /// pieces, which looks at the pictures themselves; a damaged header may claim any length.
    /// </summary>
    public static bool MayBeHuge(string format) => format is "mkv" or "avi" or "ts" or "mpg" or "asf" or "zip" or "rar" or "7z" or "pst";

    /// <summary>The header alone tells the length. All others that may be huge are followed to their end.</summary>
    public static bool OnlySays(string format) => format is "asf" or "pst";

    /// <summary>Length of a file that begins at the start of the stream, or null when its structure does not reach an end.</summary>
    public static long? Measure(string format, Stream stream, CancellationToken token = default, IEnumerable<long>? ends = null)
    {
        stream.Position = 0;
        var r = new Reader(stream, token);
        try
        {
            long? length = End(format, r, ends);
            return length is > 16 && length <= stream.Length ? length : null;
        }
        catch (EndOfStreamException) { return null; }
    }

    private sealed class Reader(Stream stream, CancellationToken token = default)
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
                token.ThrowIfCancellationRequested();
                    stream.Position = _start;
                    _count = stream.ReadAtLeast(_buffer, _buffer.Length, throwOnEndOfStream: false);
                    if (at >= _start + _count) throw new EndOfStreamException();
                }
                return _buffer[at - _start];
            }
        }
        /// <summary>The next place of these bytes that begins before the stop; -1 when there is none.</summary>
        public long Find(ReadOnlySpan<byte> what, long from, long stop)
        {
            while (from < stop && from + what.Length <= stream.Length)
            {
                _ = this[from];
                int at = (int)(from - _start), found = _buffer.AsSpan(at, _count - at).IndexOf(what);
                if (found >= 0) return from + found < stop ? from + found : -1;
                from = Math.Max(from + 1, _start + _count - what.Length + 1);
            }
            return -1;
        }
        public uint UInt(long at) => (uint)(this[at] | this[at + 1] << 8 | this[at + 2] << 16 | this[at + 3] << 24);
        public long Long(long at) => (long)((ulong)UInt(at + 4) << 32 | UInt(at));
        public uint Big(long at) => BinaryPrimitives.ReverseEndianness(UInt(at));
        public int Big16(long at) => this[at] << 8 | this[at + 1];
        public string Text(long at, int count) { var s = new char[count]; for (int i = 0; i < count; i++) s[i] = (char)this[at + i]; return new(s); }
    }

    private static long? Jpeg(Reader r) => Picture(r, out long index) is { } end ? Behind(r, end, index) : null;

    /// <summary>
    /// Phones hang more behind the end mark of a photo: the film of a moving photo, the brightness of an HDR one, the second picture of two
    /// lenses. Whatever of it is not whole is left out; the photo itself is not touched by that.
    /// </summary>
    /// <param name="index">Where the list of the further pictures stands, 0 = there is none.</param>
    private static long Behind(Reader r, long end, long index)
    {
        try { if (index > 0) end = Math.Max(end, Listed(r, end, index)); } catch (EndOfStreamException) { }
        try { end = Samsung(r, end) ?? end; } catch (EndOfStreamException) { }
        // At the edge of a sector a film may just as well be the next file.
        try { if (end % 512 != 0 && r.Text(end + 4, 4) == "ftyp" && Mp4(r, end) is { } film) end = film; } catch (EndOfStreamException) { }
        return end;
    }

    /// <summary>The list of pictures in one file (Multi-Picture Format): a small TIFF directory with length and place of each.</summary>
    private static long Listed(Reader r, long end, long index)
    {
        bool big = r[index] == 'M';
        long Int(long at) => big ? r.Big(at) : r.UInt(at);
        int Short(long at) => big ? r.Big16(at) : r[at] | r[at + 1] << 8;
        long d = index + Int(index + 4), last = end;
        for (int i = 0, n = Math.Min(Short(d), 64); i < n; i++)
        {
            long e = d + 2 + 12L * i;
            if (Short(e) != 0xB002) continue;
            long list = index + Int(e + 8);
            for (int k = 1, all = (int)Math.Min(Int(e + 4) / 16, 32); k < all; k++)
            {
                long size = Int(list + 16L * k + 4), at = index + Int(list + 16L * k + 8);
                if (at < end || size < 100 || at + size > r.Length || at > last + (1 << 20)) continue;
                if (r[at] == 0xFF && r[at + 1] == 0xD8 && r[at + 2] == 0xFF) last = Math.Max(last, at + size);
            }
        }
        return last;
    }

    /// <summary>Samsung: blocks with a name each, and behind them a list that says how far back every one of them begins.</summary>
    private static long? Samsung(Reader r, long end)
    {
        // Two zeros, the kind, the length of the name and the name.
        long letters = r.UInt(end + 4);
        if (r[end] != 0 || r[end + 1] != 0 || letters is < 3 or > 64 || !r.Text(end + 8, (int)letters).All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or ' ' or '-')) return null;
        const long farthest = 256L << 20;
        for (long at = end; (at = r.Find("SEFH"u8, at, Math.Min(r.Length, end + farthest))) >= 0; at += 4)
        {
            long n = r.UInt(at + 8), list = 12 + 12 * n;
            if (n is 0 or > 200 || r.UInt(at + list) != list || r.Text(at + list + 4, 4) != "SEFT") continue;
            long first = Enumerable.Range(0, (int)n).Max(i => (long)r.UInt(at + 12 + 12L * i + 4));
            if (at - first == end) return at + list + 8;
        }
        return null;
    }

    private static long? Picture(Reader r, out long index)
    {
        index = 0;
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
            if (marker == 0xE2 && !picture && length > 16 && r.Text(at + 4, 4) == "MPF\0") index = at + 8;
            at += 2 + length;
            if (marker != 0xDA) continue;
            picture = true;
            // Compressed data hold a 0xFF every few hundred bytes; only a picture of one colour goes without for long, and even one of
            // 100 megapixels ends within 2 MB. Behind a remnant there may be gigabytes of zeros or text.
            const int without = 8 << 20;
            for (int filled = 0; ;)
            {
                long next = r.Find([0xFF], at, Math.Min(at + without, 200 << 20));
                if (next < 0) return null;
                at = next;
                byte after = r[at + 1];
                if (after is not (0 or 0xFF or >= 0xD0 and <= 0xD7)) break;
                filled = after == 0xFF ? filled + 1 : 0;
                if (filled > 4096) return null; // erased flash memory reads like this
                at++;
            }
        }
        return null;
    }

    private static long? PngLength(Reader r)
    {
        for (long at = 8; ;)
        {
            uint length = r.Big(at);
            // Behind the last sound piece anything may follow; its "length" must not be read as one.
            for (int k = 4; k < 8; k++) if (!char.IsAsciiLetter((char)r[at + k])) return null;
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
            // Programs fill the pieces of a picture evenly; pieces of ever changing length are something else, and no picture is endless.
            long begin = at;
            int changes = 0;
            for (int before = r[at]; r[at] != 0; at += 1 + r[at])
            {
                if (r[at] != before && ++changes > 256 || at - begin > 64 << 20) return null;
                before = r[at];
            }
            at++;
        }
    }

    public static ReadOnlySpan<byte> PdfEnd => "%%EOF"u8;

    /// <param name="ends">Where the mark of the end stands, when that is known already; otherwise it is looked for, through up to 512 MB.</param>
    private static long? Pdf(Reader r, IEnumerable<long>? ends)
    {
        long? end = null;
        long stop = Math.Min(r.Length, 512L << 20);
        IEnumerable<long> Look() { for (long at = 5; (at = r.Find(PdfEnd, at, stop)) >= 0; at++) yield return at; }
        try
        {
            foreach (long at in ends ?? Look())
            {
                if (at >= stop) break;
                if (at < 5) continue;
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

    /// <summary>
    /// Goes from entry to entry, because every one names its length, then through the directory to the end mark. Looking for the
    /// mark byte by byte read gigabytes behind every remnant of an archive, which on a hard disk takes minutes each.
    /// </summary>
    private static long? Zip(Reader r)
    {
        const uint entry = 0x04034B50, listed = 0x02014B50, end = 0x06054B50, end64 = 0x06064B50, place64 = 0x07064B50, sizes = 0x08074B50;
        const long longest = 256 << 20;
        int Short(long p) => r[p] | r[p + 1] << 8;
        long at = 0;
        while (true)
        {
            uint sign = r.UInt(at);
            if (sign == entry)
            {
                int flags = Short(at + 6), name = Short(at + 26), extra = Short(at + 28);
                long packed = r.UInt(at + 18), data = at + 30 + name + extra;
                if (packed == uint.MaxValue)
                    for (long e = at + 30 + name; e + 4 <= data; e += 4 + Short(e + 2))
                        if (Short(e) == 1 && Short(e + 2) >= 16) { packed = r.Long(e + 12); break; }
                if (packed < 0) return null;
                at = data + packed;
                if ((flags & 8) == 0) continue;
                // Written in one go: the length follows behind the data. Some programs know it all the same.
                if (packed > 0 && r.UInt(at) is entry or listed) continue;
                if (packed > 0 && r.UInt(at) == sizes) { at += r.UInt(at + 16) is entry or listed ? 16 : 24; continue; }
                long next = -1;
                for (long p = data, stop = Math.Min(r.Length - 24, data + longest); p < stop; p++)
                {
                    if (r[p] != 'P' || r[p + 1] != 'K') continue;
                    uint s = r.UInt(p);
                    if (s == sizes && r.UInt(p + 8) == (uint)(p - data)) { next = p + (r.UInt(p + 16) is entry or listed ? 16 : 24); break; }
                    if (s is entry or listed && r.UInt(p - 8) == (uint)(p - 12 - data)) { next = p; break; } // the same without a sign of its own
                }
                if (next < 0) return null;
                at = next;
            }
            else if (sign == listed) at += 46 + Short(at + 28) + Short(at + 30) + Short(at + 32);
            else if (sign == end64) at += 12 + r.Long(at + 4);
            else if (sign == place64) at += 20;
            else if (sign == end) return at > 0 ? at + 22 + Short(at + 20) : null;
            else
            {
                // Android puts a signature between the entries and the directory.
                long block = r.Long(at);
                if (at == 0 || block is < 24 or > 64 << 20 || r.Text(at + 8 + block - 16, 16) != "APK Sig Block 42") return null;
                at += 8 + block;
            }
        }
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
                return type.Contains("epub") ? "epub" : type.Contains("text") ? "odt" : type.Contains("spreadsheet") ? "ods" : type.Contains("presentation") ? "odp" : type.Contains("opendocument.graphics") ? "odg" : "zip";
            }
            foreach (var e in zip.Entries)
            {
                string name = e.FullName.Replace('\\', '/'); // some programs write the folders the way of Windows
                if (name.StartsWith("word/", StringComparison.OrdinalIgnoreCase)) return Office(zip) ?? "docx";
                if (name.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)) return Office(zip) ?? "xlsx";
                if (name.StartsWith("ppt/", StringComparison.OrdinalIgnoreCase)) return Office(zip) ?? "pptx";
                if (name.StartsWith("visio/", StringComparison.OrdinalIgnoreCase)) return Office(zip) ?? "vsdx";
                if (e.FullName == "AndroidManifest.xml") return "apk";
                if (e.FullName == "META-INF/MANIFEST.MF") return "jar";
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or ArgumentException) { }
        return "zip";
    }

    /// <summary>
    /// The exact kind of an Office document, as it says itself. Office refuses to open one whose name says something else: a workbook with
    /// macros called ".xlsx" looks broken, although nothing is wrong with it.
    /// </summary>
    private static string? Office(ZipArchive zip)
    {
        if (zip.Entries.FirstOrDefault(e => e.FullName.Equals("[Content_Types].xml", StringComparison.OrdinalIgnoreCase)) is not { Length: < 16 << 20 } list) return null;
        using var reader = new StreamReader(list.Open(), Encoding.UTF8);
        string types = reader.ReadToEnd();
        foreach (var (type, extension) in OfficeTypes) if (types.Contains(type, StringComparison.OrdinalIgnoreCase)) return extension;
        return null;
    }

    private static readonly (string Type, string Extension)[] OfficeTypes =
    [
        ("ms-word.document.macroEnabled.main", "docm"), ("ms-word.template.macroEnabledTemplate.main", "dotm"), ("wordprocessingml.template.main", "dotx"), ("wordprocessingml.document.main", "docx"),
        ("ms-excel.sheet.binary.macroEnabled.main", "xlsb"), ("ms-excel.sheet.macroEnabled.main", "xlsm"), ("ms-excel.template.macroEnabled.main", "xltm"), ("spreadsheetml.template.main", "xltx"), ("spreadsheetml.sheet.main", "xlsx"),
        ("ms-powerpoint.presentation.macroEnabled.main", "pptm"), ("ms-powerpoint.slideshow.macroEnabled.main", "ppsm"), ("ms-powerpoint.template.macroEnabled.main", "potm"),
        ("presentationml.slideshow.main", "ppsx"), ("presentationml.template.main", "potx"), ("presentationml.presentation.main", "pptx"),
        ("ms-visio.drawing.macroEnabled.main", "vsdm"), ("ms-visio.drawing.main", "vsdx"),
    ];

    private static long? Mp4(Reader r, long begin = 0)
    {
        bool index = false, media = false;
        long at = begin;
        while (at + 8 <= r.Length)
        {
            string kind = r.Text(at + 4, 4);
            bool known = kind is "ftyp" or "moov" or "mdat" or "free" or "skip" or "wide" or "uuid" or "moof" or "mfra" or "sidx" or "styp" or "meta" or "udta" or "pnot" or "mpvd" or "sefd"; // the last two: the film of a moving photo and notes of Samsung
            // Cameras add blocks of their own. As long as something is missing they are stepped over; behind a complete film
            // an unknown block is more likely the beginning of something else.
            if (!known && (index && media || at == begin || !kind.All(c => c is >= ' ' and <= '~'))) break;
            long size = r.Big(at);
            if (size == 1) size = (long)((ulong)r.Big(at + 8) << 32 | r.Big(at + 12));
            if (size < 8 || at + size > r.Length) return null;
            index |= kind is "moov" or "meta";
            media |= kind == "mdat";
            at += size;
        }
        return index && media ? at : null;
    }

    /// <summary>Many programs give music the same mark as films. The index names every track: "vide" or "soun".</summary>
    private static bool OnlySound(Reader r)
    {
        long at = 0, end = 0;
        while (at + 8 <= r.Length)
        {
            long size = r.Big(at);
            if (size == 1) size = (long)((ulong)r.Big(at + 8) << 32 | r.Big(at + 12));
            if (size < 8 || at + size > r.Length) return false;
            if (r.Text(at + 4, 4) == "moov") { end = at + size; break; }
            at += size;
        }
        bool sound = false;
        for (; end > 0 && (at = r.Find("hdlr"u8, at, end - 16)) >= 0; at += 4)
        {
            string track = r.Text(at + 12, 4);
            if (track == "vide") return false;
            sound |= track == "soun";
        }
        return sound;
    }

    /// <summary>The usual extension for content that was found without a name.</summary>
    public static string Extension(string format, Stream stream)
    {
        if (format == "zip") return ZipKind(stream);
        try
        {
            stream.Position = 0;
            var r = new Reader(stream);
            if (format == "tiff") return Tiff(r)?.Kind ?? "tif";
            if (format == "ole") return Ole2(r)?.Kind ?? "ole";
            if (format == "asf") return HasPictures(r) ? "wmv" : "wma";
            if (format == "ts") return r[0] == 0x47 && r[188] == 0x47 ? "ts" : "mts";
            if (format == "mkv") return Enumerable.Range(4, 60).Any(i => r.Text(i, 4) == "webm") ? "webm" : "mkv";
            if (format == "ogg") return r.Text(28, 8) == "OpusHead" ? "opus" : "ogg";
            if (format != "mp4") return format;
            if (r.Text(4, 4) != "ftyp") return "mov";
            string brand = r.Text(8, 4), all = r.Text(8, (int)Math.Clamp(r.Big(0) - 8L, 4, 256));
            return brand switch
            {
                "crx " => "cr3", "qt  " => "mov", "M4A " => "m4a", "M4B " => "m4b", "M4V " or "M4VH" or "M4VP" => "m4v", "avif" or "avis" => "avif",
                "heic" or "heix" or "heim" or "heis" or "hevc" => "heic", "mif1" or "msf1" => all.Contains("avif") ? "avif" : "heic",
                _ => brand.StartsWith("3gp", StringComparison.Ordinal) ? "3gp" : OnlySound(r) ? "m4a" : "mp4",
            };
        }
        catch (EndOfStreamException) { return format == "tiff" ? "tif" : format; }
    }

    /// <summary>
    /// A TIFF file is a chain of directories that say where everything lies, so its end is the end of the furthest piece. Raw
    /// files of Canon (CR2), Nikon, Sony, Pentax, Samsung, Olympus and DNG are built the same way, with the raw data in a
    /// directory below the first one. Null = broken; the end is 0 when the file is built in a way that tells nothing.
    /// </summary>
    private static (long End, string Kind)? Tiff(Reader r)
    {
        bool big = r[0] == 'M';
        int Short(long at) => big ? r.Big16(at) : r[at] | r[at + 1] << 8;
        long Int(long at) => big ? r.Big(at) : r.UInt(at);
        ReadOnlySpan<byte> sizes = [0, 1, 1, 2, 4, 8, 1, 1, 2, 4, 8, 4, 8, 4];
        long end = 8;
        bool picture = false, version = false, below = false, sensor = false, odd = false;
        string make = "", model = "";
        var seen = new HashSet<long>();
        var open = new Queue<(long At, bool Main, bool Below)>([(Int(4), true, false)]);
        while (open.TryDequeue(out var d))
        {
            if (!seen.Add(d.At)) continue;
            if (seen.Count > 200 || d.At < 8 || d.At + 6 > r.Length) return null;
            int n = Short(d.At);
            // One camera (Sony A100) puts the raw data themselves where the directory about them should be.
            if (d.Below && (n is 0 or > 1024 || Short(d.At + 4) is 0 or > 13)) { odd = true; continue; }
            if (n is 0 or > 1024) return null;
            long[] places = [], lengths = [], tiles = [], tileLengths = [];
            long preview = 0, previewLength = 0;
            for (int i = 0; i < n; i++)
            {
                long e = d.At + 2 + 12L * i;
                int tag = Short(e), type = Short(e + 2);
                long count = Int(e + 4);
                if (type is 0 or > 13) continue; // unknown kinds may be skipped by definition
                long bytes = sizes[type] * count, data = bytes <= 4 ? e + 8 : Int(e + 8);
                if (data + bytes > r.Length) return null;
                end = Math.Max(end, data + bytes);
                long[] Values() => count > 1 << 20 ? [] : Enumerable.Range(0, (int)count).Select(k => type == 3 ? Short(data + 2L * k) : Int(data + 4L * k)).ToArray();
                switch (tag)
                {
                    case 0x111: places = Values(); break;
                    case 0x117: lengths = Values(); break;
                    case 0x144: tiles = Values(); break;
                    case 0x145: tileLengths = Values(); break;
                    case 0x201: preview = Int(data); break;
                    case 0x202: previewLength = Int(data); break;
                    case 0x14A: foreach (long at in Values()) open.Enqueue((at, false, true)); below = true; break;
                    case 0x8769: open.Enqueue((Int(data), false, false)); break;
                    case 0x106: sensor |= Short(data) is 32803 or 34892; break; // colours still as the sensor saw them
                    case 0x10F when seen.Count == 1: make = r.Text(data, (int)Math.Min(count, 32)).ToUpperInvariant(); break;
                    case 0x110 when seen.Count == 1: model = r.Text(data, (int)Math.Min(count, 32)).ToUpperInvariant(); break;
                    case 0xC612: version = true; break;
                }
            }
            end = Math.Max(end, d.At + 6 + 12L * n);
            foreach (var (at, length) in places.Zip(lengths).Concat(tiles.Zip(tileLengths)).Append((preview, previewLength)))
            {
                if (length == 0 || at == uint.MaxValue) continue;
                if (at < 8 || at + length > r.Length) return null;
                end = Math.Max(end, at + length);
                picture = true;
            }
            // Only the main directories form a chain; behind the others some cameras leave anything.
            if (d.Main && Int(d.At + 2 + 12L * n) is > 0 and var next) open.Enqueue((next, true, false));
        }
        if (!picture || odd) end = 0;
        string kind = r[8] == 'C' && r[9] == 'R' && !big ? "cr2" : version ? "dng" : make.StartsWith("PENTAX", StringComparison.Ordinal) || make.StartsWith("RICOH", StringComparison.Ordinal) ? sensor || below ? "pef" : "tif"
            : !below ? "tif" : make.StartsWith("NIKON", StringComparison.Ordinal) ? model.Contains("COOLPIX") ? "nrw" : "nef" : make.StartsWith("SONY", StringComparison.Ordinal) ? "arw" : make.StartsWith("SAMSUNG", StringComparison.Ordinal) ? "srw" : "tif";
        return (end, kind);
    }

    /// <summary>
    /// Panasonic does not write down how long the raw data are. In the usual packing 7 pixels take 8 bytes, in blocks of 16 KB;
    /// newer cameras pack differently, and their files are found by name only.
    /// </summary>
    private static long? Panasonic(Reader r)
    {
        long at = r.UInt(4), width = 0, height = 0, packing = 0, data = 0;
        int n = r[at] | r[at + 1] << 8;
        if (n is 0 or > 1024) return null;
        for (int i = 0; i < n; i++)
        {
            long e = at + 2 + 12L * i;
            int tag = r[e] | r[e + 1] << 8, type = r[e + 2] | r[e + 3] << 8;
            long value = type == 3 ? r[e + 8] | r[e + 9] << 8 : r.UInt(e + 8);
            if (tag == 2) width = value; else if (tag == 3) height = value; else if (tag == 0x2D) packing = value; else if (tag == 0x118) data = value;
        }
        if (packing != 4 || data < 512 || width is < 500 or > 20_000 || height is < 500 or > 20_000) return null;
        const long block = 16384;
        return data + (width * height * 8 / 7 + block - 1) / block * block;
    }

    /// <summary>Fujifilm: a table at a fixed place says where preview, description and raw data lie.</summary>
    private static long? Raf(Reader r)
    {
        long end = 0;
        foreach (int at in new[] { 84, 92, 100 })
        {
            long from = r.Big(at), length = r.Big(at + 4);
            if (from < 108 && length > 0 || from + length > r.Length) return null;
            end = Math.Max(end, from + length);
        }
        // Sensors with two kinds of pixels: two pictures, line by line in turn.
        if (r.Big(84) >= 148 && r.Big(112) is > 0 and var line && r.Big(116) is var step && step > line)
            foreach (int at in new[] { 100, 128 })
            {
                long from = r.Big(at), length = r.Big(at + 4);
                if (from == 0 || length < line) continue;
                long last = from + (length / line - 1) * step + line;
                if (last > r.Length) return null;
                end = Math.Max(end, last);
            }
        return end > 1000 ? end : null;
    }

    /// <summary>A long AVI file consists of several parts of about 1 GB; only the first is called "AVI ".</summary>
    private static long? Avi(Reader r)
    {
        long end = 8L + r.UInt(4);
        try
        {
            while (true)
            {
                long next = end + (end & 1);
                if (r.Text(next, 4) != "RIFF" || r.Text(next + 8, 4) != "AVIX") return end;
                end = next + 8 + r.UInt(next + 4);
            }
        }
        catch (EndOfStreamException) { return end; }
    }

    /// <summary>
    /// Whether the parts of an AVI are where the film says: the index behind the pictures, and in a long film the index of every part, to
    /// which the header points. Null when it says nothing. The pictures themselves are not read, that would take as long as saving.
    /// </summary>
    private static bool? AviIntact(Reader r, long end)
    {
        long first = Math.Min(end, 8L + r.UInt(4));
        bool? Look(long from, long to)
        {
            for (long at = from; at + 8 <= to;)
            {
                string name = r.Text(at, 4);
                if (name == "\0\0\0\0") return true; // room that a camera has left
                if (name.Any(c => c is < ' ' or > '~')) return false;
                long inside = at + 8, next = inside + r.UInt(at + 4);
                if (name == "LIST" && r.Text(inside, 4) is "hdrl" or "strl" && Look(inside + 4, Math.Min(next, to)) == false) return false;
                if (name == "indx" && r[inside + 3] == 0 && r[inside] == 4) // points to indexes
                    for (long i = 0, n = Math.Min(r.UInt(inside + 4), 4096); i < n && inside + 24 + i * 16 + 16 <= next; i++)
                    {
                        long place = r.Long(inside + 24 + i * 16);
                        if (place > 0 && (place + 8 > end || r.Text(place, 2) != "ix" && r.Text(place + 2, 2) != "ix")) return false;
                    }
                at = next + (next & 1);
                if (at > to + 1) return null;
            }
            return true;
        }
        return Look(12, first);
    }

    /// <summary>How far the packets go on in step. Such a film may end anywhere and can still be played.</summary>
    /// <param name="everyOne">Looks at every packet; otherwise at some in every MB, which is enough to find the end of a file.</param>
    private static long? Packets(Reader r, bool everyOne)
    {
        var head = new byte[Math.Min(400, r.Length)];
        for (int i = 0; i < head.Length; i++) head[i] = r[i];
        int size = Transport(head), sync = size == 192 ? 4 : 0;
        if (size == 0) return null;
        long all = r.Length / size;
        bool InStep(long packet) => packet < all && r[packet * size + sync] == 0x47;
        long good = 0;
        if (everyOne) { while (InStep(good)) good++; return good * size; }
        const int stride = 5500, group = 6; // about 1 MB
        bool Group(long packet) { for (int i = 0; i < group; i++) if (!InStep(packet + i)) return false; return true; }
        while (good + stride + group <= all && Group(good + stride)) good += stride;
        while (InStep(good)) good++;
        // The last packet may have been cut off with the film. The next file begins at a multiple of 4096 (clusters are no smaller),
        // so a packet that reaches over one is not taken beyond it: at most 191 bytes less instead of a lost neighbour.
        long end = good * size, edge = (end - 1) / 4096 * 4096;
        // Less than 100 KB is a fraction of a second: scraps of films that were overwritten.
        return good < 500 ? null : edge > end - size ? edge : end;
    }

    private static long? Mkv(Reader r) => Mkv(r, out _);

    /// <param name="told">The length the header tells, 0 when it was never filled in.</param>
    /// <param name="follow">Follows the blocks even when the header tells a length that can be believed.</param>
    private static long? Mkv(Reader r, out long told, bool follow = false)
    {
        told = 0;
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
        long whole = size >= 0 ? segment + 4 + m + size : -1;
        told = Math.Max(0, whole);
        if (!follow && whole >= 0 && whole <= 8L << 30) return whole;
        // Broken off while it was recorded: the length was never filled in. Its blocks are followed as far as they go. The same for
        // very long ones: when the rest was overwritten, the header still tells the full length.
        // Seek table, description, tracks, pictures, index, tags, attachments, chapters, filler, checksum and what pictures consist of.
        int Name(long p)
        {
            try { return r.Big(p) is 0x114D9B74 or 0x1549A966 or 0x1654AE6B or 0x1F43B675 or 0x1C53BB6B or 0x1254C367 or 0x1941A469 or 0x1043A770 ? 4 : r[p] is 0xEC or 0xBF or 0xE7 or 0xA3 or 0xA0 or 0xA7 or 0xAB ? 1 : 0; }
            catch (EndOfStreamException) { return 0; }
        }
        long at = segment + 4 + m, end = 0;
        try
        {
            while (Name(at) is > 0 and var name)
            {
                bool pictures = name == 4 && r.Big(at) == 0x1F43B675;
                var (length, bytes) = Number(at + name);
                long inside = at + name + bytes, next = inside + length;
                if (length >= 0 && next == whole) return whole;
                // The last block was announced with its full length but never finished: what follows is something else.
                if (length >= 0 && next <= r.Length && Name(next) > 0) { at = end = next; continue; }
                if (!pictures) { if (length >= 0 && next == r.Length) end = next; break; }
                end = Math.Max(end, inside);
                at = inside; // the blocks of these pictures one by one
            }
        }
        catch (EndOfStreamException) { }
        return end > 0 ? end : null;
    }

    /// <summary>The list of contents stands at the end, with a checksum in the header: when it fits, the archive is there up to its end.</summary>
    private static long? SevenZipEnd(Reader r)
    {
        long begin = 32 + r.Long(12), size = r.Long(20), end = begin + size;
        if (begin < 32 || size < 0 || end < begin || end > r.Length) return null;
        if (size > 256 << 20) return end; // millions of files; nobody waits for that
        var sum = new Crc32();
        var part = new byte[4096];
        for (long at = begin; at < end;)
        {
            int n = (int)Math.Min(part.Length, end - at);
            for (int i = 0; i < n; i++) part[i] = r[at + i];
            sum.Append(part.AsSpan(0, n));
            at += n;
        }
        return size == 0 || sum.GetCurrentHashAsUInt32() == r.UInt(28) ? end : null;
    }

    private static long? Sqlite(Reader r)
    {
        int page = r.Big16(16);
        long pages = r.Big(28);
        return pages > 0 && (page == 1 || page >= 512 && (page & (page - 1)) == 0) ? pages * (page == 1 ? 65536 : page) : null;
    }
}
