using System.Buffers.Binary;

namespace Volt.Windows.Recovery;

/// <summary>
/// One pass over the free space that collects every trace of earlier files: records of an NTFS file table, folders of FAT
/// and exFAT, and beginnings of known file types. Quick formatting writes new, empty tables but leaves the old ones lying
/// in what is free space from then on.
/// </summary>
internal sealed class FreeSweep
{
    /// <summary>Clusters that begin like a file of a known type.</summary>
    public List<(long Cluster, string Format)> Starts { get; } = [];
    /// <summary>Clusters that hold folder entries of the present kind of file system.</summary>
    public List<long> Folders { get; } = [];
    /// <summary>Places on the volume that look like records of an NTFS file table, with the number inside.</summary>
    public List<(long Offset, uint Number)> Records { get; } = [];
    public List<(long Offset, uint Number)> LargeRecords { get; } = [];
    /// <summary>Places that look like lists of contents of NTFS folders, which name the folders inside.</summary>
    public List<long> Indexes { get; } = [];

    /// <summary>Indexes of films, see <see cref="FilmSearch"/>; in the order of the drive.</summary>
    public List<long> Films { get; } = [];

    /// <summary>Marks at the end of PDF documents, in the order of the drive. A remnant without its end was read on for 512 MB in search of one.</summary>
    public List<long> PdfEnds { get; } = [];

    /// <summary>
    /// Archives by the place where they begin, with the place behind their end. An archive names the length of all its parts only at
    /// its end, and the end tells how far back the beginning lies; from the front, a large part written in one go has no length.
    /// </summary>
    public Dictionary<long, long> Archives { get; } = [];

    // Traces whose clusters need not agree with the present ones. They are looked for in every sector.
    /// <summary>First clusters of FAT folders; a folder knows its own number.</summary>
    public List<(long Offset, uint Own)> FatFolders { get; } = [];
    /// <summary>Beginnings of FAT32 tables.</summary>
    public List<long> FatTables { get; } = [];
    /// <summary>Sectors that begin with entries of an exFAT folder.</summary>
    public List<long> ExFatFolders { get; } = [];
    public List<ExFatRoot> ExFatRoots { get; } = [];
    public List<long> ExFatTables { get; } = [];
    /// <summary>Beginnings of the table of capital letters, whose cluster the main folder of exFAT names.</summary>
    public List<long> ExFatLetters { get; } = [];
    /// <summary>Sectors that look like the header of a partition.</summary>
    public List<long> Volumes { get; } = [];
    /// <summary>Films of packets that begin with a table of contents, as nearly every whole one does and hardly any piece.</summary>
    public HashSet<long> Tables { get; } = [];
    /// <summary>Sectors that begin like a file of a known type.</summary>
    public List<(long Offset, string Format)> Heads { get; } = [];

    // Clusters that hold nothing but zeros, one bit each. An SSD that was told what is free returns zeros for nearly all of it.
    private readonly byte[] _empty;
    private readonly long _base, _clusters;
    private readonly int _cluster;

    private FreeSweep(LostVolume volume) => (_base, _clusters, _cluster, _empty) = (volume.ClusterBase, volume.Clusters, volume.Cluster, new byte[(volume.Clusters + 7) / 8]);

    /// <summary>True when this place was read and held only zeros.</summary>
    public bool IsEmpty(long offset, int bytes)
    {
        if (offset < _base) return false;
        for (long c = (offset - _base) / _cluster, last = (offset + bytes - 1 - _base) / _cluster; c <= last; c++) if (c >= _clusters || (_empty[c >> 3] & 1 << (int)(c & 7)) == 0) return false;
        return true;
    }

    /// <param name="Letters">Cluster of the table of capital letters.</param>
    /// <param name="MapBytes">Size of the map of free space: one bit per cluster.</param>
    public readonly record struct ExFatRoot(long Offset, uint Letters, long MapBytes);

    public int Found => Starts.Count + Folders.Count + Records.Count + LargeRecords.Count + FatFolders.Count + ExFatFolders.Count;

    /// <summary>The usual size of an NTFS record, and the one of drives that were formatted for very large files ("format /L").</summary>
    public const int Record = 1024, LargeRecord = 4096;
    private const int Sector = 512, ChunkBytes = 4 << 20, FrontBytes = 64 << 20;

    /// <summary>Share of the drive that was gone through, 0..1.</summary>
    public double Share { get; private set; } = 1;

    /// <param name="finish">Ends the reading early; what was found until then is kept.</param>
    public static FreeSweep Run(LostVolume volume, IBlockSource source, Action<double, int> progress, CancellationToken token, CancellationToken finish = default)
    {
        var sweep = new FreeSweep(volume);
        int cluster = volume.Cluster, per = Math.Max(1, ChunkBytes / cluster);
        var buffer = new byte[Math.Max(per * cluster, ChunkBytes)];
        // The tables of the present file system lie in front of the clusters; between them may be older remains.
        for (long at = 0; at < volume.ClusterBase; at += ChunkBytes)
        {
            token.ThrowIfCancellationRequested();
            var part = buffer.AsSpan(0, (int)Math.Min(ChunkBytes, volume.ClusterBase - at));
            source.Read(at, part);
            for (int s = 0; s + Sector <= part.Length; s += Sector) sweep.Trace(part[s..], at + s);
        }
        var seam = new byte[8];
        long behind = -1;
        for (long first = 0; first < volume.Clusters; first += per)
        {
            token.ThrowIfCancellationRequested();
            if (finish.IsCancellationRequested) { sweep.Share = (double)first / volume.Clusters; break; }
            progress((double)first / volume.Clusters, sweep.Found);
            int count = (int)Math.Min(per, volume.Clusters - first);
            long begin = volume.ClusterBase + first * cluster;
            // A new file system reserves the front for itself but does not write to all of it, and the older folders lie there.
            bool front = begin < FrontBytes, any = front;
            for (int i = 0; i < count && !any; i++) any = volume.IsFree(first + i);
            if (!any) continue;
            var chunk = buffer.AsSpan(0, count * cluster);
            source.Read(begin, chunk);
            FilmSearch.Collect(chunk, begin, sweep.Films);
            var mark = FileCheck.PdfEnd;
            // A mark may be cut in two where one piece of reading ends and the next begins.
            if (begin == behind)
            {
                chunk[..4].CopyTo(seam.AsSpan(4));
                if (seam.AsSpan().IndexOf(mark) is >= 0 and var cut) sweep.PdfEnds.Add(begin - 4 + cut);
                if (seam.AsSpan().IndexOf("PK\x05\x06"u8) is >= 0 and var cutZip) sweep.Archive(source, begin - 4 + cutZip);
            }
            for (int at = 0; chunk[at..].IndexOf(mark) is >= 0 and var next; at += next + mark.Length) sweep.PdfEnds.Add(begin + at + next);
            for (int at = 0; chunk[at..].IndexOf("PK\x05\x06"u8) is >= 0 and var next; at += next + 4) sweep.Archive(source, begin + at + next);
            chunk[^4..].CopyTo(seam);
            behind = begin + chunk.Length;
            for (int i = 0; i < count; i++)
            {
                bool free = volume.IsFree(first + i);
                if ((free || front) && !chunk.Slice(i * cluster, cluster).ContainsAnyExcept((byte)0))
                {
                    sweep._empty[(first + i) >> 3] |= (byte)(1 << (int)((first + i) & 7));
                    continue;
                }
                if (free || front) for (int s = 0; s + Sector <= cluster; s += Sector) sweep.Trace(chunk[(i * cluster + s)..], begin + (long)i * cluster + s);
                if (!free) continue;
                var data = chunk.Slice(i * cluster, cluster);
                if (FileCheck.Detect(data[..Math.Min(2048, data.Length)]) is { } format && FileCheck.Searchable.Contains(format)) sweep.Starts.Add((first + i, format));
                else if (volume.IsFolder(data, first + i)) sweep.Folders.Add(first + i);
            }
            for (long at = (begin + Record - 1) / Record * Record; at + Record <= begin + count * cluster; at += Record)
            {
                var data = buffer.AsSpan((int)(at - begin), Record);
                uint sign = BinaryPrimitives.ReadUInt32LittleEndian(data);
                if (sign == 0x58444E49 && volume.IsFree((at - volume.ClusterBase) / cluster)) sweep.Indexes.Add(at);
                if (sign == 0x454C4946 && BinaryPrimitives.ReadUInt32LittleEndian(data[28..]) is (Record or LargeRecord) and var size && volume.IsFree((at - volume.ClusterBase) / cluster))
                    (size == Record ? sweep.Records : sweep.LargeRecords).Add((at, BinaryPrimitives.ReadUInt32LittleEndian(data[44..])));
            }
        }
        return sweep;
    }

    /// <param name="at">Where the end record of an archive stands.</param>
    internal void Archive(IBlockSource source, long at)
    {
        const int before = 76; // the record of large archives (56 bytes) and the pointer to it (20) stand in front
        Span<byte> d = stackalloc byte[before + 22];
        int missing = (int)Math.Max(0, before - at);
        d[..missing].Clear();
        source.Read(at - before + missing, d[missing..]);
        var e = d[before..];
        long size = BinaryPrimitives.ReadUInt32LittleEndian(e[12..]), offset = BinaryPrimitives.ReadUInt32LittleEndian(e[16..]), front = at;
        if (BinaryPrimitives.ReadUInt32LittleEndian(d) == 0x06064B50 && BinaryPrimitives.ReadUInt32LittleEndian(d[56..]) == 0x07064B50)
            (size, offset, front) = (BinaryPrimitives.ReadInt64LittleEndian(d[40..]), BinaryPrimitives.ReadInt64LittleEndian(d[48..]), at - before);
        if (size <= 0 || offset <= 0 || size > front || offset > front - size) return;
        Archives[front - size - offset] = at + 22 + BinaryPrimitives.ReadUInt16LittleEndian(e[20..]);
    }

    /// <param name="d">From the sector on, up to the end of what was read.</param>
    private void Trace(ReadOnlySpan<byte> d, long offset)
    {
        ulong first = BinaryPrimitives.ReadUInt64LittleEndian(d);
        if (first == 0) return;
        if (first == 0x0003_0002_0001_0000 && BinaryPrimitives.ReadUInt64LittleEndian(d[8..]) == 0x0007_0006_0005_0004) { ExFatLetters.Add(offset); return; }
        if (first == 0xFFFFFFFF_FFFFFFF8) { ExFatTables.Add(offset); return; }
        if ((uint)first == 0x0FFFFFF8 && (first >> 32 & 0x03FFFFFF) == 0x03FFFFFF) { FatTables.Add(offset); return; }
        if (d[0] is 0xEB or 0xE9 && d[510] == 0x55 && d[511] == 0xAA && LostPartitions.Described(d[..Sector].ToArray()) is not null) { Volumes.Add(offset); return; }
        switch (d[0])
        {
            case (byte)'.':
                if (FatVolume.OwnCluster(d) is { } own) FatFolders.Add((offset, own));
                return;
            case 0x85 or 0x05 or 0xC0 or 0x40 or 0xC1 or 0x41:
                if (ExFatVolume.HoldsEntries(d)) { ExFatFolders.Add(offset); return; }
                break;
            case 0x83 or 0x03 or 0x81:
                if (ExFatVolume.RootAt(d, offset) is { } root) { ExFatRoots.Add(root); return; }
                break;
        }
        if (FileCheck.Detect(d[..Math.Min(2048, d.Length)]) is { } format && FileCheck.Searchable.Contains(format))
        {
            Heads.Add((offset, format));
            if (format == "ts" && PacketFilms.Table(d)) Tables.Add(offset);
        }
    }
}
