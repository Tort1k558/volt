using System.Buffers.Binary;
using System.Text;

namespace Volt.Windows.Recovery;

/// <summary>
/// FAT12, FAT16 and FAT32. Deleting clears the chain of clusters, so only the start and the size of a file are known; the
/// rest is assumed to follow in the free clusters behind it. FAT32 may also lose the upper half of the start.
/// </summary>
internal sealed class FatVolume : LostVolume
{
    private readonly ClusterTable _fat;
    private readonly bool _fat32;
    private readonly long _rootOffset;
    private readonly int _rootBytes;
    private readonly uint _rootCluster;

    private sealed record Item(string Name, bool Folder, uint Start, long Size, DateTime? Modified, DateTime? Created, bool Deleted, bool Marked)
    {
        /// <summary>The first letter of the name is lost; what stands there is a placeholder.</summary>
        public bool Headless { get; init; }
        /// <summary>The letter was told from other names.</summary>
        public bool LetterTold { get; init; }
    }

    public override int Cluster { get; }
    public override long ClusterBase { get; }
    public override long Clusters { get; }
    public override bool IsFree(long c) => c >= 0 && c < Clusters && (_fat[c + 2] == 0 || SearchUnclaimed && _claimed is { } own && !own[c + 2]);

    /// <summary>Clusters that belong to a folder or file the main folder leads to.</summary>
    private ClusterBits? _claimed;
    /// <summary>Existing files whose chain was broken and has been filled in: the clusters that follow, unless another file begins there.</summary>
    private readonly HashSet<uint> _filled = [];

    public static bool Looks(byte[] b) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(11)) is 512 or 1024 or 2048 or 4096 && b[13] != 0 && (b[13] & (b[13] - 1)) == 0
        && BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(14)) != 0 && b[16] is 1 or 2;

    public FatVolume(IBlockSource source, byte[] b) : base(source)
    {
        int sector = U16(b, 11), reserved = U16(b, 14), copies = b[16], entries = U16(b, 17);
        long sectors = U16(b, 19) != 0 ? U16(b, 19) : U32(b, 32), fatSectors = U16(b, 22) != 0 ? U16(b, 22) : U32(b, 36);
        Cluster = sector * b[13];
        _rootOffset = (reserved + copies * fatSectors) * sector;
        _rootBytes = entries * 32;
        ClusterBase = _rootOffset + (_rootBytes + sector - 1) / sector * sector;
        Clusters = (sectors * sector - ClusterBase) / Cluster;
        if (Clusters is <= 0 or > 0x0FFFFFF5) throw new IOException("The file system header is damaged.");
        _fat32 = Clusters >= 65525;
        _rootCluster = _fat32 ? U32(b, 44) : 0;
        // A damaged header may claim anything: no more clusters than the table has room for, and no table larger than there can be.
        long tableBytes = fatSectors * sector, room = (_fat32 ? tableBytes / 4 : Clusters >= 4085 ? tableBytes / 2 : tableBytes * 2 / 3 - 1) - 2;
        if (room <= 0 || tableBytes > 1L << 30 || _rootOffset > source.Length) throw new IOException("The file system header is damaged.");
        Clusters = Math.Min(Clusters, room);

        // FAT32 may keep only one of the copies up to date.
        bool mirrored = !_fat32 || (b[40] & 0x80) == 0;
        bool compare = mirrored && copies > 1;
        long needed = Math.Min(tableBytes, ((Clusters + 2) * (_fat32 ? 4 : 2) + sector - 1) / sector * sector);
        // Piece by piece: a table may have hundreds of megabytes, and there are two of them. The small kinds have entries across pieces.
        int piece = _fat32 ? 1 << 20 : (int)needed;
        byte[] raw = new byte[piece], spare = compare ? new byte[piece] : [];
        _fat = new(Clusters + 2);
        for (long from = 0; from < needed; from += piece)
        {
            var part = raw.AsSpan(0, (int)Math.Min(piece, needed - from));
            source.Read((reserved + (mirrored ? 0 : Math.Min(b[40] & 15, copies - 1)) * fatSectors) * sector + from, part);
            if (compare)
            {
                source.Read((reserved + fatSectors) * sector + from, spare.AsSpan(0, part.Length));
                for (int at = 0; at < part.Length; at += 512)
                {
                    Span<byte> one = part.Slice(at, Math.Min(512, part.Length - at)), two = spare.AsSpan(at, one.Length);
                    if (one.SequenceEqual(two) || Doubt(one) <= Doubt(two)) continue;
                    two.CopyTo(one);
                    TableDamaged = AlsoExisting = true;
                }
            }
            if (_fat32) _fat.Take(from / 4, part, 0x0FFFFFFF);
            else for (int i = 0; i < _fat.Length; i++) _fat[i] = Clusters >= 4085 ? U16(part, i * 2) : (uint)(U16(part, i * 3 / 2) >> (i % 2 * 4) & 0xFFF);
        }
        // Links that lead nowhere speak against a copy; an empty piece where the other has something is a hole.
        int Doubt(ReadOnlySpan<byte> part)
        {
            if (!part.ContainsAnyExcept((byte)0)) return 1;
            int wrong = 0;
            if (_fat32) for (int i = 0; i + 4 <= part.Length; i += 4) { uint v = U32(part, i) & 0x0FFFFFFF; if (v == 1 || v >= Clusters + 2 && v < 0x0FFFFFF0) wrong += 2; }
            else if (Clusters >= 4085) for (int i = 0; i + 2 <= part.Length; i += 2) { uint v = U16(part, i); if (v == 1 || v >= Clusters + 2 && v < 0xFFF0) wrong += 2; }
            return wrong;
        }
    }

    /// <summary>Links between clusters from the table of a file system that no longer exists; may be partly overwritten.</summary>
    private readonly ClusterTable? _links;
    private readonly bool _former;

    private FatVolume(IBlockSource source, int cluster, long clusterBase, IReadOnlyList<long> tables) : base(source)
    {
        (Cluster, ClusterBase, Clusters, _fat32, _rootCluster, _former) = (cluster, clusterBase, (source.Length - clusterBase) / cluster, true, 2, true);
        _fat = new(Clusters + 2); // nothing is in use any more
        // Usually there are two copies of the table directly in front of the clusters.
        long expected = (Clusters + 2) * 4;
        foreach (long at in tables.Where(x => x < clusterBase).OrderDescending())
            for (int copies = 1; copies <= 2; copies++)
                if ((clusterBase - at) / copies is var length && length > expected * 0.95 && length < expected * 1.2 + (1 << 20))
                {
                    _links = ClusterTable.Read(source, at, Clusters + 2, 0x0FFFFFFF);
                    return;
                }
    }

    /// <summary>The number a FAT folder has written into its first entry; null when this is no beginning of a folder.</summary>
    internal static uint? OwnCluster(ReadOnlySpan<byte> d)
    {
        if (!d[..11].SequenceEqual(".          "u8) || !d.Slice(32, 11).SequenceEqual("..         "u8) || (d[11] & 0x10) == 0 || (d[43] & 0x10) == 0) return null;
        uint own = (uint)U16(d, 20) << 16 | U16(d, 26);
        return own >= 2 && own < 0x0FFFFFF0 ? own : null;
    }

    /// <summary>
    /// A FAT file system that was here before the drive was formatted. Where its clusters began and how large they were
    /// follows from its folders: each knows its own number, and with the right size all lead to the same beginning. Files
    /// of known types at the places the folders name confirm it.
    /// </summary>
    internal static FatVolume? Former(IBlockSource source, FreeSweep sweep, LostVolume present)
    {
        // Deleted folders of the present file system are searched with it.
        var folders = sweep.FatFolders.Where(x => present is not FatVolume || x.Offset != present.ClusterBase + (x.Own - 2L) * present.Cluster).ToList();
        (int Size, long Base, int Agree, int Fits, int Known)? best = null;
        for (int size = 512; size <= 256 << 10; size *= 2)
        {
            var groups = folders.Select(x => (x.Own, x.Offset, Base: x.Offset - (x.Own - 2L) * size)).Where(x => x.Base > 0).GroupBy(x => x.Base).OrderByDescending(g => g.Select(x => x.Own).Distinct().Count()).Take(3);
            foreach (var g in groups)
            {
                int known = 0, fits = 0;
                var data = new byte[Math.Min(size, 32 << 10)];
                var head = new byte[16];
                foreach (long place in g.Select(x => x.Offset).Take(100).Append(g.Key))
                {
                    source.Read(place, data);
                    if (place == g.Key && !Entries(data)) continue;
                    foreach (var item in Items(data, true))
                    {
                        string extension = LostFile.ExtensionOf(item.Name);
                        if (item.Folder || item.Size < 16 || item.Marked || item.Start < 2 || known >= 400 || !FileCheck.Knows(extension)) continue;
                        source.Read(g.Key + (item.Start - 2L) * size, head);
                        known++;
                        if (FileCheck.HeaderFits(extension, head) == true) fits++;
                    }
                }
                int agree = g.Select(x => x.Own).Distinct().Count();
                if (best is not { } b || fits > b.Fits || fits == b.Fits && agree > b.Agree) best = (size, g.Key, agree, fits, known);
            }
        }
        if (best is not { } found || (source.Length - found.Base) / found.Size is <= 0 or > 200_000_000) return null;
        bool sure = found.Fits >= 2 && found.Fits * 10 >= found.Known || found.Agree >= 2 && (found.Fits > 0 || found.Known < 10);
        if (!sure) return null;
        return new(source, found.Size, found.Base, sweep.FatTables) { Stray = folders.Where(x => x.Offset == found.Base + (x.Own - 2L) * found.Size).Select(x => x.Own - 2L).ToList() };
    }

    /// <summary>The clusters of a file by the earlier table; null unless they are exactly as many as the file needs.</summary>
    private List<uint>? Linked(uint start, long size)
    {
        if (_links is null) return null;
        var list = new List<uint>();
        long need = size == long.MaxValue ? 65536 : (size + Cluster - 1) / Cluster;
        for (uint c = start; Exists(c) && list.Count < need; c = _links[c])
        {
            list.Add(c);
            if (_links[c] >= 0x0FFFFFF8) return size == long.MaxValue || list.Count == need ? list : null;
        }
        return null;
    }

    private List<Extent> Join(List<uint> clusters, long size)
    {
        var list = new List<Extent>();
        foreach (uint c in clusters)
        {
            long n = Math.Min(size, Cluster);
            if (list.Count > 0 && list[^1] is var last && last.Offset + last.Length == Offset(c)) list[^1] = last with { Length = last.Length + n };
            else list.Add(new(Offset(c), n));
            size -= n;
        }
        return list;
    }

    private static ushort U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
    private static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
    private long Offset(uint cluster) => ClusterBase + (cluster - 2L) * Cluster;
    private bool Exists(uint cluster) => cluster >= 2 && cluster < _fat.Length;

    private const uint End = 0x0FFFFFFF;

    public override void Inspect(CancellationToken token)
    {
        if (_former) return;
        var claimed = new ClusterBits(_fat.Length);
        var files = new List<(uint Start, long Size)>();
        var visited = new HashSet<uint>();
        var queue = new Queue<uint>();
        int broken = 0, seen = 0;
        // Clusters in use that no link leads to: beginnings of chains, or what follows after a hole in the table.
        var led = new ClusterBits(_fat.Length);
        for (long i = 2; i < _fat.Length; i++) if (Exists(_fat[i])) led[_fat[i]] = true;
        bool Loose(uint c) => _fat[c] == 0 || !led[c];
        uint? Further(uint after)
        {
            var buffer = new byte[Cluster];
            for (uint c = after + 1; Exists(c) && c < after + 65536; c++)
            {
                if (_fat[c] == 0 || led[c] || visited.Contains(c)) continue;
                Source.Read(Offset(c), buffer);
                if (buffer[0] != '.' && Entries(buffer)) return c;
            }
            return null;
        }
        void Look(byte[] data)
        {
            foreach (var item in Items(data, false))
            {
                seen++;
                if (item.Deleted || !Exists(item.Start)) continue;
                if (item.Folder) { if (visited.Add(item.Start)) queue.Enqueue(item.Start); }
                else if (item.Size > 0) files.Add((item.Start, item.Size));
            }
        }
        byte[] Whole(uint start)
        {
            // A folder always ends with a mark; a link to nowhere means that the table is damaged here.
            var part = new byte[Cluster];
            uint c = start;
            for (int n = 0; n < 65536; n++)
            {
                visited.Add(c);
                if (Exists(_fat[c])) { c = _fat[c]; continue; }
                if (_fat[c] != 0) break;
                broken++;
                Source.Read(Offset(c), part);
                uint? next = part[Cluster - 32] == 0 ? null : NextList(part, c, visited);
                if (part[Cluster - 32] != 0 && Further(c) is { } loose && (next is null || loose < next)) next = loose;
                _fat[c] = next ?? End;
                if (next is null) break;
                c = next.Value;
            }
            return Chain(start);
        }
        if (_fat32) { if (Exists(_rootCluster)) Look(Whole(_rootCluster)); }
        else { var root = new byte[_rootBytes]; Source.Read(_rootOffset, root); Look(root); }
        if (seen == 0 && _fat.Uses(64)) { MustSearch = AlsoExisting = true; BrokenFolders++; }
        while (queue.TryDequeue(out uint folder))
        {
            token.ThrowIfCancellationRequested();
            var data = Whole(folder);
            if (data.Length < 64 || data[0] != '.') { BrokenFolders++; continue; }
            Look(data);
        }

        var starts = files.Select(x => x.Start).Concat(visited).ToHashSet();
        foreach (var (start, size) in files.OrderBy(x => x.Start))
        {
            token.ThrowIfCancellationRequested();
            uint c = start;
            for (long left = (size + Cluster - 1) / Cluster - 1; ; left--)
            {
                if (left <= 0) { if (_fat[c] == 0) _fat[c] = End; break; }
                if (Exists(_fat[c])) { c = _fat[c]; continue; }
                if (_fat[c] != 0) break; // shorter than it should be: that is how it is
                uint next = c + 1;
                while (Exists(next) && (!Loose(next) || starts.Contains(next))) next++;
                if (_filled.Add(start)) broken++;
                if (!Exists(next)) { _fat[c] = End; break; }
                (_fat[c], c) = (next, next);
            }
        }
        // On a drive in use a file may just be growing; a damaged table shows in many places.
        if (broken >= 3) TableDamaged = AlsoExisting = true;
        foreach (uint start in starts) { uint c = start; for (int n = 0; Exists(c) && !claimed[c] && n < _fat.Length; n++, c = _fat[c]) claimed[c] = true; }
        _claimed = claimed;
    }

    private byte[] Chain(uint start)
    {
        using var stream = new MemoryStream();
        var part = new byte[Cluster];
        for (int n = 0; Exists(start) && n < 65536; n++, start = _fat[start]) { Source.Read(Offset(start), part); stream.Write(part); }
        return stream.ToArray();
    }

    public override bool IsFolder(ReadOnlySpan<byte> d, long cluster) =>
        d[0] == '.' && d[1] == ' ' && d[32] == '.' && d[33] == '.' && ((uint)U16(d, 20) << 16 | U16(d, 26)) == cluster + 2;

    /// <summary>Stray folders, first those that no other stray folder contains.</summary>
    private Queue<uint> Seeds()
    {
        var all = Stray.Select(c => (uint)(c + 2)).ToHashSet();
        var head = new byte[64];
        var inner = all.Where(c => { Source.Read(Offset(c), head); return all.Contains((uint)U16(head, 52) << 16 | U16(head, 58)); }).ToHashSet();
        return new(all.Where(c => !inner.Contains(c)).Order().Concat(inner.Order()));
    }

    /// <summary>A deleted folder begins with ".", which still holds its own complete start cluster.</summary>
    private bool IsFolderAt(uint cluster)
    {
        if (!Exists(cluster)) return false;
        var head = new byte[64];
        Source.Read(Offset(cluster), head);
        return head[0] == '.' && head[1] == ' ' && head[32] == '.' && head[33] == '.' && ((uint)U16(head, 20) << 16 | U16(head, 26)) == cluster;
    }

    /// <summary>
    /// The first cluster of a deleted folder and the later ones, which lie wherever there was space when the folder grew.
    /// They are recognised by consisting of nothing but entries.
    /// </summary>
    private byte[] DeletedFolder(uint start, HashSet<uint> taken)
    {
        using var stream = new MemoryStream();
        var part = new byte[Cluster];
        if (Linked(start, long.MaxValue) is { } linked)
        {
            foreach (uint c in linked) { taken.Add(c); Source.Read(Offset(c), part); stream.Write(part); }
            return stream.ToArray();
        }
        Source.Read(Offset(start), part);
        stream.Write(part);
        for (uint c = start; part[Cluster - 32] != 0 && NextList(part, c, taken) is { } next;)
        {
            taken.Add(next);
            part = new byte[Cluster];
            Source.Read(Offset(next), part);
            stream.Write(part);
            c = next;
        }
        return stream.ToArray();
    }

    /// <summary>Clusters that are no part of a folder. Many folders look for their next part in the same places.</summary>
    private ClusterBits? _noEntries, _sifted;
    /// <summary>Lists of files that begin in the middle of a folder: the first entry, and when the first file was made.</summary>
    private readonly Dictionary<uint, (byte[] Head, DateTime? First)> _lists = [];

    private bool EntriesAt(uint c, HashSet<uint> taken)
    {
        if (!Exists(c) || _fat[c] != 0 || taken.Contains(c)) return false;
        if (_lists.ContainsKey(c)) return true;
        _noEntries ??= new(_fat.Length);
        if (_noEntries[c]) return false;
        if (LooksLikeEntries(c) is not { } list) { _noEntries[c] = true; return false; }
        DateTime? first = null;
        for (int at = 0; at < Cluster && first is null; at += 32) if (list[at] != 0 && list[at + 11] != 0x0F) first = Created(list.AsSpan(at, 32));
        _lists[c] = (list[..32], first);
        return true;
    }

    private byte[]? LooksLikeEntries(uint c)
    {
        // The beginning is enough to turn down nearly everything; clusters are up to 64 times as large.
        var head = new byte[Math.Min(512, Cluster)];
        Source.Read(Offset(c), head);
        // "." begins a folder of its own and never continues another one.
        if (head[0] == '.' || !Entries(head)) return null;
        if (head.Length == Cluster) return head;
        var whole = new byte[Cluster];
        Source.Read(Offset(c), whole);
        return Entries(whole) ? whole : null;
    }

    private static byte Sum(ReadOnlySpan<byte> shortName, byte first)
    {
        byte sum = 0;
        for (int i = 0; i < 11; i++) sum = (byte)(((sum & 1) << 7) + (sum >> 1) + (i == 0 ? first : shortName[i]));
        return sum;
    }

    /// <summary>
    /// Whether a list can go on with this entry. Long names lie in several entries before the short one, and all of them carry the
    /// checksum of the short one. When a name is cut by the end of the cluster, that proves (true) or rules out (false); otherwise null.
    /// </summary>
    internal static bool? Follows(ReadOnlySpan<byte> last, ReadOnlySpan<byte> next)
    {
        bool piece = next[11] == 0x0F;
        // The last file here is complete: the next list has to begin with a new one. Deleting a file replaces the number of the piece.
        if (last[11] != 0x0F) return piece && next[0] != 0xE5 && (next[0] & 0x40) == 0 ? false : null;
        if (piece) return next[13] == last[13] && (last[0] == 0xE5 ? next[0] == 0xE5 : next[0] == (last[0] & 0x3F) - 1);
        if (last[0] != 0xE5 && (last[0] & 0x3F) != 1) return false;
        if (next[0] != 0xE5) return Sum(next, next[0]) == last[13];
        // The first letter was replaced as well, but the long name still has it.
        char first = char.ToUpperInvariant((char)U16(last, 1));
        if (Sum(next, (byte)first) == last[13]) return true;
        return char.IsAsciiLetterOrDigit(first) ? false : null;
    }

    private DateTime? LastCreated(byte[] part)
    {
        for (int at = Cluster - 32; at >= 0; at -= 32) if (part[at] != 0 && part[at + 11] != 0x0F && Created(part.AsSpan(at, 32)) is { } born) return born;
        return null;
    }

    /// <summary>Closer in time than this, a list belongs to the folder unless its first entry says otherwise.</summary>
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    /// <summary>Behind one of the files written last, or near the folder: whichever fits better.</summary>
    private uint? NextList(byte[] part, uint after, HashSet<uint> taken)
    {
        // Deleting a file costs it half of its place. A list at one of the places it may have had can belong to anybody.
        var guess = Continuation(part, after, taken);
        if (guess is { } sure && sure.Apart < Soon) return sure.Cluster;
        var near = NextEntries(part, after, taken);
        return (guess, near) switch { ({ } g, { } n) => n.Apart <= g.Apart ? n.Cluster : g.Cluster, ({ } g, null) => g.Cluster, (null, { } n) => n.Cluster, _ => null };
    }

    /// <summary>
    /// When a folder is full, Windows takes the next free cluster for it: the one behind the file written last. Of several
    /// matches the one whose first file was created closest in time to the last file here belongs to this folder.
    /// </summary>
    private (TimeSpan Apart, uint Cluster)? Continuation(byte[] part, uint folder, HashSet<uint> taken)
    {
        var last = new List<(uint Start, long Clusters, DateTime Created)>();
        for (int at = Cluster - 32; at >= 0 && last.Count < 3; at -= 32)
        {
            var e = part.AsSpan(at, 32);
            if (e[11] == 0x0F || (e[11] & 0x18) != 0 || Created(e) is not { } born) continue;
            uint start = (uint)U16(e, 20) << 16 | U16(e, 26);
            if (start != 0) last.Add((start, (U32(e, 28) + (long)Cluster - 1) / Cluster, born));
        }
        (TimeSpan Apart, uint Cluster)? best = null;
        foreach (var (start, clusters, born) in last)
        {
            // The folder itself lies where Windows was writing at that time, so the nearest candidate is nearly always the one.
            foreach (uint place in Candidates(start).OrderBy(c => Math.Abs((long)c - folder)))
            {
                for (long c = Math.Max(2, place + clusters - 2), end = place + clusters + 64; c < end && c < _fat.Length; c++)
                {
                    if (!EntriesAt((uint)c, taken)) continue;
                    var (head, first) = _lists[(uint)c];
                    if (Follows(part.AsSpan(Cluster - 32), head) is { } sure) { if (sure) return (TimeSpan.Zero, (uint)c); continue; }
                    if (first is not { } time) continue;
                    var apart = (time - born).Duration();
                    if (best is null || apart < best.Value.Apart) best = (apart, (uint)c);
                }
                if (best is { } close && close.Apart < Soon) break;
            }
            if (best is not null) break;
        }
        return best;
    }

    /// <summary>
    /// The next cluster of entries, wherever it is within reach. Giving up earlier loses the rest of the folder: 0.193 did after some
    /// seconds and found 2940 files of 7178. Behind the folder first; before it only when nothing fits there, because Windows fills
    /// the gaps of deleted files only later.
    /// </summary>
    private (TimeSpan Apart, uint Cluster)? NextEntries(byte[] part, uint after, HashSet<uint> taken)
    {
        var ended = LastCreated(part);
        // In small clusters the same number of them is little room, and a folder that grew slowly goes on farther away.
        foreach (var (back, begin) in Cluster <= 8192 ? new[] { (false, 0), (true, 0), (false, 1), (false, 2), (false, 3) } : [(false, 0), (true, 0)])
        {
            (TimeSpan Apart, uint Cluster)? best = null;
            foreach (uint c in ListsNear(after + (uint)begin * Reach, back, taken))
            {
                var (head, first) = _lists[c];
                if (Follows(part.AsSpan(Cluster - 32), head) is { } sure) { if (sure) return (TimeSpan.Zero, c); continue; }
                if (first is not { } time || ended is not { } last) return (Soon, c); // nothing tells them apart
                var apart = (time - last).Duration();
                if (apart < Soon) return (apart, c);
                if (best is null || apart < best.Value.Apart) best = (apart, c);
            }
            if (best is not null) return best;
        }
        return null;
    }

    private const int Reach = 65536;

    /// <summary>From the nearest outwards. Each place is looked at once for all folders, and small clusters are read many at a time.</summary>
    private IEnumerable<uint> ListsNear(uint from, bool back, HashSet<uint> taken)
    {
        for (int n = 1; n <= Reach; n++)
        {
            long at = back ? (long)from - n : (long)from + n;
            if (at < 2 || at >= _fat.Length) yield break;
            uint c = (uint)at;
            if (_fat[c] != 0 || taken.Contains(c)) continue;
            Sift(c, back);
            if (EntriesAt(c, taken)) yield return c;
        }
    }

    private byte[]? _chunk;
    private void Sift(uint c, bool back)
    {
        int many = Cluster <= 8192 ? (1 << 20) / Cluster : 1;
        _noEntries ??= new(_fat.Length);
        _sifted ??= new(_fat.Length);
        if (many == 1 || _sifted[c]) return;
        _chunk ??= new byte[many * Cluster];
        uint begin = back ? (uint)Math.Max(2, (long)c - many + 1) : c;
        int n = back ? (int)(c - begin + 1) : (int)Math.Min(many, _fat.Length - (long)c);
        Source.Read(Offset(begin), _chunk.AsSpan(0, n * Cluster));
        for (int k = 0; k < n; k++)
        {
            long at = (long)begin + k;
            var head = _chunk.AsSpan(k * Cluster, Math.Min(512, Cluster));
            _sifted[at] = true;
            if (_fat[at] == 0 && (head[0] == '.' || !Entries(head))) _noEntries[at] = true;
        }
    }

    private static DateTime? Created(ReadOnlySpan<byte> e) => Date(U16(e, 16), U16(e, 14))?.AddMilliseconds(e[13] < 200 ? e[13] * 10 : 0);

    /// <summary>
    /// Only entries, optionally followed by nothing: random data practically never looks like this. They need not be marked
    /// as deleted, because Windows may drop a folder before it has written the marks.
    /// </summary>
    private static bool Entries(ReadOnlySpan<byte> cluster)
    {
        int count = 0;
        for (int at = 0; at + 32 <= cluster.Length; at += 32)
        {
            var e = cluster.Slice(at, 32);
            if (e[0] == 0) return count > 0 && !cluster[at..].ContainsAnyExcept((byte)0);
            if ((e[11] & 0xC0) != 0 || e[0] < 0x20 && e[0] is not (0x05 or > 0 and <= 20)) return false;
            if (e[11] != 0x0F && e[0] != 0xE5 && e.Slice(0, 11).ContainsAnyInRange((byte)0, (byte)0x1F) && e[0] != 0x05) return false;
            if (e[11] == 0x0F ? e[12] != 0 || e[26] != 0 || e[27] != 0 : Date(U16(e, 24), U16(e, 22)) is null) return false;
            count++;
        }
        return count > 0;
    }

    public override List<LostFile> Deleted(Action<double> progress, CancellationToken token)
    {
        var result = new List<LostFile>();
        var queue = new Queue<(string Path, byte[] Data, bool Deleted, uint Near)>();
        var visited = new HashSet<uint>();
        if (_former) { if (EntriesAt(_rootCluster, visited)) { visited.Add(_rootCluster); queue.Enqueue(("", DeletedFolder(_rootCluster, visited), true, _rootCluster)); } }
        else
        {
            var root = _fat32 ? Chain(_rootCluster) : new byte[_rootBytes];
            if (!_fat32) Source.Read(_rootOffset, root);
            queue.Enqueue(("", root, false, 2));
        }
        var pending = new List<(Item Item, string Path, uint Near)>();
        var anchors = new List<(DateTime Time, uint Start, uint End)>();
        var seeds = Seeds();
        var grown = new List<(string Path, DateTime From, DateTime To)>();
        int nameless = 0;
        bool strayed = false;
        for (int done = 0; ; done++)
        {
            token.ThrowIfCancellationRequested();
            if (!queue.TryDequeue(out var folder))
            {
                if (!seeds.TryDequeue(out uint seed))
                {
                    // A list that no folder has claimed. Its files are as good as the others; the folder is the one that grew at that time.
                    if (_lists.Keys.Where(c => _fat[c] == 0 && !visited.Contains(c)).Select(c => (uint?)c).Min() is not { } alone) break;
                    visited.Add(alone);
                    var born = _lists[alone].First;
                    TimeSpan Away((string Path, DateTime From, DateTime To) g) => born is not { } b ? TimeSpan.MaxValue : b < g.From ? g.From - b : b > g.To ? b - g.To : TimeSpan.Zero;
                    var near = grown.Count > 0 ? grown.MinBy(Away) : default;
                    string place = near.Path is not null && Away(near) < TimeSpan.FromHours(1) ? near.Path : Nameless(++nameless);
                    folder = (place, DeletedFolder(alone, visited), true, alone);
                    goto Read;
                }
                if (!visited.Add(seed)) continue;
                strayed = true;
                // In use although no folder leads to it: the folder above has lost its list.
                folder = !_former && _fat[seed] != 0 ? (Nameless(++nameless), Chain(seed), false, seed) : (Nameless(++nameless), DeletedFolder(seed, visited), true, seed);
            }
        Read:
            DateTime? early = null, late = null;
            // Two deleted folders may have been in the same place one after the other: what lies there belongs to the later one.
            foreach (var item in Items(folder.Data, folder.Deleted).OrderByDescending(i => i.Folder && i.Deleted ? i.Created ?? DateTime.MinValue : DateTime.MaxValue))
            {
                uint start = item.Start;
                if (item.Created is { } made) (early, late) = (early < made ? early : made, late > made ? late : made);
                if (!item.Deleted && start != 0 && item.Created is { } born) anchors.Add((born, start, Behind(start, item.Folder ? 0 : item.Size)));
                if (item.Folder)
                {
                    string path = folder.Path.Length == 0 ? item.Name : folder.Path + "\\" + item.Name;
                    if (!item.Deleted) { if (visited.Add(start)) queue.Enqueue((path, Chain(start), false, start)); continue; }
                    uint? place = Candidates(start).Cast<uint?>().FirstOrDefault(c => _fat[c!.Value] == 0 && IsFolderAt(c.Value));
                    if (place is { } p && visited.Add(p)) queue.Enqueue((path, DeletedFolder(p, visited), true, p));
                    continue;
                }
                if ((AlsoExisting || strayed) && !item.Deleted && item.Size > 0 && start != 0)
                {
                    var used = new List<uint>();
                    for (uint c = start; Exists(c) && used.Count < (item.Size + Cluster - 1) / Cluster; c = _fat[c]) used.Add(c);
                    var pieces = Join(used, item.Size);
                    long covered = pieces.Sum(e => e.Length);
                    result.Add(new LostFile { Name = item.Name, Folder = folder.Path, Size = item.Size, Source = LostSource.FileTable, Existing = true, Guessed = _filled.Contains(start), ModifiedUtc = item.Modified, Newest = item.Modified ?? default, Blocks = Source, Extents = pieces, Intact = covered < item.Size ? (double)covered / item.Size : 1 });
                }
                if (!item.Deleted || item.Size <= 0 || start == 0) continue;
                pending.Add((item, folder.Path, folder.Near));
            }
            if (folder.Deleted && early is { } since && late is { } until) grown.Add((folder.Path, since, until));
            progress(Math.Min(0.8, done / (done + 1.0 + queue.Count + seeds.Count)));
        }

        var located = Locate(pending, anchors, token);
        var neighbours = new Neighbours(Source, (uint)_fat.Length, Cluster, c => Exists(c) && _fat[c] == 0, Offset,
            TimeSpan.FromSeconds(FilmIndexes is null ? 20 : 60), token, TimeSpan.FromSeconds(FilmIndexes is null ? 8 : 40), OnFilms) { Lists = visited };
        neighbours.FindWhole(located.Where(l => Exists(l.Start) && _fat[l.Start] == 0 && Linked(l.Start, l.File.Item.Size) is null)
            .Select(l => new Neighbours.Lost(l.Start, l.File.Item.Size, LostFile.ExtensionOf(l.File.Item.Name), l.File.Item.Created ?? l.File.Item.Modified)));
        var films = Films(located.Select(l => (l.Start, l.File.Item.Size, l.File.Item.Name)).ToList(), neighbours.Taken, token);
        foreach (var film in films.Values) neighbours.Take(film);
        var around = neighbours.GoAround();
        foreach (var ((item, path, _), start) in located)
        {
            bool gone = !Exists(start) || _fat[start] != 0;
            var linked = Linked(start, item.Size);
            bool guessed = linked is null;
            linked ??= films.GetValueOrDefault((start, item.Size));
            bool film = guessed && linked is not null;
            linked ??= around.GetValueOrDefault((start, item.Size));
            result.Add(new LostFile
            {
                Name = item.Name, LetterTold = item.LetterTold, Folder = path, Size = item.Size, Source = LostSource.FileTable, ModifiedUtc = item.Modified,
                Newest = item.Created > item.Modified ? item.Created ?? default : item.Modified ?? default, Blocks = Source, Guessed = guessed, Pieced = film,
                Extents = linked is not null ? Join(linked, item.Size) : Exists(start) ? gone ? [new(Offset(start), Math.Min(item.Size, Cluster))] : Follow(start, item.Size) : [],
                // The start belongs to another file now: where the rest was is unknown.
                Intact = gone ? 0 : 1,
            });
        }
        progress(1);
        return result;
    }

    private IEnumerable<uint> Candidates(uint start)
    {
        if (Exists(start)) yield return start;
        if (!_fat32 || start >> 16 != 0) yield break;
        for (uint high = 1; (high << 16 | start) < _fat.Length; high++) yield return high << 16 | start;
    }

    /// <summary>
    /// Windows removes the upper half of the start when it deletes a file on FAT32, which leaves one candidate every 65536
    /// clusters. First come the files whose place is certain: the half is still there, only one candidate is free, or only
    /// one has content of the right type. FAT hands out space in the order of time, so the others belong next to the files
    /// that were created just before or after them, and never on top of a certain one.
    /// </summary>
    private List<((Item Item, string Path, uint Near) File, uint Start)> Locate(List<(Item Item, string Path, uint Near)> files, List<(DateTime Time, uint Start, uint End)> anchors, CancellationToken token)
    {
        var placed = new List<((Item, string, uint), uint)>();
        // Seen: the places are already the best kind there is. Otherwise nobody has looked at them yet.
        var open = new List<((Item Item, string Path, uint Near) File, List<uint> Places, bool Seen)>();
        var taken = new ClusterSet(_fat.Length);
        var head = new byte[512];
        var heads = new Heads(Source);
        var known = anchors.OrderBy(a => a.Time).ToList();
        void Place((Item Item, string Path, uint Near) file, uint start, List<(DateTime Time, uint Start, uint End)> notes)
        {
            placed.Add((file, start));
            if (!Exists(start) || _fat[start] != 0) return;
            if (file.Item.Created is { } born) notes.Add((born, start, Behind(start, file.Item.Size)));
            // Only the space next to the start is certain enough to keep others away.
            for (long n = Math.Min(1024, (file.Item.Size + Cluster - 1) / Cluster), c = start; n > 0 && c < _fat.Length; c++) if (_fat[c] == 0) { taken.Add((uint)c); n--; }
        }
        // Files are written one behind the other. In the order of time the place of the one before tells where to look first; without
        // that every file costs a read for each of its candidates, which took minutes with 30000 files.
        (DateTime Time, uint Start, uint End)? before = null;
        // Small files of one kind stand at many of the possible places, and then looking at all of them decides nothing. Such files
        // wait until the certain ones are placed. Now and then it is tried again.
        var undecided = new Dictionary<string, int>();
        foreach (var file in files.OrderBy(x => x.Item.Created ?? DateTime.MaxValue))
        {
            token.ThrowIfCancellationRequested();
            uint start = file.Item.Start;
            // Only marking an entry as deleted costs it the upper half; in a folder that was dropped whole it is still there.
            if (!_fat32 || start >> 16 != 0 || !file.Item.Marked || _fat.Length <= 65536) { Place(file, start, anchors); continue; }
            var free = Candidates(start).Where(c => _fat[c] == 0).ToList();
            if (free.Count == 0) { Place(file, start, anchors); continue; }
            if (free.Count == 1) { Place(file, free[0], anchors); continue; }
            string extension = LostFile.ExtensionOf(file.Item.Name);
            var fits = new List<uint>();
            var filled = new List<uint>();
            // Every candidate costs a read, and a large card has more than a hundred. The files that exist tell where Windows
            // was writing at that time: when the content there fits the type, the others need not be looked at.
            if (file.Item.Created is { } then && Hint(then, free) is { } close)
            {
                // Text and unknown types prove little; they are placed at the end, beginning with the nearest place.
                if (!FileCheck.Knows(extension)) { open.Add((file, free, false)); continue; }
                heads.Read(Offset(close), head);
                if (FileCheck.HeaderFits(extension, head) == true) { Place(file, close, anchors); before = (then, close, Behind(close, file.Item.Size)); continue; }
            }
            if (undecided.TryGetValue(extension, out int more) && more > 0) { undecided[extension] = more - 1; open.Add((file, free, false)); continue; }
            foreach (uint c in free)
            {
                var (fit, full, _) = Look(c, extension, file.Item.Size);
                if (fit) fits.Add(c);
                if (full) filled.Add(c);
            }
            if (fits.Count > 1) undecided[extension] = 32; else undecided.Remove(extension);
            if (fits.Count == 1) { Place(file, fits[0], anchors); if (file.Item.Created is { } when) before = (when, fits[0], Behind(fits[0], file.Item.Size)); }
            else open.Add((file, fits.Count > 0 ? fits : filled.Count > 0 ? filled : free, true));
        }

        // The later ones profit from what is known about the earlier ones. They come in the order of time, so their own notes
        // stay sorted; putting each into the long list took minutes with hundreds of thousands of files.
        anchors.Sort((x, y) => x.Time.CompareTo(y.Time));
        var later = new List<(DateTime Time, uint Start, uint End)>();
        foreach (var (file, places, seen) in open.OrderBy(o => o.File.Item.Created ?? DateTime.MaxValue).ToList())
        {
            token.ThrowIfCancellationRequested();
            uint expected = file.Near;
            if (file.Item.Created is { } born)
            {
                var (one, two) = (Nearest(anchors, born), Nearest(later, born));
                if ((one is not { } x ? two : two is not { } y || (x.Time - born).Duration() <= (y.Time - born).Duration() ? one : two) is { } next) expected = Beside(next, born);
            }
            Place(file, seen ? Best(places, expected) : Search(file, places, expected), later);
        }
        return placed;

        // Behind what was written before, in front of what was written after.
        static uint Beside((DateTime Time, uint Start, uint End) a, DateTime time) => a.Time <= time ? a.End : a.Start;

        // Not far in front of the file written before: Windows likes to begin at every 65536th cluster, where all candidates look alike.
        // A little is possible when several programs write at the same time.
        uint? Hint(DateTime time, List<uint> places)
        {
            const int far = 16384;
            var exists = known.Count > 0 ? Nearest(known, time) : null;
            if (before is { } b && !(exists is { } e && (e.Time - time).Duration() < (b.Time - time).Duration()))
            {
                long from = (time - b.Time).Duration() < TimeSpan.FromSeconds(10) ? b.Start - 4096L : b.Start;
                return places.Where(c => c > from && c < b.End + (long)far && !taken.Contains(c)).OrderBy(c => Math.Abs((long)c - b.End)).Select(c => (uint?)c).FirstOrDefault();
            }
            if (exists is not { } old) return null;
            uint near = Beside(old, time);
            uint close = places.MinBy(c => Math.Abs((long)c - near));
            return Math.Abs((long)close - near) < far ? close : null;
        }
        uint Best(List<uint> places, uint expected)
        {
            var untouched = places.Where(c => !taken.Contains(c)).ToList();
            return (untouched.Count > 0 ? untouched : places).MinBy(c => Math.Abs((long)c - expected));
        }
        // Enough: as much as can be asked of this kind of file. Many kinds have no beginning to know them by.
        (bool Fits, bool Full, bool Enough) Look(uint c, string extension, long size)
        {
            heads.Read(Offset(c), head);
            var content = head.AsSpan(0, (int)Math.Min(head.Length, size));
            bool? text = FileCheck.IsText(extension, content);
            bool? header = FileCheck.HeaderFits(extension, head);
            bool fits = header == true || text == true, full = content.ContainsAnyExcept((byte)0) && text != false;
            return (fits, full, header is null && text is null ? full : fits);
        }
        // The same choice as with all places looked at, but from the nearest outwards and only until it is certain: every look
        // is a read, and there can be more than a hundred places for each of hundreds of thousands of files.
        uint Search((Item Item, string Path, uint Near) file, List<uint> places, uint expected)
        {
            string extension = LostFile.ExtensionOf(file.Item.Name);
            List<uint> fits = [], filled = [];
            foreach (uint c in places.OrderBy(c => Math.Abs((long)c - expected)))
            {
                var (fit, full, enough) = Look(c, extension, file.Item.Size);
                if (enough && !taken.Contains(c)) return c;
                if (fit) fits.Add(c);
                if (full) filled.Add(c);
            }
            return Best(fits.Count > 0 ? fits : filled.Count > 0 ? filled : places, expected);
        }
    }

    /// <summary>
    /// Beginnings of files. Small ones lie side by side, and a stick takes nearly as long for 512 bytes as for 64 KB. So a place near
    /// one of the last is read together with its surroundings; far ones, like those of large photos, alone.
    /// </summary>
    private sealed class Heads(IBlockSource source)
    {
        private const int Block = 64 << 10, Kept = 64;
        private readonly Dictionary<long, byte[]> _blocks = [];
        private readonly Queue<long> _order = new();
        private long _last = long.MinValue / 2;

        public void Read(long offset, byte[] head)
        {
            long number = offset / Block;
            int inside = (int)(offset % Block);
            bool near = Math.Abs(offset - _last) < 4 * Block;
            _last = offset;
            if (!_blocks.TryGetValue(number, out var block))
            {
                if (!near || inside + head.Length > Block || (number + 1) * Block > source.Length) { source.Read(offset, head); return; }
                block = _order.Count >= Kept && _blocks.Remove(_order.Dequeue(), out var old) ? old : new byte[Block];
                source.Read(number * Block, block);
                _blocks[number] = block;
                _order.Enqueue(number);
            }
            if (inside + head.Length > Block) source.Read(offset, head); else block.AsSpan(inside, head.Length).CopyTo(head);
        }
    }

    /// <summary>The cluster behind a file that lies in one piece.</summary>
    private uint Behind(uint start, long size) => (uint)Math.Min(uint.MaxValue, start + Math.Max(1, (size + Cluster - 1) / Cluster));

    /// <summary>The file created closest in time.</summary>
    private static (DateTime Time, uint Start, uint End)? Nearest(List<(DateTime Time, uint Start, uint End)> sorted, DateTime time)
    {
        if (sorted.Count == 0) return null;
        int low = 0, high = sorted.Count;
        while (low < high) { int mid = (low + high) / 2; if (sorted[mid].Time < time) low = mid + 1; else high = mid; }
        if (low == sorted.Count) return sorted[^1];
        return low == 0 || sorted[low].Time - time <= time - sorted[low - 1].Time ? sorted[low] : sorted[low - 1];
    }

    /// <summary>
    /// The clusters of films that were written together with others. The largest come first: what they need is out of the way
    /// then, and the small copy a camera writes beside each film mostly lies in one piece.
    /// </summary>
    private Dictionary<(uint, long), List<uint>> Films(List<(uint Start, long Size, string Name)> files, ClusterSet taken, CancellationToken token)
    {
        var found = new Dictionary<(uint, long), List<uint>>();
        var starts = files.Select(f => f.Start).ToHashSet();
        var used = taken.Copy();
        var search = new FilmSearch(Source, ClusterBase, Cluster, FilmIndexes, FilmPatience ?? (FilmIndexes is null ? FilmSearch.Quick : FilmSearch.Thorough), token, OnFilms);
        var films = files.Where(f => FilmPieces.Has(LostFile.ExtensionOf(f.Name)) && Exists(f.Start) && _fat[f.Start] == 0 && (_links is null || Linked(f.Start, f.Size) is null)).OrderByDescending(f => f.Size).ToList();
        // Those in one piece are recognised at once, and what they need is out of the way of the others then.
        foreach (var (start, size, _) in films)
        {
            token.ThrowIfCancellationRequested();
            var row = new List<uint>();
            for (uint c = start; Exists(c) && row.Count < (size + Cluster - 1) / Cluster; c++) if (_fat[c] == 0) row.Add(c);
            if (!FilmPieces.On(Source, row.ConvertAll(Offset), 0, Cluster, _ => false).Whole(size)) continue;
            found[(start, size)] = row;
            used.UnionWith(row);
        }
        foreach (var (start, size, _) in films)
        {
            if (found.ContainsKey((start, size)) || used.Contains(start)) continue;
            if (search.Tired) { FilmsLeft++; continue; }
            long reach = FilmPieces.Reach(size / Cluster);
            var free = new List<uint>();
            int origin = 0;
            for (uint c = (uint)Math.Max(2, start - reach); Exists(c) && c < start + reach; c++)
            {
                if (c == start) origin = free.Count;
                if (_fat[c] == 0 && !used.Contains(c)) free.Add(c);
            }
            var film = FilmPieces.On(Source, free.ConvertAll(Offset), origin, Cluster, n => free[n] != start && starts.Contains(free[n]), search);
            if (film.Find(size, token) is not { } pieces) { if (search.Tired) FilmsLeft++; continue; }
            uint At(int n) => free[(n + origin) % free.Count];
            var clusters = pieces.Select(At).ToList();
            found[(start, size)] = clusters;
            used.UnionWith(pieces.Where(n => !film.Doubtful.Contains(n)).Select(At));
        }
        return found;
    }

    private List<Extent> Follow(uint start, long size)
    {
        var list = new List<Extent>();
        for (uint c = start; size > 0 && Exists(c); c++)
        {
            if (_fat[c] != 0) continue; // existed before or was written since: either way not part of this file
            long n = Math.Min(size, Cluster);
            if (list.Count > 0 && list[^1] is var last && last.Offset + last.Length == Offset(c)) list[^1] = last with { Length = last.Length + n };
            else list.Add(new(Offset(c), n));
            size -= n;
        }
        return list;
    }

    private static IEnumerable<Item> Items(byte[] data, bool parentDeleted)
    {
        var items = Entries(data, parentDeleted).ToList();
        if (!items.Any(i => i.Headless)) return items;
        var letters = FirstLetter.Find(items.Select(i => new FirstLetter.Name(i.Name, i.Folder, i.Headless)).ToList());
        for (int i = 0; i < items.Count; i++) if (letters[i] is { } letter) items[i] = items[i] with { Name = letter + items[i].Name[1..], LetterTold = true };
        return items;
    }

    private static IEnumerable<Item> Entries(byte[] data, bool parentDeleted)
    {
        var parts = new List<(byte Sum, string Text)>();
        for (int at = 0; at + 32 <= data.Length; at += 32)
        {
            var e = data.AsSpan(at, 32);
            if (e[0] == 0) yield break;
            if (e[11] == 0x0F)
            {
                byte[] text = [.. e.Slice(1, 10), .. e.Slice(14, 12), .. e.Slice(28, 4)];
                if (parts.Count > 0 && parts[^1].Sum != e[13]) parts.Clear();
                parts.Add((e[13], Encoding.Unicode.GetString(text)));
                continue;
            }
            var item = Read(e, parts, parentDeleted);
            parts.Clear();
            if (item is not null) yield return item;
        }
    }

    private static Item? Read(ReadOnlySpan<byte> e, List<(byte Sum, string Text)> parts, bool parentDeleted)
    {
        if (e[0] == '.' || (e[11] & 0x08) != 0 || (e[11] & 0xC0) != 0) return null;
        bool deleted = e[0] == 0xE5;
        // The long name lies in front of the entry, its end first.
        string name = string.Concat(parts.AsEnumerable().Reverse().Select(p => p.Text));
        int end = name.IndexOf('\0');
        if (end >= 0) name = name[..end];
        name = name.TrimEnd('\uFFFF');
        if (parts.Count > 0 && name.Length > 0)
        {
            // The checksum covers the short name, whose first letter was replaced by the mark "deleted".
            byte sum = parts[0].Sum;
            var copy = e[..11].ToArray();
            char first = char.ToUpperInvariant(name.FirstOrDefault(c => c is not ('.' or ' ')));
            copy[0] = deleted ? first < 128 ? (byte)first : copy[0] : copy[0];
            byte check = 0;
            foreach (byte c in copy) check = (byte)(((check & 1) << 7) + (check >> 1) + c);
            if (check != sum && (!deleted || first < 128 && char.IsAsciiLetterOrDigit(first))) name = "";
        }
        bool headless = deleted && name.Length == 0;
        if (name.Length == 0)
        {
            string Part(ReadOnlySpan<byte> s, bool lower) { string t = Encoding.Latin1.GetString(s).TrimEnd(); return lower ? t.ToLowerInvariant() : t; }
            string stem = (deleted ? "_" : Part(e[..1], (e[12] & 8) != 0)) + Part(e.Slice(1, 7), (e[12] & 8) != 0), ext = Part(e.Slice(8, 3), (e[12] & 16) != 0);
            if (stem.Any(char.IsControl) || ext.Any(char.IsControl)) return null;
            name = ext.Length > 0 ? stem + "." + ext : stem;
        }
        return new(name, (e[11] & 0x10) != 0, (uint)U16(e, 20) << 16 | U16(e, 26), U32(e, 28), Date(U16(e, 24), U16(e, 22)), Created(e), deleted || parentDeleted, deleted) { Headless = headless };
    }

    /// <summary>FAT keeps local time.</summary>
    internal static DateTime? Date(int date, int time)
    {
        if (date == 0) return null;
        try { return new DateTime(1980 + (date >> 9), date >> 5 & 15, date & 31, time >> 11, time >> 5 & 63, Math.Min(59, (time & 31) * 2), DateTimeKind.Local).ToUniversalTime(); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}

/// <summary>exFAT only marks the entries as unused; the start, the size and mostly the chain stay readable.</summary>
internal sealed class ExFatVolume : LostVolume
{
    private readonly ClusterTable _fat;
    private readonly ClusterBits _bitmap;
    private readonly uint _root;

    public override int Cluster { get; }
    public override long ClusterBase { get; }
    public override long Clusters { get; }
    public override bool IsFree(long c) => c >= 0 && c < Clusters && (Unused(c) || SearchUnclaimed && _claimed is { } own && !own[c + 2]);
    private bool Unused(long c) => !_bitmap[c];
    private ClusterBits? _claimed;
    /// <summary>The main folder is gone, and with it the way to the map of free space.</summary>
    private readonly bool _rootLost;
    private readonly List<(uint Start, long Size)> _own = [];
    /// <summary>Existing files whose lost chain was filled in by what lies next.</summary>
    private readonly HashSet<uint> _filled = [];

    /// <param name="trusted">The header stands where it belongs. A spare one may be left from an earlier file system and must prove itself.</param>
    public ExFatVolume(IBlockSource source, byte[] b, bool trusted = false) : base(source)
    {
        int sectorShift = b[108], clusterShift = b[109];
        if (sectorShift is < 9 or > 12 || sectorShift + clusterShift > 25) throw new IOException("The file system header is damaged.");
        Cluster = 1 << (sectorShift + clusterShift);
        long fatOffset = (long)U32(b, 80) << sectorShift;
        ClusterBase = (long)U32(b, 88) << sectorShift;
        Clusters = U32(b, 92);
        _root = U32(b, 96);
        if (Clusters <= 0 || Clusters * Cluster > source.Length * 1.05 || ClusterBase >= source.Length) throw new IOException("The file system header is damaged.");
        _fat = ClusterTable.Read(source, fatOffset, Clusters + 2, uint.MaxValue);
        _bitmap = new(Clusters);
        var root = Data(_root, long.MaxValue, false, deleted: false);
        for (int at = 0; at + 32 <= root.Length && root[at] != 0; at += 32)
            if (root[at] == 0x82) _own.Add((U32(root, at + 20), BinaryPrimitives.ReadInt64LittleEndian(root.AsSpan(at + 24))));
        for (int at = 0; at + 32 <= root.Length && root[at] != 0; at += 32)
            if (root[at] == 0x81) { _own.Add((U32(root, at + 20), BinaryPrimitives.ReadInt64LittleEndian(root.AsSpan(at + 24)))); var map = Data(U32(root, at + 20), BinaryPrimitives.ReadInt64LittleEndian(root.AsSpan(at + 24)), true, deleted: false); _bitmap = ClusterBits.Read(new MemoryStream(map), Clusters); return; }
        if (!trusted || Clusters <= 0 || ClusterBase + (Clusters - 1) * Cluster > source.Length || !Exists(_root)) throw new IOException("The map of free space could not be read.");
        _rootLost = MustSearch = AlsoExisting = true;
        BrokenFolders = 1;
    }

    public override void Inspect(CancellationToken token)
    {
        if (_former || _rootLost) return;
        var claimed = new ClusterBits(_fat.Length);
        void Claim(uint start, long size)
        {
            claimed.Set(start, start + (size + Cluster - 1) / Cluster);
        }
        void Links(uint start) { for (uint c = start; Exists(c) && !claimed[c]; c = _fat[c]) claimed[c] = true; }
        foreach (var (start, size) in _own) Claim(start, size);
        Links(_root);
        var visited = new HashSet<uint> { _root };
        var queue = new Queue<byte[]>([Data(_root, long.MaxValue, false, false)]);
        var pieces = new List<(uint Start, long Clusters)>();
        var part = new byte[Cluster];
        int broken = 0, empty = 0;
        while (queue.TryDequeue(out var d))
        {
            token.ThrowIfCancellationRequested();
            for (int at = 0; at + 96 <= d.Length && d[at] != 0; at += 32)
            {
                if ((d[at] & 0x80) == 0 || Set(d, at) is not { } set) continue;
                at += (set.Length / 32 - 1) * 32;
                bool contiguous = (set[33] & 2) != 0, folder = (set[4] & 0x10) != 0;
                uint start = U32(set, 52);
                long size = BinaryPrimitives.ReadInt64LittleEndian(set.AsSpan(56)), need = (size + Cluster - 1) / Cluster;
                if (size <= 0 || !Exists(start)) continue;
                if (contiguous) Claim(start, size);
                else if (!folder) { claimed[start] = true; pieces.Add((start, need)); }
                if (!folder || !visited.Add(start)) continue;
                if (!contiguous)
                {
                    // The next piece of a folder consists of entries again.
                    uint c = start;
                    for (long left = need - 1; left > 0 && Exists(c); left--)
                    {
                        if (_fat[c] == 0)
                        {
                            broken++;
                            uint next = c + 1;
                            for (; Exists(next) && next < c + 65536; next++) { if (Unused(next - 2) || claimed[next]) continue; Source.Read(ClusterBase + (next - 2L) * Cluster, part); if (HoldsEntries(part)) break; }
                            _fat[c] = Exists(next) && next < c + 65536 ? next : uint.MaxValue;
                        }
                        c = _fat[c];
                    }
                    Links(start);
                }
                var data = Data(start, size, contiguous, false);
                if (data.Length == 0 || data[0] == 0) empty++; else queue.Enqueue(data);
            }
        }
        // Files in pieces: where the chain is gone, the next cluster in use that belongs to nobody else.
        foreach (var (start, need) in pieces.OrderBy(p => p.Start))
        {
            token.ThrowIfCancellationRequested();
            uint c = start;
            bool filled = false;
            for (long left = need - 1; left > 0 && Exists(c); left--)
            {
                if (_fat[c] == 0)
                {
                    filled = true;
                    uint next = c + 1;
                    while (Exists(next) && (claimed[next] || Unused(next - 2))) next++;
                    _fat[c] = Exists(next) ? next : uint.MaxValue;
                }
                c = _fat[c];
                if (Exists(c)) claimed[c] = true;
            }
            if (filled) { broken++; _filled.Add(start); }
        }
        if (broken >= 2) TableDamaged = AlsoExisting = true;
        bool unclaimed = false;
        for (long c = 0; c < Clusters; c++)
            if (claimed[c + 2]) _bitmap[c] = true; // the map itself may be damaged
            else if (!Unused(c)) unclaimed = true;
        // An empty folder is nothing special, unless something in use belongs to nobody.
        if (unclaimed && empty > 0) BrokenFolders = 1;
        _claimed = claimed;
    }

    private static ushort U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
    private static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
    private bool Exists(uint c) => c >= 2 && c < _fat.Length;

    private readonly bool _former;

    private ExFatVolume(IBlockSource source, int cluster, long clusterBase, uint root, IReadOnlyList<long> tables) : base(source)
    {
        (Cluster, ClusterBase, Clusters, _root, _former) = (cluster, clusterBase, (source.Length - clusterBase) / cluster, root, true);
        _bitmap = new(Clusters); // nothing is in use any more
        long table = tables.Where(x => x < clusterBase && clusterBase - x >= (Clusters + 2) * 4 * 0.95).DefaultIfEmpty(-1).Max();
        _fat = table < 0 ? new(Clusters + 2) : ClusterTable.Read(source, table, Clusters + 2, uint.MaxValue);
    }

    internal static bool HoldsEntries(ReadOnlySpan<byte> d)
    {
        if ((d[0] & 0x7F) is not (0x05 or 0x40 or 0x41)) return false;
        for (int at = 0; at < 20 * 32 && at + 96 <= d.Length; at += 32) if (Set(d, at) is not null) return true;
        return false;
    }

    /// <summary>The main folder begins with the name of the drive, the map of free space and the table of capital letters.</summary>
    internal static FreeSweep.ExFatRoot? RootAt(ReadOnlySpan<byte> d, long offset)
    {
        uint letters = 0;
        long map = 0;
        for (int at = 0; at < 5 * 32; at += 32)
        {
            if (d[at] == 0x81) map = BinaryPrimitives.ReadInt64LittleEndian(d[(at + 24)..]);
            else if (d[at] == 0x82) letters = U32(d, at + 20);
        }
        return letters >= 2 && letters < 0xFFFFFFF0 && map is > 0 and < 1L << 32 ? new(offset, letters, map) : null;
    }

    /// <summary>
    /// An exFAT file system that was here before the drive was formatted. Its main folder tells the size of the map of free
    /// space, hence that of a cluster, and where the table of capital letters lies, hence the beginning. Without the main
    /// folder every pair of a cluster named by a folder and a beginning of a file votes for one; the right one collects the
    /// most. Files of known types at the places the folders name must confirm it.
    /// </summary>
    internal static ExFatVolume? Former(IBlockSource source, FreeSweep sweep, LostVolume present)
    {
        if (sweep.ExFatFolders.Count + sweep.ExFatRoots.Count == 0) return null;
        var files = new List<(uint Start, string Extension)>();
        var data = new byte[4096];
        foreach (long place in sweep.ExFatFolders.Concat(sweep.ExFatRoots.Select(x => x.Offset)))
        {
            if (files.Count >= 400) break;
            source.Read(place, data);
            for (int at = 0; at + 96 <= data.Length; at += 32)
            {
                if (Set(data, at) is not { } set) continue;
                var text = new StringBuilder();
                for (int i = 64; i < set.Length; i += 32) if (set[i] == 0xC1) text.Append(Encoding.Unicode.GetString(set, i + 2, 30));
                string extension = LostFile.ExtensionOf(text.ToString(0, Math.Min(text.Length, set[35])));
                if ((set[4] & 0x10) == 0 && U32(set, 52) >= 2 && BinaryPrimitives.ReadInt64LittleEndian(set.AsSpan(56)) >= 16 && FileCheck.Knows(extension)) files.Add((U32(set, 52), extension));
                at += (set.Length / 32 - 1) * 32;
            }
        }
        files = files.Distinct().ToList();

        var head = new byte[16];
        int Fits(int size, long start)
        {
            int n = 0;
            foreach (var (cluster, extension) in files) { source.Read(start + (cluster - 2L) * size, head); if (FileCheck.HeaderFits(extension, head) == true) n++; }
            return n;
        }
        (int Size, long Base, int Fits)? best = null;
        void Try(int size, long start)
        {
            if (start <= 0 || (source.Length - start) / size is <= 0 or > 200_000_000) return;
            int fits = Fits(size, start);
            if (best is not { } b || fits > b.Fits) best = (size, start, fits);
        }
        bool named = false;
        foreach (var root in sweep.ExFatRoots.Take(20))
            foreach (long letters in sweep.ExFatLetters.Take(20))
                for (int size = 512; size <= 32 << 20; size *= 2)
                {
                    long start = letters - (root.Letters - 2L) * size;
                    double clusters = (double)(source.Length - start) / size;
                    if (start <= 0 || Math.Abs(clusters / (root.MapBytes * 8.0) - 1) > 0.05 || (root.Offset - start) % size != 0) continue;
                    named = true;
                    Try(size, start);
                }
        bool Sure() => best is { } b && (b.Fits >= 3 && b.Fits * 10 >= files.Count || named && files.Count < 10);
        if (!Sure() && files.Count >= 3)
        {
            // Evenly chosen samples keep this short on large drives.
            var some = files.Where((_, i) => i % (files.Count / 100 + 1) == 0).Select(x => x.Start).Distinct().ToList();
            var heads = sweep.Heads.Where((_, i) => i % (sweep.Heads.Count / 3000 + 1) == 0).Select(h => h.Offset).ToList();
            for (int size = 512; size <= 32 << 20; size *= 2)
            {
                var votes = new Dictionary<long, int>();
                foreach (uint c in some)
                    foreach (long h in heads)
                        if (h - (c - 2L) * size is > 0 and var start) System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(votes, start, out _)++;
                foreach (var v in votes.Where(v => v.Value >= 2).OrderByDescending(v => v.Value).Take(3)) Try(size, v.Key);
            }
        }
        if (!Sure() || best is not { } found) return null;
        // Remains of deleted folders of the present file system: it searches them itself.
        if (present is ExFatVolume && present.Cluster == found.Size && present.ClusterBase == found.Base) return null;
        bool OnGrid(long x) => x >= found.Base && (x - found.Base) % found.Size == 0;
        long main = sweep.ExFatRoots.Select(x => x.Offset).Where(OnGrid).DefaultIfEmpty(-1).First();
        return new(source, found.Size, found.Base, main < 0 ? 0 : (uint)((main - found.Base) / found.Size + 2), sweep.ExFatTables)
        { Stray = sweep.ExFatFolders.Where(OnGrid).Select(x => (x - found.Base) / found.Size).ToList() };
    }

    /// <summary>Whether the table links exactly the clusters the file needs. The new file system may have written over it.</summary>
    private bool Linked(uint start, long size)
    {
        long need = size == long.MaxValue ? (64 << 20) / Cluster + 1 : (size + Cluster - 1) / Cluster, n = 0;
        for (uint c = start; Exists(c) && n < need; c = _fat[c])
        {
            n++;
            if (_fat[c] >= 0xFFFFFFF8) return size == long.MaxValue || n == need;
        }
        return false;
    }

    private (List<Extent> Extents, bool Guessed) Follow(uint start, long size, bool contiguous)
    {
        var list = new List<Extent>();
        bool guessed = false;
        if (_former && !contiguous && !Linked(start, size))
        {
            if (size == long.MaxValue) size = Cluster;
            contiguous = guessed = true;
        }
        for (uint c = start; size > 0 && Exists(c);)
        {
            long offset = ClusterBase + (c - 2L) * Cluster, n = Math.Min(size, Cluster);
            if (list.Count > 0 && list[^1] is var last && last.Offset + last.Length == offset) list[^1] = last with { Length = last.Length + n };
            else list.Add(new(offset, n));
            size -= n;
            if (contiguous) c++;
            else if (Exists(_fat[c])) c = _fat[c];
            else if (size > 0 && size != long.MaxValue && _fat[c] == 0) { c++; guessed = true; } // the chain was cleared
            else break;
        }
        return (list, guessed);
    }

    private byte[] Data(uint start, long size, bool contiguous, bool deleted)
    {
        const long most = 64 << 20;
        var (extents, _) = Follow(start, Math.Min(size, most), contiguous);
        var data = new byte[extents.Sum(e => e.Length)];
        new ExtentStream(Source, extents, data.Length).ReadExactly(data);
        return data;
    }

    /// <summary>The entries of one file, with the mark "in use" set; null when they do not belong together.</summary>
    private static byte[]? Set(ReadOnlySpan<byte> d, int at)
    {
        if (at + 96 > d.Length || (d[at] & 0x7F) != 0x05) return null;
        int more = d[at + 1];
        if (more is < 2 or > 18 || at + (more + 1) * 32 > d.Length || (d[at + 32] & 0x7F) != 0x40) return null;
        var set = d.Slice(at, (more + 1) * 32).ToArray();
        for (int i = 0; i < set.Length; i += 32) set[i] |= 0x80;
        ushort sum = 0;
        for (int i = 0; i < set.Length; i++) if (i is not (2 or 3)) sum = (ushort)((sum << 15 | sum >> 1) + set[i]);
        return sum == U16(set, 2) ? set : null; // otherwise partly overwritten by a newer entry
    }

    /// <summary>The first complete entry may lie a little further on when the folder continues from another cluster.</summary>
    public override bool IsFolder(ReadOnlySpan<byte> d, long cluster) => HoldsEntries(d);

    /// <summary>Stray folders, first those that no other stray folder names.</summary>
    private Queue<uint> Seeds(HashSet<uint> stray)
    {
        var inner = new HashSet<uint>();
        var part = new byte[Cluster];
        foreach (uint c in stray)
        {
            Source.Read(ClusterBase + (c - 2L) * Cluster, part);
            for (int at = 0; at + 96 <= part.Length && part[at] != 0; at += 32) if (Set(part, at) is { } set && (set[4] & 0x10) != 0) inner.Add(U32(set, 52));
        }
        return new(stray.Where(c => !inner.Contains(c)).Order().Concat(stray.Where(inner.Contains).Order()));
    }

    public override List<LostFile> Deleted(Action<double> progress, CancellationToken token)
    {
        var result = new List<LostFile>();
        var queue = new Queue<(string Path, byte[] Data, bool Deleted)>();
        if (!_former || _root != 0) queue.Enqueue(("", Data(_root, long.MaxValue, false, false), _former));
        var visited = new HashSet<uint> { _root };
        var stray = Stray.Select(c => (uint)(c + 2)).ToHashSet();
        var seeds = Seeds(stray);
        int nameless = 0;
        bool strayed = false;
        for (int done = 0; ; done++)
        {
            token.ThrowIfCancellationRequested();
            if (!queue.TryDequeue(out var folder))
            {
                if (!seeds.TryDequeue(out uint seed)) break;
                if (!visited.Add(seed)) continue;
                using var joined = new MemoryStream();
                var part = new byte[Cluster];
                // A folder that has filled its cluster usually goes on in the next one.
                for (uint c = seed; ;)
                {
                    Source.Read(ClusterBase + (c - 2L) * Cluster, part);
                    joined.Write(part);
                    if (part[Cluster - 32] == 0 || !stray.Contains(++c) || !visited.Add(c)) break;
                }
                strayed = true;
                folder = (Nameless(++nameless), joined.ToArray(), !_rootLost && (_former || Unused(seed - 2)));
            }
            var d = folder.Data;
            var gone = new List<(DateTime Created, string Name, uint Start, long Size, bool Contiguous)>();
            void Enter(string name, uint start, long size, bool contiguous, bool deleted)
            {
                if (!Exists(start) || !visited.Add(start) || deleted && !IsFree(start - 2)) return;
                if (stray.Count > 0) foreach (var e in Follow(start, Math.Min(size, 64 << 20), contiguous).Extents) for (long o = e.Offset; o < e.Offset + e.Length; o += Cluster) visited.Add((uint)((o - ClusterBase) / Cluster + 2));
                queue.Enqueue((folder.Path.Length == 0 ? name : folder.Path + "\\" + name, Data(start, size, contiguous, deleted), deleted));
            }
            for (int at = 0; at + 96 <= d.Length; at += 32)
            {
                if (d[at] == 0) break;
                if (Set(d, at) is not { } set) continue;
                int more = d[at + 1];
                bool deleted = (d[at] & 0x80) == 0 || folder.Deleted;
                var text = new StringBuilder();
                for (int i = 64; i < set.Length; i += 32) if (set[i] == 0xC1) text.Append(Encoding.Unicode.GetString(set, i + 2, 30));
                string name = text.ToString(0, Math.Min(text.Length, set[35]));
                bool contiguous = (set[33] & 2) != 0;
                uint start = U32(set, 52);
                long valid = BinaryPrimitives.ReadInt64LittleEndian(set.AsSpan(40)), size = BinaryPrimitives.ReadInt64LittleEndian(set.AsSpan(56));
                at += more * 32;
                if ((set[4] & 0x10) != 0)
                {
                    if (deleted) gone.Add(((FatVolume.Date(U16(set, 10), U16(set, 8)) ?? DateTime.MinValue).AddMilliseconds(set[20] < 200 ? set[20] * 10 : 0), name, start, size, contiguous));
                    else Enter(name, start, size, contiguous, false);
                    continue;
                }
                if (!deleted && !AlsoExisting && !strayed || size <= 0 || !Exists(start)) continue;
                var (extents, guessed) = Follow(start, size, contiguous);
                guessed |= !deleted && _filled.Contains(start);
                var modified = FatVolume.Date(U16(set, 14), U16(set, 12));
                var created = FatVolume.Date(U16(set, 10), U16(set, 8));
                long covered = extents.Sum(e => e.Length);
                result.Add(new LostFile
                {
                    Name = name, Folder = folder.Path, Size = size, Valid = valid, Source = LostSource.FileTable, Existing = !deleted, ModifiedUtc = modified, Newest = created > modified ? created ?? default : modified ?? default,
                    Blocks = Source, Extents = extents, Guessed = guessed, Intact = covered < size ? (double)covered / size : 1,
                });
            }
            // Of two that were in the same place one after the other, what lies there belongs to the later one.
            foreach (var g in gone.OrderByDescending(g => g.Created)) Enter(g.Name, g.Start, g.Size, g.Contiguous, true);
            progress(Math.Min(0.99, done / (done + 1.0 + queue.Count + seeds.Count)));
        }
        return result;
    }
}
