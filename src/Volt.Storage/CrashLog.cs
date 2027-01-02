using System.Text;
using Volt.Core.Analysis;
using Volt.Core.Model;

namespace Volt.Storage;

/// <summary>
/// The newest seconds of a recording, written through to the drive at once, so that they outlive a blue screen or a power
/// cut. The database keeps every sensor in a place of its own: storing a single second there rewrites hundreds of pages, so
/// it gets its data in large batches, and until then this small file holds them. It is used over and over from the start.
/// </summary>
internal sealed class CrashLog : IDisposable
{
    /// <param name="FirstSeq">Number of the first frame within the recording.</param>
    /// <param name="OffsetBase">Start of the recording on the sampler's time axis.</param>
    public sealed record Batch(int FirstSeq, long OffsetBase, List<Frame> Frames, List<VoltDatabase.PresentRow> Presents, List<ActivitySample> Activity);

    private const int HeaderBytes = 20, GrowBytes = 256 << 10;
    private readonly FileStream _file;
    private readonly MemoryStream _block = new();
    private long _serial;

    public static string PathFor(string directory, long session) => Path.Combine(directory, $"recording-{session}.log");

    /// <summary>
    /// Whether Volt made this file. People may choose a folder of their own for the data, and a "recording-notes.log" or the log of
    /// another program in it was deleted at the next start. Volt's own have a number, and whole steps of room or nothing in them.
    /// </summary>
    public static bool IsOurs(string path)
    {
        if (!long.TryParse(Path.GetFileNameWithoutExtension(path)["recording-".Length..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _)) return false;
        try { return new FileInfo(path).Length % GrowBytes == 0; }
        catch (IOException) { return false; }
    }

    public CrashLog(string path)
    {
        // In a folder people have chosen, a file of theirs may have this name. The recording then goes on without this safety.
        if (File.Exists(path) && !IsOurs(path)) throw new IOException("not ours: " + path);
        // Others may read, but not open it as their own: that tells a running recording from an abandoned one.
        _file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1);
        FilePath = path;
    }

    public string FilePath { get; }

    public void Append(Batch b)
    {
        _block.SetLength(HeaderBytes);
        _block.Position = HeaderBytes;
        using (var w = new BinaryWriter(_block, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(b.FirstSeq); w.Write(b.OffsetBase);
            w.Write(b.Frames.Count);
            foreach (var f in b.Frames)
            {
                w.Write(f.Utc.Ticks); w.Write(f.OffsetMs); w.Write(f.Readings.Count());
                foreach (var r in f.Readings) { w.Write((ushort)r.MetricIndex); w.Write((byte)r.Status); w.Write(r.Value); }
            }
            w.Write(b.Presents.Count);
            foreach (var p in b.Presents) { w.Write(p.OffsetMs); w.Write(p.FrameMs); w.Write(p.GpuMs); w.Write(p.LatencyMs); w.Write(p.CpuMs); }
            w.Write(b.Activity.Count);
            foreach (var a in b.Activity)
            {
                w.Write(a.OffsetMs); w.Write(a.SpanMs); w.Write(a.GameCpu); w.Write(a.GameThread); w.Write(a.GameFaults); w.Write(a.GameReadBytes);
                w.Write(a.OtherCpu); w.Write(a.TopName); w.Write(a.TopCpu);
            }
        }
        int length = (int)_block.Length;
        var data = _block.GetBuffer();
        BitConverter.TryWriteBytes(data.AsSpan(0), length);
        BitConverter.TryWriteBytes(data.AsSpan(4), ++_serial);
        BitConverter.TryWriteBytes(data.AsSpan(12), Checksum(data.AsSpan(4, 8), data.AsSpan(HeaderBytes, length - HeaderBytes)));
        // Growing in larger steps: then most writes change only the content and not the size of the file.
        if (_file.Position + length > _file.Length) _file.SetLength((_file.Position + length + GrowBytes) / GrowBytes * GrowBytes);
        _file.Write(data, 0, length);
        _file.Flush(flushToDisk: true);
    }

    /// <summary>The database has everything now; the next batch begins at the front again.</summary>
    public void Reset() => _file.Position = 0;

    /// <summary>
    /// All complete batches of an abandoned file, in order. Reading ends at the first damaged one, and at leftovers of an
    /// earlier round, which carry lower numbers.
    /// </summary>
    public static List<Batch> Read(FileStream file)
    {
        var list = new List<Batch>();
        var data = new byte[file.Length];
        file.Position = 0;
        file.ReadExactly(data);
        long expected = -1;
        for (int at = 0; at + HeaderBytes <= data.Length;)
        {
            int length = BitConverter.ToInt32(data, at);
            if (length <= HeaderBytes || length > data.Length - at) break;
            long serial = BitConverter.ToInt64(data, at + 4);
            if (expected >= 0 && serial != expected || BitConverter.ToUInt64(data, at + 12) != Checksum(data.AsSpan(at + 4, 8), data.AsSpan(at + HeaderBytes, length - HeaderBytes))) break;
            expected = serial + 1;
            using var r = new BinaryReader(new MemoryStream(data, at + HeaderBytes, length - HeaderBytes), Encoding.UTF8);
            var b = new Batch(r.ReadInt32(), r.ReadInt64(), [], [], []);
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                var utc = new DateTime(r.ReadInt64(), DateTimeKind.Utc);
                long offset = r.ReadInt64();
                var readings = new Reading[r.ReadInt32()];
                for (int i = 0; i < readings.Length; i++) { int metric = r.ReadUInt16(); var status = (SampleStatus)r.ReadByte(); readings[i] = new Reading(metric, r.ReadDouble(), status); }
                b.Frames.Add(new Frame { Utc = utc, OffsetMs = offset, Readings = readings });
            }
            for (int n = r.ReadInt32(); n > 0; n--) b.Presents.Add(new(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble()));
            for (int n = r.ReadInt32(); n > 0; n--) b.Activity.Add(new(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadInt64(), r.ReadInt64(), r.ReadDouble(), r.ReadString(), r.ReadDouble()));
            list.Add(b);
            at += length;
        }
        return list;
    }

    /// <summary>FNV-1a over both parts.</summary>
    private static ulong Checksum(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        ulong h = 14695981039346656037UL;
        foreach (byte x in a) h = (h ^ x) * 1099511628211UL;
        foreach (byte x in b) h = (h ^ x) * 1099511628211UL;
        return h;
    }

    public void Delete()
    {
        Dispose();
        try { File.Delete(FilePath); } catch (IOException) { /* removed at the next start */ } catch (UnauthorizedAccessException) { }
    }

    public void Dispose() => _file.Dispose();
}
