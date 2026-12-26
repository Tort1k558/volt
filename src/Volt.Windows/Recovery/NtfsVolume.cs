using System.Buffers.Binary;
using System.Text;
using Volt.Windows.Inventory;

namespace Volt.Windows.Recovery;

/// <summary>What a file system knows about its free space and the files it has deleted.</summary>
internal abstract class LostVolume(IBlockSource source)
{
    protected IBlockSource Source { get; } = source;
    internal IBlockSource Bytes => Source;
    /// <summary>Leave out files of Windows and programs (caches, temporary files, updates); they are counted in <see cref="Hidden"/>.</summary>
    public bool OnlyPersonal { get; set; }
    public int Hidden { get; protected set; }
    /// <summary>List existing files as well: Windows cannot open this volume.</summary>
    public bool AlsoExisting { get; set; }
    /// <summary>Set after going through the whole drive: where indexes of films lie.</summary>
    internal List<long>? FilmIndexes { get; set; }
    /// <summary>Told how far putting films together has come; it may take the longest part of the quick search.</summary>
    internal Action<double>? OnFilms { get; set; }
    /// <summary>How long that may take; null = as long as is sensible for the kind of search.</summary>
    internal TimeSpan? FilmPatience { get; set; }
    /// <summary>Films in pieces for which there was no time.</summary>
    public int FilmsLeft { get; protected set; }

    private static readonly string[] SystemRoots = ["Windows", "Windows.old", "ProgramData", "Program Files", "Program Files (x86)", "System Volume Information", "$Extend", "$WinREAgent", "$WINDOWS.~BT", "Recovery", "PerfLogs"];
    private static readonly string[] SystemParts = ["\\AppData\\", "\\node_modules\\", "\\.git\\", "\\__pycache__\\", "\\.vs\\", "\\.cache\\", "\\.nuget\\", "\\obj\\", "\\Temp\\", "\\shadercache\\",
        "\\site-packages\\", "\\dist-packages\\", "\\.venv\\", "\\.gradle\\", "\\.m2\\", "\\.pnpm-store\\", "\\.yarn\\"];

    /// <summary>Files nobody has made by hand.</summary>
    internal static bool IsSystem(string folder, string name)
    {
        if (IsSystemAnywhere(folder, name)) return true;
        int cut = folder.IndexOf('\\');
        var first = cut < 0 ? folder.AsSpan() : folder.AsSpan(0, cut);
        foreach (string s in SystemRoots) if (first.Equals(s, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>True whatever the beginning of the path is; it may still be unknown.</summary>
    internal static bool IsSystemAnywhere(string folder, string name)
    {
        if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".etl", StringComparison.OrdinalIgnoreCase)) return true;
        string whole = "\\" + folder + "\\";
        foreach (string s in SystemParts) if (whole.Contains(s, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    public abstract int Cluster { get; }
    /// <summary>Offset of the first cluster on the volume.</summary>
    public abstract long ClusterBase { get; }
    public abstract long Clusters { get; }
    public abstract bool IsFree(long cluster);
    /// <summary>Records of the file table that are damaged; their files are missing from it.</summary>
    public virtual int BrokenRecords { get => 0; protected set { } }
    /// <summary>While true, space that is marked as in use but belongs to nobody counts as free.</summary>
    public bool SearchUnclaimed { get; set; }
    public virtual void FindUnclaimed(CancellationToken token) { }
    /// <summary>Walks through the existing folders, repairs in memory what can be concluded, and notes what is damaged.</summary>
    public virtual void Inspect(CancellationToken token) { }
    /// <summary>The table of clusters is damaged: Windows shows the files, but cannot read them properly.</summary>
    public bool TableDamaged { get; protected set; }
    /// <summary>Folders whose list of contents is gone.</summary>
    public int BrokenFolders { get; protected set; }
    /// <summary>The main folder is gone: without reading everything nothing would be found.</summary>
    public bool MustSearch { get; protected set; }
    /// <summary>Lists of contents of folders found while everything was read.</summary>
    public IReadOnlyList<long> StrayIndexes { get; set; } = [];
    /// <summary>Gives files found by content their names back, where that is certain. Returns how many.</summary>
    public virtual int NameFound(List<LostFile> found) => 0;
    public abstract List<LostFile> Deleted(Action<double> progress, CancellationToken token);
    /// <summary>Folders found in free space; those that no other folder leads to are searched as well.</summary>
    public IReadOnlyList<long> Stray { get; set; } = [];
    /// <summary>Whether a free cluster holds entries of a folder of this file system.</summary>
    public virtual bool IsFolder(ReadOnlySpan<byte> data, long cluster) => false;
    /// <summary>The name of a folder stood in the main folder, which formatting has emptied.</summary>
    protected static string Nameless(int number) => $"Folder {number:000}";

    /// <summary>Bytes of an extent that belong to existing files now.</summary>
    public long Occupied(Extent e)
    {
        if (e.Offset < 0) return 0;
        long used = 0;
        for (long c = (e.Offset - ClusterBase) / Cluster, end = (e.Offset - ClusterBase + e.Length + Cluster - 1) / Cluster; c < end; c++) if (!IsFree(c)) used += Cluster;
        return Math.Min(used, e.Length);
    }

    public static LostVolume Open(IBlockSource source)
    {
        var boot = new byte[512];
        source.Read(0, boot);
        if (LockedVolumeException.Begins(boot)) throw new LockedVolumeException();
        string name = Encoding.ASCII.GetString(boot, 3, 8);
        if (name == "NTFS    ") return new NtfsVolume(source, boot);
        if (name == "EXFAT   ") return new ExFatVolume(source, boot, trusted: true);
        if (boot[510] == 0x55 && boot[511] == 0xAA && FatVolume.Looks(boot)) return new FatVolume(source, boot);
        throw new NotSupportedException("This file system is not supported.");
    }
}

/// <summary>
/// NTFS keeps the record of a deleted file (name, folder, dates, places on the drive) until it needs the record for a new
/// file. That makes it the best case: names and fragmented files come back exactly.
/// </summary>
internal sealed class NtfsVolume : LostVolume
{
    private const long RecordMask = 0xFFFFFFFFFFFF;
    private const int Root = 5;
    private readonly int _record;
    private readonly List<Extent> _table;
    private readonly byte[] _bitmap;

    private sealed class Piece { public long Vcn; public List<MftScanner.Run> Runs = []; }
    private sealed class Entry
    {
        public bool Used;
        public string? Name; public long Parent, Created, Modified, Changed; public long Change;
        public byte[]? Resident; public long Size = -1, Valid; public ushort DataFlags; public int UnitShift;
        public List<Piece> Pieces = []; public bool HasList; public int NameSpace = 9;
    }

    public override int Cluster { get; }
    public override long ClusterBase => 0;
    public override long Clusters { get; }
    /// <summary>Sequence number of every existing file by record number, 0 = none; filled by reading the table.</summary>
    public PagedMap<ushort> Existing { get; } = new();

    public NtfsVolume(IBlockSource source, byte[] boot) : base(source)
    {
        int sector = BinaryPrimitives.ReadUInt16LittleEndian(boot.AsSpan(11)), per = boot[13];
        Cluster = sector * (per > 128 ? 1 << (256 - per) : per);
        sbyte size = (sbyte)boot[64];
        _record = size > 0 ? size * Cluster : 1 << -size;
        if (Cluster is < 512 or > 2 << 20 || _record is < 512 or > 65536) throw new IOException("The file system header is damaged.");
        Clusters = BinaryPrimitives.ReadInt64LittleEndian(boot.AsSpan(40)) * sector / Cluster;

        var first = new byte[_record];
        source.Read(BinaryPrimitives.ReadInt64LittleEndian(boot.AsSpan(48)) * Cluster, first);
        if (!Valid(first))
        {
            // NTFS keeps a second copy of the first records elsewhere. Without it everything would have to be read for one
            // damaged sector. Windows does not open such a drive, so all files are listed.
            first = new byte[_record];
            source.Read(BinaryPrimitives.ReadInt64LittleEndian(boot.AsSpan(56)) * Cluster, first);
            if (!Valid(first)) throw new IOException("The file table could not be read.");
            AlsoExisting = true;
        }
        var own = new Entry();
        Parse(first, own);
        _table = Extents(own.Pieces);
        // A table in many pieces describes the later ones in records that lie in the earlier ones.
        if (own.HasList)
            for (int pass = 0, known = -1; pass < 32 && known != own.Pieces.Count; pass++)
            {
                known = own.Pieces.Count;
                long limit = Math.Min(4096, _table.Sum(e => e.Length) / _record);
                for (int r = 1; r < limit; r++)
                {
                    var record = Record(r);
                    if (record is null || (BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(32)) & RecordMask) != 0 || BinaryPrimitives.ReadInt64LittleEndian(record.AsSpan(32)) == 0) continue;
                    var more = new Entry();
                    Parse(record, more);
                    foreach (var p in more.Pieces) if (own.Pieces.All(x => x.Vcn != p.Vcn)) own.Pieces.Add(p);
                }
                _table = Extents(own.Pieces);
            }
        TableBytes = own.Size;
        _inUse = RecordsInUse(first);
        if (_table.Count == 0) throw new IOException("The file table could not be read.");

        var map = new Entry();
        _bitmap = new byte[(Clusters + 7) / 8];
        // Without the map nothing is known to be in use; the files themselves can still be found.
        if (Record(6) is not { } bitmap) { AlsoExisting = true; return; }
        Parse(bitmap, map);
        new ExtentStream(source, Extents(map.Pieces), Math.Max(map.Size, _bitmap.Length)).ReadExactly(_bitmap);
    }

    /// <summary>
    /// The file table from before the drive was formatted, put together from its records in free space. Null when there is
    /// none, or when its files do not lie where it says (then it belonged to something else, for example a virtual disk).
    /// </summary>
    internal static NtfsVolume? Former(IBlockSource source, IReadOnlyList<(long Offset, uint Number)> records, IReadOnlyList<long> indexes)
    {
        // Within a piece of a table the numbers count up with the place. Single matches are data that looks similar.
        var pieces = records.GroupBy(r => r.Offset - (long)r.Number * FreeSweep.Record).ToDictionary(g => g.Key, g => g.Count());
        var best = new Dictionary<uint, (long Offset, int Weight)>();
        foreach (var (offset, number) in records)
        {
            int weight = pieces[offset - (long)number * FreeSweep.Record];
            if (weight >= 4 && number < 200_000_000 && (!best.TryGetValue(number, out var other) || other.Weight < weight)) best[number] = (offset, weight);
        }
        if (best.Count == 0) return null;

        var table = new List<Extent>();
        long next = 0;
        foreach (var (number, place) in best.OrderBy(b => b.Key))
        {
            if (number > next) table.Add(new(-1, (number - next) * FreeSweep.Record));
            if (table.Count > 0 && table[^1] is { Offset: >= 0 } last && last.Offset + last.Length == place.Offset) table[^1] = last with { Length = last.Length + FreeSweep.Record };
            else table.Add(new(place.Offset, FreeSweep.Record));
            next = number + 1L;
        }

        // Every file tells its space in bytes and in clusters, which gives the size of a cluster at that time.
        var votes = new Dictionary<int, int>();
        var record = new byte[FreeSweep.Record];
        foreach (var place in best.Values.Where((_, i) => i % Math.Max(1, best.Count / 2000) == 0))
        {
            source.Read(place.Offset, record);
            if (Valid(record) && ClusterOf(record) is { } size) votes[size] = votes.GetValueOrDefault(size) + 1;
        }
        var former = new NtfsVolume(source, table, votes.Count > 0 ? votes.MaxBy(v => v.Value).Key : 4096);

        // The new table lies where the old one began and has overwritten the oldest records, often the main folders. Their
        // names are still in the lists of contents of the folders above them.
        former._names = [];
        var block = new byte[4096];
        foreach (long at in indexes)
        {
            source.Read(at, block);
            if (MftScanner.Repair(block, 512)) FolderNames(block, former._names);
        }

        int known = 0, fits = 0;
        var head = new byte[16];
        foreach (var file in former.All(_ => { }, default).Where(x => FileCheck.Knows(x.Extension) && x.Extents.Count > 0 && x.Extents[0].Offset >= 0).Take(200))
        {
            source.Read(file.Extents[0].Offset, head);
            known++;
            if (FileCheck.HeaderFits(file.Extension, head) == true) fits++;
        }
        return known >= 10 && fits * 20 < known ? null : former;
    }

    private NtfsVolume(IBlockSource source, List<Extent> table, int cluster) : base(source) =>
        (_table, Cluster, _record, _bitmap, TableBytes) = (table, cluster, FreeSweep.Record, [], table.Sum(e => e.Length));

    /// <summary>Only in a table that is no longer in use: folders by number, from lists of contents.</summary>
    private Dictionary<int, LostFolderRecord>? _names;

    private static void FolderNames(ReadOnlySpan<byte> block, Dictionary<int, LostFolderRecord> names)
    {
        int from = 24 + (int)Math.Min(4096u, BinaryPrimitives.ReadUInt32LittleEndian(block[24..])), end = 24 + (int)Math.Min(4072u, BinaryPrimitives.ReadUInt32LittleEndian(block[28..]));
        for (int at = from; at + 16 + 66 <= end;)
        {
            var e = block[at..end];
            int length = BinaryPrimitives.ReadUInt16LittleEndian(e[8..]), key = BinaryPrimitives.ReadUInt16LittleEndian(e[10..]);
            if (length < 16 || length > e.Length || (BinaryPrimitives.ReadUInt16LittleEndian(e[12..]) & 2) != 0) return;
            at += length;
            var n = e[16..];
            if (key < 66 || key > length - 16 || n[64] * 2 + 66 > key || n[65] == 2 || (BinaryPrimitives.ReadUInt32LittleEndian(n[56..]) & 0x10000000) == 0) continue;
            long reference = Long(e);
            names[(int)(reference & RecordMask)] = new(Encoding.Unicode.GetString(n.Slice(66, n[64] * 2)), Long(n), (ushort)(reference >> 48), true);
        }
    }

    private static int? ClusterOf(ReadOnlySpan<byte> record)
    {
        for (int at = BinaryPrimitives.ReadUInt16LittleEndian(record[20..]); at + 64 <= record.Length;)
        {
            var a = record[at..];
            int length = BinaryPrimitives.ReadInt32LittleEndian(a[4..]);
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(a);
            if (type == uint.MaxValue || length < 24 || length > a.Length) return null;
            if (type == 0x80 && a[8] != 0 && length >= 64 && BinaryPrimitives.ReadUInt16LittleEndian(a[12..]) == 0 && Long(a[16..]) == 0)
            {
                long clusters = Long(a[24..]) + 1, bytes = Long(a[40..]);
                return clusters > 0 && bytes % clusters == 0 && bytes / clusters is >= 512 and <= 2 << 20 and var size && (size & (size - 1)) == 0 ? (int)size : null;
            }
            at += length;
        }
        return null;
    }

    /// <summary>Every file of the table, existing or deleted; for a table that is no longer in use.</summary>
    internal List<LostFile> All(Action<double> progress, CancellationToken token) => Files(null, (_, _) => true, progress, token);

    private long TableBytes { get; }
    public override bool IsFree(long c) => c >= 0 && c < Clusters && ((_bitmap[c >> 3] & (1 << (int)(c & 7))) == 0 || SearchUnclaimed && _claimed is { } own && (own[c >> 3] & (1 << (int)(c & 7))) == 0);

    /// <summary>Records of files that the table has in use and that cannot be read any more.</summary>
    public override int BrokenRecords { get; protected set; }
    /// <summary>The table's own map: one bit for each record in use. Records that were never used hold anything. Empty when unknown.</summary>
    private readonly byte[] _inUse = [];
    /// <summary>The first records belong to NTFS itself, not to files.</summary>
    private bool IsBroken(long number) => number >= 24 && number >> 3 < _inUse.Length && (_inUse[number >> 3] & 1 << (int)(number & 7)) != 0;

    private byte[] RecordsInUse(ReadOnlySpan<byte> first)
    {
        for (int at = BinaryPrimitives.ReadUInt16LittleEndian(first[20..]); at + 24 <= first.Length;)
        {
            var a = first[at..];
            int length = BinaryPrimitives.ReadInt32LittleEndian(a[4..]);
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(a);
            if (type == uint.MaxValue || length < 24 || length > a.Length) break;
            at += length;
            if (type != 0xB0) continue;
            if (a[8] == 0)
            {
                int bytes = BinaryPrimitives.ReadInt32LittleEndian(a[16..]), from = BinaryPrimitives.ReadUInt16LittleEndian(a[20..]);
                return bytes >= 0 && from + (long)bytes <= length ? a.Slice(from, bytes).ToArray() : [];
            }
            if (length < 64) break;
            long size = Math.Min(Long(a[48..]), TableBytes / _record / 8 + 4096); // one bit for each record
            if (size <= 0) break;
            var map = new byte[size];
            new ExtentStream(Source, Extents([new() { Vcn = 0, Runs = MftScanner.Runs(a[..length]) }]), size).ReadExactly(map);
            return map;
        }
        return [];
    }
    private byte[]? _claimed;

    /// <summary>
    /// When records are damaged: finds out which space belongs to the readable ones. Space that is marked as in use but that
    /// nobody owns holds the files of the damaged records.
    /// </summary>
    public override void FindUnclaimed(CancellationToken token)
    {
        int broken = 0;
        Walk(static (_, _) => { }, () => broken++, token);
        if ((BrokenRecords = broken) == 0) return;
        var claimed = new byte[_bitmap.Length];
        Walk((record, _) =>
        {
            if ((BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(22)) & 1) == 0) return;
            for (int at = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(20)); at + 24 <= record.Length;)
            {
                var a = record.AsSpan(at);
                int length = BinaryPrimitives.ReadInt32LittleEndian(a[4..]);
                if (BinaryPrimitives.ReadUInt32LittleEndian(a) == uint.MaxValue || length < 24 || length > a.Length) return;
                at += length;
                if (a[8] == 0 || length < 64) continue;
                foreach (var run in MftScanner.Runs(a[..length]))
                    if (run.Lcn >= 0) for (long c = run.Lcn, end = Math.Min(Clusters, run.Lcn + run.Clusters); c < end; c++) claimed[c >> 3] |= (byte)(1 << (int)(c & 7));
            }
        }, () => { }, token);
        _claimed = claimed;
    }

    private Dictionary<long, IndexEntry>? _missing;
    private Func<long, string?>? _place;
    public override int NameFound(List<LostFile> found) => _missing is { Count: > 0 } && _place is not null ? FolderIndex.Name(found, _missing.Values, _place) : 0;

    /// <summary>What the folders say about the files and folders whose records are damaged, by record number.</summary>
    private Dictionary<long, IndexEntry> Missing(CancellationToken token)
    {
        var missing = new Dictionary<long, IndexEntry>();
        void Take(IEnumerable<IndexEntry> entries)
        {
            foreach (var e in entries)
                // A list may keep an outdated entry behind its end; the later use of a record has the higher number.
                if (IsBroken(e.Number) && (!missing.TryGetValue(e.Number, out var known) || known.Sequence < e.Sequence)) missing[e.Number] = e;
        }
        Walk((record, _) =>
        {
            if ((BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(22)) & 3) != 3) return;
            int size = 4096;
            for (int at = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(20)); at + 24 <= record.Length;)
            {
                var a = record.AsSpan(at);
                uint type = BinaryPrimitives.ReadUInt32LittleEndian(a);
                int length = BinaryPrimitives.ReadInt32LittleEndian(a[4..]);
                if (type == uint.MaxValue || length < 24 || length > a.Length) return;
                at += length;
                if (type == 0x90 && a[8] == 0)
                {
                    int bytes = BinaryPrimitives.ReadInt32LittleEndian(a[16..]), from = BinaryPrimitives.ReadUInt16LittleEndian(a[20..]);
                    if (bytes < 32 || from + (long)bytes > length) continue;
                    var value = a.Slice(from, bytes);
                    if (BinaryPrimitives.ReadInt32LittleEndian(value[8..]) is >= 512 and <= 65536 and var told) size = told;
                    Take(FolderIndex.RootPart(value));
                }
                else if (type == 0xA0 && a[8] != 0 && length >= 64)
                    foreach (var run in MftScanner.Runs(a[..length]))
                        for (long offset = run.Lcn * Cluster, end = offset + run.Clusters * Cluster; run.Lcn >= 0 && offset + size <= end; offset += size) Blocks(offset, size);
            }
        }, static () => { }, token);
        foreach (long offset in StrayIndexes) Blocks(offset, 4096);
        return missing;

        void Blocks(long offset, int size)
        {
            var block = new byte[size];
            Source.Read(offset, block);
            if (MftScanner.Repair(block, 512)) Take(FolderIndex.Block(block));
        }
    }

    private void Walk(Action<byte[], long> each, Action broken, CancellationToken token)
    {
        long total = Math.Min(TableBytes, _table.Sum(e => e.Length)) / _record;
        var table = new ExtentStream(Source, _table, total * _record);
        var buffer = new byte[Math.Max(4 << 20, _record)];
        var one = new byte[_record];
        for (long number = 0; number < total;)
        {
            token.ThrowIfCancellationRequested();
            int bytes = (int)Math.Min(buffer.Length / _record * (long)_record, (total - number) * _record);
            table.ReadExactly(buffer, 0, bytes);
            for (int i = 0; i < bytes; i += _record, number++)
            {
                buffer.AsSpan(i, _record).CopyTo(one);
                if (Valid(one)) each(one, number); else if (IsBroken(number)) broken();
            }
        }
    }

    private static bool Valid(Span<byte> record) => BinaryPrimitives.ReadUInt32LittleEndian(record) == 0x454C4946 && MftScanner.Repair(record, 512);

    private byte[]? Record(long number)
    {
        var record = new byte[_record];
        new ExtentStream(Source, _table, long.MaxValue) { Position = number * _record }.ReadExactly(record);
        return Valid(record) ? record : null;
    }

    private List<Extent> Extents(List<Piece> pieces)
    {
        var list = new List<Extent>();
        long next = 0;
        foreach (var p in pieces.OrderBy(p => p.Vcn))
        {
            if (p.Vcn < next) continue;
            if (p.Vcn > next) list.Add(new(-1, (p.Vcn - next) * Cluster)); // a missing piece reads as zeros
            next = p.Vcn;
            foreach (var r in p.Runs) { list.Add(new(r.Lcn < 0 ? -1 : r.Lcn * Cluster, r.Clusters * Cluster)); next += r.Clusters; }
        }
        return list;
    }

    private static void Parse(ReadOnlySpan<byte> record, Entry e)
    {
        for (int at = BinaryPrimitives.ReadUInt16LittleEndian(record[20..]); at + 24 <= record.Length;)
        {
            var a = record[at..];
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(a);
            int length = BinaryPrimitives.ReadInt32LittleEndian(a[4..]);
            if (type == uint.MaxValue || length < 24 || length > a.Length) break;
            a = a[..length];
            at += length;
            bool resident = a[8] == 0;
            ReadOnlySpan<byte> v = default;
            if (resident)
            {
                uint n = BinaryPrimitives.ReadUInt32LittleEndian(a[16..]);
                int from = BinaryPrimitives.ReadUInt16LittleEndian(a[20..]);
                if (from + (long)n > length) continue;
                v = a.Slice(from, (int)n);
            }
            if (type == 0x10 && v.Length >= 32) (e.Created, e.Modified, e.Changed) = (Long(v), Long(v[8..]), Long(v[16..]));
            else if (type == 0x20) e.HasList = true;
            else if (type == 0x30 && v.Length >= 66 && v.Length >= 66 + v[64] * 2)
            {
                // Name space 2 = short 8.3 name; taken only when there is no other.
                int rank = v[65] == 2 ? 5 : 0;
                if (rank >= e.NameSpace) continue;
                (e.NameSpace, e.Parent, e.Name) = (rank, Long(v), Encoding.Unicode.GetString(v.Slice(66, v[64] * 2)));
            }
            else if (type == 0x80 && a[9] == 0)
            {
                if (resident) { e.Resident = v.ToArray(); e.Size = v.Length; continue; }
                if (length < 64) continue;
                long vcn = Long(a[16..]);
                if (vcn == 0)
                {
                    (e.Size, e.Valid) = (Long(a[48..]), Long(a[56..]));
                    e.DataFlags = BinaryPrimitives.ReadUInt16LittleEndian(a[12..]);
                    e.UnitShift = BinaryPrimitives.ReadUInt16LittleEndian(a[34..]);
                }
                e.Pieces.Add(new() { Vcn = vcn, Runs = MftScanner.Runs(a) });
            }
        }
    }

    private static long Long(ReadOnlySpan<byte> s) => BinaryPrimitives.ReadInt64LittleEndian(s);
    private static DateTime? Time(long t) => t > 0 && t < DateTime.MaxValue.ToFileTimeUtc() ? DateTime.FromFileTimeUtc(t) : null;

    public override List<LostFile> Deleted(Action<double> progress, CancellationToken token) => Files(AlsoExisting ? null : true, (_, _) => true, progress, token);

    /// <summary>Files of a shadow copy that the live drive no longer has, compared by record and sequence number.</summary>
    public List<LostFile> MissingIn(PagedMap<ushort> live, Action<double> progress, CancellationToken token) =>
        Files(deleted: false, (record, sequence) => live[record] != sequence, progress, token);

    /// <param name="deleted">Which files: deleted, existing, or null for both.</param>
    private List<LostFile> Files(bool? deleted, Func<int, ushort, bool> wanted, Action<double> progress, CancellationToken token)
    {
        var folders = new FolderMap();
        // Millions of records are normal on an old drive: a finished file is kept instead of its record, and only those
        // whose description continues elsewhere wait for the end of the table.
        var result = new List<LostFile>();
        var parents = new List<long>();
        var waiting = new List<(int Number, Entry Entry)>();
        var notes = new Dictionary<(long, string), (string Path, DateTime? Deleted)>();
        const int portion = 40_000;
        var order = new ChangeOrder(DateTime.UtcNow.ToFileTimeUtc());
        int damaged = 0;
        int nextSweep = portion, swept = 0;
        var continued = new Dictionary<long, List<Entry>>();
        long total = Math.Min(TableBytes, _table.Sum(e => e.Length)) / _record;
        using var table = new ReadAhead(() => new ExtentStream(Source, _table, total * _record), total * _record, Math.Max(4 << 20, _record) / _record * _record, (Source as VolumeSource)?.Parallel > 1 ? 4 : 1);
        for (long number = 0; number < total;)
        {
            token.ThrowIfCancellationRequested();
            var loaded = table.Next();
            // Checking a record puts its last bytes back in place, so it has to be written to.
            var buffer = System.Runtime.InteropServices.MemoryMarshal.AsMemory(loaded).Span;
            for (int i = 0; i < buffer.Length; i += _record, number++)
            {
                var record = buffer.Slice(i, _record);
                if (!Valid(record)) { if (IsBroken(number)) damaged++; continue; }
                ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(record[22..]), sequence = BinaryPrimitives.ReadUInt16LittleEndian(record[16..]);
                bool used = (flags & 1) != 0, folder = (flags & 2) != 0;
                long owner = Long(record[32..]);
                if (deleted != false) order.Add(record);
                if (used && owner == 0) Existing[number] = sequence;
                if (owner != 0)
                {
                    if (used == deleted) continue;
                    var part = new Entry();
                    Parse(record, part);
                    long key = owner & RecordMask;
                    if (!continued.TryGetValue(key, out var parts)) continued[key] = parts = [];
                    parts.Add(part);
                    continue;
                }
                if (!folder && (used == deleted || number < 24 || !wanted((int)number, sequence))) continue;
                var e = new Entry { Used = used, Change = Long(record[8..]) };
                Parse(record, e);
                if (folder) { if (e.Name is not null) folders.Set(number, new(e.Name, e.Parent, sequence, used)); }
                else if (e.HasList) waiting.Add(((int)number, e));
                else Keep((int)number, e);
            }
            progress((double)number / total);
            if (result.Count >= nextSweep) { Sweep(final: false); nextSweep = result.Count + portion; }
        }

        if (_names is not null) foreach (var (number, folder) in _names) folders.TryAdd(number, folder);
        if (damaged > 0)
        {
            // Folders whose own record is damaged are still named in the folder above them.
            _missing = Missing(token);
            foreach (var m in _missing.Values) if (m.Folder) folders.TryAdd(m.Number, new(m.Name, m.Parent, m.Sequence, true));
            _place = parent =>
            {
                DateTime? emptied = null;
                var (path, known) = PathOf(parent, folders, notes, ref emptied, former: false);
                return known ? path : null;
            };
        }
        foreach (var (number, e) in waiting)
        {
            if (continued.TryGetValue(number, out var parts))
                foreach (var p in parts)
                {
                    if (e.Name is null && p.Name is not null) (e.Name, e.Parent) = (p.Name, p.Parent);
                    if (p.Size >= 0 && e.Size < 0) (e.Size, e.Valid, e.DataFlags, e.UnitShift, e.Resident) = (p.Size, p.Valid, p.DataFlags, p.UnitShift, p.Resident);
                    e.Pieces.AddRange(p.Pieces.Where(x => e.Pieces.All(y => y.Vcn != x.Vcn)));
                }
            Keep(number, e);
        }

        BrokenRecords = damaged;
        Sweep(final: true);
        result.TrimExcess();
        return result;

        // While the table is being read only files whose folder is already known to belong to the system are thrown out;
        // the rest is decided at the end, when all folders are known. Every folder is worked out once.
        void Sweep(bool final)
        {
            if (!final && !OnlyPersonal) return;
            var places = new Dictionary<long, (string Path, bool Known, DateTime? Removed)>();
            // Before the end only what has been added since the last time.
            int kept = final ? 0 : swept;
            for (int i = kept; i < result.Count; i++)
            {
                var file = result[i];
                long parent = parents[i];
                if (!places.TryGetValue(parent, out var place))
                {
                    DateTime? emptied = null;
                    var (path, known) = PathOf(parent, folders, notes, ref emptied, _names is not null);
                    places[parent] = place = (path, known, emptied);
                }
                if (final && file.Name.StartsWith("$R", StringComparison.OrdinalIgnoreCase) && notes.TryGetValue((parent & RecordMask, file.Name[2..].ToUpperInvariant()), out var o))
                {
                    file.Name = System.IO.Path.GetFileName(o.Path);
                    place = (Relative(System.IO.Path.GetDirectoryName(o.Path) ?? ""), true, o.Deleted);
                }
                bool drop = OnlyPersonal && (final || place.Known || IsSystemAnywhere(place.Path, file.Name)) && (IsSystem(place.Path, file.Name)
                    // Without its folder nobody can tell whose file it was; then only the usual kinds of personal files are listed.
                    || !place.Known && LostFile.KindOf(LostFile.ExtensionOf(file.Name), file.Size) == "other");
                if (drop) { Hidden++; continue; }
                if (final)
                {
                    (file.Folder, file.FolderUnknown, file.DeletedUtc) = (place.Path, !place.Known, place.Removed); // the bin wrote down when
                    if (place.Removed is null && file.Change > 0 && order.At(file.Change) is { } when)
                        (file.DeletedUtc, file.DeletionKnown) = (Time(when.From), ChangeOrder.Precision(when.From, when.To));
                }
                (result[kept], parents[kept]) = (file, parent);
                kept++;
            }
            result.RemoveRange(kept, result.Count - kept);
            parents.RemoveRange(kept, parents.Count - kept);
            swept = kept;
        }

        void Keep(int number, Entry e)
        {
            if (e.Name is null || e.Size <= 0) return;
            // An emptied recycle bin: "$R..." holds the content, the small "$I..." next to it the original path.
            if (e.Name.Length > 2 && e.Name.StartsWith("$I", StringComparison.OrdinalIgnoreCase) && e.Resident is { } info && RecycleInfo.Parse(info) is { } note)
            {
                notes[(e.Parent & RecordMask, e.Name[2..].ToUpperInvariant())] = (note.Path, note.DeletedUtc);
                return;
            }
            bool packed = (e.DataFlags & 0xFF) != 0;
            var extents = e.Resident is null ? Extents(e.Pieces) : [];
            long covered = extents.Sum(x => x.Length);
            parents.Add(e.Parent);
            result.Add(new LostFile
            {
                Name = e.Name, Size = e.Size, Source = deleted == false ? LostSource.ShadowCopy : LostSource.FileTable, Existing = AlsoExisting && e.Used,
                Change = !e.Used && deleted != false ? e.Change : 0,
                ModifiedUtc = Time(e.Modified), Newest = Time(Math.Max(e.Changed, Math.Max(e.Created, e.Modified))) ?? default,
                Blocks = Source, InRecord = e.Resident is null ? null : new(this, number, e.Resident.Length) { Fits = FileCheck.HeaderFits(LostFile.ExtensionOf(e.Name), e.Resident.AsSpan(0, Math.Min(4096, e.Resident.Length))) == true }, Extents = extents.Count == 0 ? [] : Cut(extents, e.Size, packed).ToArray(), Valid = e.Valid,
                CompressionUnit = packed && e.UnitShift > 0 ? Cluster << e.UnitShift : 0, Encrypted = (e.DataFlags & 0x4000) != 0,
                // Pieces that could not be found any more.
                Intact = e.Resident is null && covered < e.Size ? (double)covered / e.Size : 1,
            });
        }
    }

    /// <summary>Content of a small file, which NTFS keeps inside its record. Null when the record has been used again since.</summary>
    internal byte[]? InRecord(int number, int length)
    {
        if (Record(number) is not { } record) return null;
        var e = new Entry();
        Parse(record, e);
        return e.Resident?.Length == length ? e.Resident : null;
    }

    /// <summary>The reserved space behind the end of a file is of no interest.</summary>
    private static List<Extent> Cut(List<Extent> extents, long size, bool compressed)
    {
        if (compressed) return extents;
        var list = new List<Extent>();
        foreach (var e in extents)
        {
            if (size <= 0) break;
            list.Add(e with { Length = Math.Min(e.Length, size) });
            size -= e.Length;
        }
        return list;
    }

    private static string Relative(string path) => path.Length >= 2 && path[1] == ':' ? path[2..].Trim('\\') : path.Trim('\\');

    private static (string Path, bool Known) PathOf(long parent, FolderMap folders, Dictionary<(long, string), (string Path, DateTime? Deleted)> original, ref DateTime? removed, bool former)
    {
        var parts = new List<string>();
        for (int depth = 0; depth < 128; depth++)
        {
            int number = (int)(parent & RecordMask);
            if (number == Root) { parts.Reverse(); return (string.Join('\\', parts), true); }
            // The sequence number grows by one when a record is given back; anything else is a different folder.
            if (!folders.TryGetValue(number, out var f) || (ushort)(parent >> 48) is var s && f.Sequence != s && (f.Used || f.Sequence != (ushort)(s + 1)))
            {
                if (!former) break;
                // The files of a folder without a name still belong together.
                parts.Add(Nameless(number));
                parts.Reverse();
                return (string.Join('\\', parts), true);
            }
            if (f.Name.StartsWith("$R", StringComparison.OrdinalIgnoreCase) && original.TryGetValue((f.Parent & RecordMask, f.Name[2..].ToUpperInvariant()), out var o))
            {
                removed = o.Deleted;
                parts.Add(Relative(o.Path));
                parts.Reverse();
                return (string.Join('\\', parts), true);
            }
            parts.Add(f.Name);
            parent = f.Parent;
        }
        parts.Reverse();
        return (string.Join('\\', parts), false);
    }
}
