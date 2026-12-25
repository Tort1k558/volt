using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Inventory;

/// <summary>
/// Reads the file table of an NTFS drive (the MFT) directly instead of walking the folders. Read-only; needs
/// administrator rights and works only for whole drives. A file with several names (hard links) is counted once, and
/// NTFS's own files are visible, so the sum is close to what the drive really has in use.
/// </summary>
public static unsafe class MftScanner
{
    private const int RootRecord = 5, BadClusters = 8, ChunkBytes = 4 << 20;
    private const uint AttrStandard = 0x10, AttrList = 0x20, AttrName = 0x30, AttrData = 0x80, AttrIndex = 0xA0, AttrBitmap = 0xB0;

    internal readonly record struct Run(long Lcn, long Clusters);
    private readonly record struct Extra(int Base, long Size, int Parent, string? Name);

    public static bool Supports(string root)
    {
        try
        {
            string full = System.IO.Path.GetFullPath(root);
            return Environment.IsPrivilegedProcess && full.Length == 3 && full[1] == ':' && new DriveInfo(full) is { IsReady: true, DriveFormat: "NTFS" };
        }
        catch (Exception) { return false; }
    }

    private sealed class Volume : IDisposable
    {
        public required SafeFileHandle Handle { get; init; }
        public int Sector, Cluster, Record;
        public long MftBytes, MftStart;
        public void Dispose() => Handle.Dispose();
        /// <summary>A drive with moving heads loses most of its speed when it has to jump.</summary>
        public bool Rotating()
        {
            uint* query = stackalloc uint[3] { 7, 0, 0 }; // seek penalty
            byte* answer = stackalloc byte[12];
            return DeviceIoControl(Handle, 0x002D1400, query, 12, answer, 12, out uint got, IntPtr.Zero) && got >= 9 && answer[8] != 0;
        }
        public void Read(long offset, Span<byte> buffer)
        {
            for (int done = 0; done < buffer.Length;)
            {
                int n = RandomAccess.Read(Handle, buffer[done..], offset + done);
                if (n <= 0) throw new IOException("The drive returned no data.");
                done += n;
            }
        }
    }

    public static SpaceReport Scan(string root, CancellationToken token, IProgress<SpaceProgress>? progress = null, Action<string>? log = null)
    {
        token.ThrowIfCancellationRequested();
        var clock = Stopwatch.StartNew();
        root = System.IO.Path.GetFullPath(root);
        using var volume = Open(root);
        var (runs, used) = MftRuns(volume);
        long covered = runs.Sum(r => r.Clusters) * volume.Cluster;
        if (covered < volume.MftBytes) throw new IOException("The file table could not be located completely.");

        int records = checked((int)(volume.MftBytes / volume.Record));
        var parent = new int[records];
        var size = new long[records];
        var activity = new long[records];
        var kind = new byte[records]; // 0 = unused, 1 = file, 2 = folder
        var names = new string?[records];
        var extras = new ConcurrentBag<Extra>();
        int broken = 0;
        long seen = 0, bytes = 0, lastReport = Stopwatch.GetTimestamp();

        // The table never shrinks: after many deletions most of it can be empty, so only pieces with used records are read.
        bool Used(int first, int count)
        {
            if (used is null) return true;
            int from = first / 8, to = Math.Min(used.Length, (first + count + 7) / 8);
            return from < to && used.AsSpan(from, to - from).ContainsAnyExcept((byte)0);
        }
        bool rotating = volume.Rotating();
        int piece = rotating ? 1 << 20 : 256 << 10;

        // Pieces of the table in the order of record numbers.
        var chunks = new List<(long Offset, int Bytes, int First)>();
        long position = 0;
        foreach (var run in runs)
            for (long at = 0, length = run.Clusters * volume.Cluster; at < length && position < volume.MftBytes;)
            {
                int take = (int)Math.Min(Math.Min(piece, length - at), volume.MftBytes - position);
                take -= take % volume.Record;
                if (take <= 0) throw new IOException("A record of the file table is split between two places.");
                if (Used((int)(position / volume.Record), take / volume.Record)) chunks.Add((run.Lcn * volume.Cluster + at, take, (int)(position / volume.Record)));
                at += take;
                position += take;
            }

        // Neighbouring pieces are read together.
        var merged = new List<(long Offset, int Bytes, int First)>();
        foreach (var c in chunks)
            if (merged.Count > 0 && merged[^1] is var m && m.Offset + m.Bytes == c.Offset && m.First + m.Bytes / volume.Record == c.First && m.Bytes + c.Bytes <= ChunkBytes) merged[^1] = m with { Bytes = m.Bytes + c.Bytes };
            else merged.Add(c);

        // One handle for all threads: each further opening of the volume makes Windows empty its caches.
        using var together = rotating ? volume : Open(root, overlapped: true);
        Parallel.ForEach(Partitioner.Create(merged, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = rotating ? 1 : Math.Clamp(Environment.ProcessorCount * 2 / 3, 1, 8) },
            () => new byte[ChunkBytes], (chunk, _, own) =>
            {
                var data = own.AsSpan(0, chunk.Bytes);
                together.Read(chunk.Offset, data);
                long files = 0, sum = 0;
                for (int i = 0, r = chunk.First; i < chunk.Bytes; i += volume.Record, r++)
                {
                    var record = data.Slice(i, volume.Record);
                    if (BinaryPrimitives.ReadUInt32LittleEndian(record) != 0x454C4946) continue; // "FILE"
                    ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(record[22..]);
                    if ((flags & 1) == 0) continue;
                    if (!Repair(record, volume.Sector)) { Interlocked.Increment(ref broken); continue; }
                    long owner = BinaryPrimitives.ReadInt64LittleEndian(record[32..]) & 0xFFFFFFFFFFFF;
                    var parsed = Parse(record, (flags & 2) != 0);
                    if (owner != 0) { if (owner < records) extras.Add(new((int)owner, parsed.Size, parsed.Parent, parsed.Name)); continue; }
                    parent[r] = parsed.Parent;
                    size[r] = r == BadClusters ? 0 : parsed.Size;
                    activity[r] = parsed.Activity;
                    names[r] = parsed.Name;
                    kind[r] = (byte)((flags & 2) != 0 ? 2 : 1);
                    if (kind[r] == 1) { files++; sum += size[r]; }
                }
                Interlocked.Add(ref seen, files);
                Interlocked.Add(ref bytes, sum);
                long last = Interlocked.Read(ref lastReport), now = Stopwatch.GetTimestamp();
                if (progress is not null && now - last > Stopwatch.Frequency / 5 && Interlocked.CompareExchange(ref lastReport, now, last) == last)
                    progress.Report(new(Interlocked.Read(ref seen), Interlocked.Read(ref bytes), 0));
                return own;
            }, _ => { });

        log?.Invoke($"table {volume.MftBytes >> 20} MB in {runs.Count} places, read {merged.Sum(m => (long)m.Bytes) >> 20} MB in {merged.Count} pieces, {clock.ElapsedMilliseconds} ms{(rotating ? ", hard disk" : "")}{(used is null ? ", no map" : "")}");

        // Large or fragmented files continue in further records.
        foreach (var e in extras)
        {
            if (e.Base != BadClusters) size[e.Base] += e.Size;
            if (names[e.Base] is null && e.Name is not null) { names[e.Base] = e.Name; parent[e.Base] = e.Parent; }
        }
        token.ThrowIfCancellationRequested();
        return Build(root, parent, size, activity, kind, names, broken, token);
    }

    private static SpaceReport Build(string root, int[] parent, long[] size, long[] activity, byte[] kind, string?[] names, int skipped, CancellationToken token)
    {
        int n = parent.Length;
        // Children of every folder as linked lists.
        var head = new int[n];
        var next = new int[n];
        Array.Fill(head, -1);
        for (int r = 0; r < n; r++)
        {
            if (kind[r] == 0 || r == RootRecord) continue;
            int p = parent[r];
            if (names[r] is null || p <= 0 || p >= n || kind[p] != 2) { skipped++; continue; }
            next[r] = head[p];
            head[p] = r;
        }
        // Parents before children; walked backwards every folder is complete when its turn comes.
        var order = new List<int> { RootRecord };
        for (int i = 0; i < order.Count; i++)
            for (int c = head[order[i]]; c >= 0; c = next[c]) if (kind[c] == 2) order.Add(c);

        var total = new long[n];
        var count = new long[n];
        var folders = new SpaceNode?[n];
        SpaceNode? tree = null;
        for (int i = order.Count - 1; i >= 0; i--)
        {
            if ((i & 0xFFFF) == 0) token.ThrowIfCancellationRequested();
            int f = order[i];
            // The list of contents of the folder itself is part of what lies in it.
            long sum = size[f], files = 0, small = size[f], newest = 0;
            bool complete = true;
            var children = new List<SpaceNode>();
            for (int c = head[f]; c >= 0; c = next[c])
            {
                bool folder = kind[c] == 2;
                long b = folder ? total[c] : size[c];
                long k = folder ? count[c] : 1;
                sum += b;
                files += k;
                if (activity[c] > newest) newest = activity[c];
                if (activity[c] == 0 && k > 0) complete = false;
                if (b < DiskUsage.MiB) { small += b; continue; }
                children.Add(folder ? folders[c]! : new SpaceNode { Name = names[c]!, Bytes = b, Files = 1, ActivityUtc = Time(activity[c]) });
                folders[c] = null;
            }
            total[f] = sum;
            count[f] = files;
            activity[f] = complete ? newest : 0;
            if (sum < DiskUsage.MiB && f != RootRecord) continue;
            children.Sort(static (a, b) => b.Bytes.CompareTo(a.Bytes));
            children.TrimExcess();
            var node = new SpaceNode { Name = f == RootRecord ? root : names[f]!, Folder = true, Bytes = sum, Files = files, Children = children, SmallBytes = small, ActivityUtc = Time(activity[f]) };
            foreach (var child in children) child.Parent = node;
            folders[f] = node;
            if (f == RootRecord) tree = node;
        }
        return new(new(count[RootRecord], total[RootRecord], skipped), tree!, DateTime.UtcNow) { FromTable = true };
    }

    private static DateTime? Time(long fileTime) => fileTime > 0 && fileTime < DateTime.MaxValue.ToFileTimeUtc() ? DateTime.FromFileTimeUtc(fileTime) : null;

    /// <summary>
    /// The last two bytes of every sector are kept in the record's header; a mismatch means the record was being written.
    /// </summary>
    internal static bool Repair(Span<byte> record, int sector)
    {
        int offset = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]), count = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);
        if (count < 2 || offset + count * 2 > record.Length || (count - 1) * sector > record.Length) return false;
        ushort mark = BinaryPrimitives.ReadUInt16LittleEndian(record[offset..]);
        for (int i = 1; i < count; i++)
        {
            var end = record.Slice(i * sector - 2, 2);
            if (BinaryPrimitives.ReadUInt16LittleEndian(end) != mark) return false;
            record.Slice(offset + i * 2, 2).CopyTo(end);
        }
        return true;
    }

    /// <summary>Space taken by all data streams or by the list of contents of a folder, the first long name with its folder, and the newest date.</summary>
    internal static (long Size, int Parent, string? Name, long Activity) Parse(ReadOnlySpan<byte> record, bool folder)
    {
        long size = 0, activity = 0;
        int parent = -1;
        // Continued in other records, or itself a continuation: the size here is not the whole size.
        bool partOnly = (BinaryPrimitives.ReadInt64LittleEndian(record[32..]) & 0xFFFFFFFFFFFF) != 0;
        ReadOnlySpan<byte> name = default;
        for (int at = BinaryPrimitives.ReadUInt16LittleEndian(record[20..]); at + 24 <= record.Length;)
        {
            var a = record[at..];
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(a);
            int length = BinaryPrimitives.ReadInt32LittleEndian(a[4..]);
            if (type == uint.MaxValue || length < 24 || length > a.Length) break;
            a = a[..length];
            bool resident = a[8] == 0;
            if (type == AttrStandard && resident)
            {
                var v = Value(a);
                if (v.Length >= 32)
                    activity = FileDates.Newest(BinaryPrimitives.ReadInt64LittleEndian(v), BinaryPrimitives.ReadInt64LittleEndian(v[8..]), BinaryPrimitives.ReadInt64LittleEndian(v[24..]), DateTime.UtcNow.ToFileTimeUtc());
            }
            else if (type == AttrList) partOnly = true;
            else if (type == AttrName && resident)
            {
                var v = Value(a);
                // Name space 2 = short 8.3 name, which always has a long one next to it.
                if (v.Length >= 66 && v[65] != 2 && name.IsEmpty && v.Length >= 66 + v[64] * 2)
                {
                    parent = (int)Math.Min(int.MaxValue, BinaryPrimitives.ReadInt64LittleEndian(v) & 0xFFFFFFFFFFFF);
                    name = v.Slice(66, v[64] * 2);
                }
            }
            // What is resident lies in the table itself. Only the first piece of a stream carries its sizes.
            else if (type is AttrData or AttrIndex && !resident && length >= 64 && BinaryPrimitives.ReadInt64LittleEndian(a[16..]) == 0)
            {
                bool partial = (BinaryPrimitives.ReadUInt16LittleEndian(a[12..]) & 0x80FF) != 0; // compressed or sparse
                size += BinaryPrimitives.ReadInt64LittleEndian(a[(partial && length >= 72 ? 64 : 40)..]);
            }
            at += length;
        }
        return (size, parent, name.IsEmpty ? null : folder || partOnly || size >= DiskUsage.MiB ? Encoding.Unicode.GetString(name) : "", activity);
    }

    private static ReadOnlySpan<byte> Value(ReadOnlySpan<byte> a)
    {
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(a[16..]);
        int offset = BinaryPrimitives.ReadUInt16LittleEndian(a[20..]);
        return offset + length <= a.Length ? a.Slice(offset, (int)length) : default;
    }

    /// <summary>Places of a non-resident attribute on the drive.</summary>
    internal static List<Run> Runs(ReadOnlySpan<byte> attribute)
    {
        var list = new List<Run>();
        long lcn = 0;
        for (int i = BinaryPrimitives.ReadUInt16LittleEndian(attribute[32..]); i < attribute.Length && attribute[i] != 0;)
        {
            int lengthBytes = attribute[i] & 15, offsetBytes = attribute[i] >> 4;
            if (i + 1 + lengthBytes + offsetBytes > attribute.Length || lengthBytes == 0) break;
            long length = 0, delta = 0;
            for (int k = 0; k < lengthBytes; k++) length |= (long)attribute[i + 1 + k] << (8 * k);
            for (int k = 0; k < offsetBytes; k++) delta |= (long)attribute[i + 1 + lengthBytes + k] << (8 * k);
            if (offsetBytes is > 0 and < 8 && (attribute[i + lengthBytes + offsetBytes] & 0x80) != 0) delta |= -1L << (8 * offsetBytes);
            lcn += delta;
            list.Add(new(offsetBytes == 0 ? -1 : lcn, length));
            i += 1 + lengthBytes + offsetBytes;
        }
        return list;
    }

    private static byte[] Content(Volume volume, byte[] attribute)
    {
        if (attribute[8] == 0) return Value(attribute).ToArray();
        using var stream = new MemoryStream();
        foreach (var r in Runs(attribute))
        {
            var part = new byte[r.Clusters * volume.Cluster];
            volume.Read(r.Lcn * volume.Cluster, part);
            stream.Write(part);
        }
        return stream.ToArray();
    }

    /// <summary>Where the table lies and which of its records are used (null when that is not known).</summary>
    private static (List<Run> Runs, byte[]? Used) MftRuns(Volume volume)
    {
        var record = new byte[volume.Record];
        volume.Read(volume.MftStart * volume.Cluster, record);
        if (!Repair(record, volume.Sector)) throw new IOException("The file table is being changed.");
        var runs = new List<Run>();
        byte[]? list = null, used = null;
        foreach (var (type, attribute) in Attributes(record))
        {
            if (type == AttrBitmap) used = Content(volume, attribute);
            if (type == AttrData && attribute[8] != 0 && attribute[9] == 0) runs.AddRange(Runs(attribute));
            else if (type == AttrList)
            {
                list = Content(volume, attribute);
                if (attribute[8] != 0) list = list[..(int)Math.Min(list.Length, BinaryPrimitives.ReadInt64LittleEndian(attribute.AsSpan(48)))];
            }
        }
        if (list is null) return (runs, used);

        // A fragmented table describes its further pieces in records that lie in the pieces already known.
        var seen = new HashSet<long>();
        for (int at = 0; at + 26 <= list.Length;)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(list.AsSpan(at));
            int length = BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(at + 4));
            long number = BinaryPrimitives.ReadInt64LittleEndian(list.AsSpan(at + 16)) & 0xFFFFFFFFFFFF;
            if (length < 26) break;
            at += length;
            // Entries are ordered by type, so all pieces of the table are known before its map of used records is read.
            if (type is not (AttrData or AttrBitmap) || number == 0 || !seen.Add(number * 2 + (type == AttrBitmap ? 1 : 0))) continue;
            long offset = number * volume.Record;
            foreach (var r in runs)
            {
                long size = r.Clusters * volume.Cluster;
                if (offset >= size) { offset -= size; continue; }
                var more = new byte[volume.Record];
                volume.Read(r.Lcn * volume.Cluster + offset, more);
                if (!Repair(more, volume.Sector)) throw new IOException("The file table is being changed.");
                foreach (var (t, attribute) in Attributes(more))
                {
                    if (t != type) continue;
                    if (t == AttrData) { if (attribute[8] != 0) runs.AddRange(Runs(attribute)); }
                    else used = [.. used ?? [], .. Content(volume, attribute)];
                    break;
                }
                break;
            }
        }
        return (runs, used);
    }

    private static List<(uint Type, byte[] Attribute)> Attributes(byte[] record)
    {
        var result = new List<(uint, byte[])>();
        for (int at = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(20)); at + 24 <= record.Length;)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(at));
            int length = BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(at + 4));
            if (type == uint.MaxValue || length < 24 || at + length > record.Length) break;
            result.Add((type, record[at..(at + length)]));
            at += length;
        }
        return result;
    }

    /// <param name="overlapped">Many reads at the same time; such a handle is for reading only.</param>
    private static Volume Open(string root, bool overlapped = false)
    {
        var handle = CreateFile($@"\\.\{root[0]}:", 0x80000000, 7, IntPtr.Zero, 3, overlapped ? 0x40000000u : 0, IntPtr.Zero);
        if (handle.IsInvalid) { int error = Marshal.GetLastWin32Error(); handle.Dispose(); throw new IOException($"The drive could not be opened (error {error})."); }
        if (overlapped) return new Volume { Handle = handle };
        byte* data = stackalloc byte[96];
        if (!DeviceIoControl(handle, 0x00090064, null, 0, data, 96, out _, IntPtr.Zero))
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new IOException($"The drive did not describe its file table (error {error}).");
        }
        var volume = new Volume { Handle = handle, Sector = *(int*)(data + 40), Cluster = *(int*)(data + 44), Record = *(int*)(data + 48), MftBytes = *(long*)(data + 56), MftStart = *(long*)(data + 64) };
        // The header protects 512-byte pieces also on drives with larger sectors.
        volume.Sector = Math.Min(volume.Sector, 512);
        return volume;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint returned, IntPtr overlapped);
}
