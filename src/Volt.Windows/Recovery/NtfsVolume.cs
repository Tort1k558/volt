using System.Buffers.Binary;
using System.Text;
using Volt.Windows.Inventory;

namespace Volt.Windows.Recovery;

/// <summary>What a file system knows about its free space and the files it has deleted.</summary>
internal abstract class LostVolume(IBlockSource source)
{
    protected IBlockSource Source { get; } = source;
    /// <summary>Leave out files of Windows and programs (caches, temporary files, updates); they are counted in <see cref="Hidden"/>.</summary>
    public bool OnlyPersonal { get; set; }
    public int Hidden { get; protected set; }

    private static readonly string[] SystemRoots = ["Windows", "Windows.old", "ProgramData", "Program Files", "Program Files (x86)", "System Volume Information", "$Extend", "$WinREAgent", "$WINDOWS.~BT", "Recovery", "PerfLogs"];
    private static readonly string[] SystemParts = ["\\AppData\\", "\\node_modules\\", "\\.git\\", "\\__pycache__\\", "\\.vs\\", "\\.cache\\", "\\.nuget\\", "\\obj\\", "\\Temp\\", "\\shadercache\\"];

    /// <summary>Files nobody has made by hand.</summary>
    internal static bool IsSystem(string folder, string name)
    {
        if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".etl", StringComparison.OrdinalIgnoreCase)) return true;
        int cut = folder.IndexOf('\\');
        var first = cut < 0 ? folder.AsSpan() : folder.AsSpan(0, cut);
        foreach (string s in SystemRoots) if (first.Equals(s, StringComparison.OrdinalIgnoreCase)) return true;
        string whole = "\\" + folder + "\\";
        foreach (string s in SystemParts) if (whole.Contains(s, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    public abstract int Cluster { get; }
    /// <summary>Offset of the first cluster on the volume.</summary>
    public abstract long ClusterBase { get; }
    public abstract long Clusters { get; }
    public abstract bool IsFree(long cluster);
    public abstract List<LostFile> Deleted(Action<double> progress, CancellationToken token);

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
        string name = Encoding.ASCII.GetString(boot, 3, 8);
        if (name == "NTFS    ") return new NtfsVolume(source, boot);
        if (name == "EXFAT   ") return new ExFatVolume(source, boot);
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

    private readonly record struct Folder(string Name, long Parent, ushort Sequence, bool Used);
    private sealed class Piece { public long Vcn; public List<MftScanner.Run> Runs = []; }
    private sealed class Entry
    {
        public string? Name; public long Parent, Created, Modified, Changed;
        public byte[]? Resident; public long Size = -1, Valid; public ushort DataFlags; public int UnitShift;
        public List<Piece> Pieces = []; public bool HasList; public int NameSpace = 9;
    }

    public override int Cluster { get; }
    public override long ClusterBase => 0;
    public override long Clusters { get; }
    /// <summary>Record number → sequence number of every existing file; filled by reading the table.</summary>
    public Dictionary<int, ushort> Existing { get; } = [];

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
        if (!Valid(first)) throw new IOException("The file table could not be read.");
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

        var map = new Entry();
        if (Record(6) is not { } bitmap) throw new IOException("The map of free space could not be read.");
        Parse(bitmap, map);
        _bitmap = new byte[(Clusters + 7) / 8];
        new ExtentStream(source, Extents(map.Pieces), Math.Max(map.Size, _bitmap.Length)).ReadExactly(_bitmap);
    }

    private long TableBytes { get; }
    public override bool IsFree(long c) => c >= 0 && c < Clusters && (_bitmap[c >> 3] & (1 << (int)(c & 7))) == 0;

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

    public override List<LostFile> Deleted(Action<double> progress, CancellationToken token) => Files(deleted: true, (_, _) => true, progress, token);

    /// <summary>Files of a shadow copy that the live drive no longer has, compared by record and sequence number.</summary>
    public List<LostFile> MissingIn(Dictionary<int, ushort> live, Action<double> progress, CancellationToken token) =>
        Files(deleted: false, (record, sequence) => !live.TryGetValue(record, out ushort now) || now != sequence, progress, token);

    private List<LostFile> Files(bool deleted, Func<int, ushort, bool> wanted, Action<double> progress, CancellationToken token)
    {
        var folders = new Dictionary<int, Folder>();
        // Millions of records are normal on an old drive: a finished file is kept instead of its record, and only those
        // whose description continues elsewhere wait for the end of the table.
        var result = new List<LostFile>();
        var parents = new List<long>();
        var waiting = new List<(int Number, Entry Entry)>();
        var notes = new Dictionary<(long, string), (string Path, DateTime? Deleted)>();
        int nextSweep = 200_000;
        var continued = new Dictionary<long, List<Entry>>();
        long total = Math.Min(TableBytes, _table.Sum(e => e.Length)) / _record;
        var table = new ExtentStream(Source, _table, total * _record);
        var buffer = new byte[Math.Max(4 << 20, _record)];
        for (long number = 0; number < total;)
        {
            token.ThrowIfCancellationRequested();
            int bytes = (int)Math.Min(buffer.Length / _record * (long)_record, (total - number) * _record);
            table.ReadExactly(buffer, 0, bytes);
            for (int i = 0; i < bytes; i += _record, number++)
            {
                var record = buffer.AsSpan(i, _record);
                if (!Valid(record)) continue;
                ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(record[22..]), sequence = BinaryPrimitives.ReadUInt16LittleEndian(record[16..]);
                bool used = (flags & 1) != 0, folder = (flags & 2) != 0;
                long owner = Long(record[32..]);
                if (used && owner == 0) Existing[(int)number] = sequence;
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
                var e = new Entry();
                Parse(record, e);
                if (folder) { if (e.Name is not null) folders[(int)number] = new(e.Name, e.Parent, sequence, used); }
                else if (e.HasList) waiting.Add(((int)number, e));
                else Keep((int)number, e);
            }
            progress((double)number / total);
            if (result.Count >= nextSweep) { Sweep(final: false); nextSweep = result.Count + 200_000; }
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

        Sweep(final: true);
        result.TrimExcess();
        return result;

        // While the table is being read only files whose folder is already known to belong to the system are thrown out;
        // the rest is decided at the end, when all folders are known. Every folder is worked out once.
        void Sweep(bool final)
        {
            if (!final && !OnlyPersonal) return;
            var places = new Dictionary<long, (string Path, bool Known, DateTime? Removed)>();
            int kept = 0;
            for (int i = 0; i < result.Count; i++)
            {
                var file = result[i];
                long parent = parents[i];
                if (!places.TryGetValue(parent, out var place))
                {
                    DateTime? emptied = null;
                    var (path, known) = PathOf(parent, folders, notes, ref emptied);
                    places[parent] = place = (path, known, emptied);
                }
                if (final && file.Name.StartsWith("$R", StringComparison.OrdinalIgnoreCase) && notes.TryGetValue((parent & RecordMask, file.Name[2..].ToUpperInvariant()), out var o))
                {
                    file.Name = System.IO.Path.GetFileName(o.Path);
                    place = (Relative(System.IO.Path.GetDirectoryName(o.Path) ?? ""), true, o.Deleted);
                }
                bool drop = OnlyPersonal && (final || place.Known) && (IsSystem(place.Path, file.Name)
                    // Without its folder nobody can tell whose file it was; then only the usual kinds of personal files are listed.
                    || !place.Known && LostFile.KindOf(LostFile.ExtensionOf(file.Name)) == "other");
                if (drop) { Hidden++; continue; }
                if (final) (file.Folder, file.FolderUnknown, file.DeletedUtc) = (place.Path, !place.Known, place.Removed);
                (result[kept], parents[kept]) = (file, parent);
                kept++;
            }
            result.RemoveRange(kept, result.Count - kept);
            parents.RemoveRange(kept, parents.Count - kept);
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
                Name = e.Name, Size = e.Size, Source = deleted ? LostSource.FileTable : LostSource.ShadowCopy,
                ModifiedUtc = Time(e.Modified), Newest = Time(Math.Max(e.Changed, Math.Max(e.Created, e.Modified))) ?? default,
                Blocks = Source, InRecord = e.Resident is null ? null : new(this, number, e.Resident.Length), Extents = extents.Count == 0 ? [] : Cut(extents, e.Size, packed).ToArray(), Valid = e.Valid,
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

    private static (string Path, bool Known) PathOf(long parent, Dictionary<int, Folder> folders, Dictionary<(long, string), (string Path, DateTime? Deleted)> original, ref DateTime? removed)
    {
        var parts = new List<string>();
        for (int depth = 0; depth < 128; depth++)
        {
            int number = (int)(parent & RecordMask);
            if (number == Root) { parts.Reverse(); return (string.Join('\\', parts), true); }
            // The sequence number grows by one when a record is given back; anything else is a different folder.
            if (!folders.TryGetValue(number, out var f) || (ushort)(parent >> 48) is var s && f.Sequence != s && (f.Used || f.Sequence != (ushort)(s + 1))) break;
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
