using System.Buffers.Binary;
using System.Management;
using System.Security.Principal;
using System.Text;

namespace Volt.Windows.Recovery;

/// <summary>The small "$I" file of the recycle bin: original path, size and time of deletion.</summary>
public static class RecycleInfo
{
    public static (string Path, long Size, DateTime? DeletedUtc)? Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length < 28) return null;
        long version = BinaryPrimitives.ReadInt64LittleEndian(d), size = BinaryPrimitives.ReadInt64LittleEndian(d[8..]), time = BinaryPrimitives.ReadInt64LittleEndian(d[16..]);
        if (version is not (1 or 2)) return null;
        var text = version == 1 ? d[24..] : d[28..];
        if (version == 2) text = text[..(int)Math.Min(text.Length, BinaryPrimitives.ReadUInt32LittleEndian(d[24..]) * 2L)];
        string path = Encoding.Unicode.GetString(text[..(text.Length / 2 * 2)]);
        int end = path.IndexOf('\0');
        if (end >= 0) path = path[..end];
        return path.Length < 3 || path[1] != ':' && !path.StartsWith('\\') ? null : (path, size, time > 0 && time < DateTime.MaxValue.ToFileTimeUtc() ? DateTime.FromFileTimeUtc(time) : null);
    }
}

public sealed record RecoveryOptions
{
    /// <summary>For tests: how long films in pieces may take; null = as is sensible.</summary>
    public TimeSpan? FilmPatience { get; init; }
    /// <summary>Also look through the free space for tables from before formatting and for files that no table knows; reads all of it.</summary>
    public bool ByContent { get; init; }
    public bool ShadowCopies { get; init; } = true;
    /// <summary>Also list files of Windows and programs.</summary>
    public bool SystemFiles { get; init; }
}

/// <param name="Trim">Windows tells this drive which space is free, so deleted data is usually gone.</param>
/// <param name="ShadowCopies">Shadow copies that were looked through.</param>
/// <param name="LostUnlisted">Lost files of no usual personal kind; only counted, there can be a million of them.</param>
/// <param name="BrokenRecords">Damaged records of the file table: files whose name and place are lost.</param>
/// <param name="BrokenFolders">Folders of FAT or exFAT whose list of contents is gone.</param>
/// <param name="FilmsLeft">Films in pieces the quick search had no time for.</param>
/// <param name="TableDamaged">The table of clusters is damaged; existing files are listed as well.</param>
/// <param name="Share">Share of the drive the thorough search has gone through; below 1 when it was ended early.</param>
/// <param name="Hidden">Files of Windows and programs that were left out.</param>
public sealed record RecoveryResult(List<LostFile> Files, bool? Trim, bool? Rotating, int ShadowCopies, long BadBytes, int Hidden = 0, int LostUnlisted = 0, int BrokenRecords = 0, int BrokenFolders = 0, bool TableDamaged = false, double Share = 1, int FilmsLeft = 0);

/// <param name="Complete">Checked and whole, or whole as far as anybody can tell.</param>
/// <param name="Broken">Written, but damaged: overwritten before, or with places the drive could not read.</param>
/// <param name="Stopped">Why it ended before the last file: "user", "full" (no room left), "target" or "source" (that drive is gone). Null when it went through.</param>
/// <param name="TooLarge">Files the target cannot take because of their size (FAT32: 4 GB); counted in Failed as well.</param>
/// <param name="Saved">The files that are done, so that the rest can follow later.</param>
public sealed record RestoreResult(int Written, int Complete, int Broken, int Failed, long Bytes, IReadOnlyList<string> Errors, string? Stopped = null, int TooLarge = 0)
{
    public IReadOnlyList<LostFile> Saved { get; init; } = [];
}

/// <summary>
/// Looks for lost files from the surest way to the least sure: recycle bin, shadow copies, records of deleted files, and
/// the content of free space. The searched drive is only read; saving to it is refused.
/// </summary>
public sealed class FileRecovery : IDisposable
{
    private readonly List<IBlockSource> _open = [];
    private readonly string _root;

    private readonly bool _image;
    /// <summary>Room on a disk without a partition instead of a drive.</summary>
    private readonly LostPartition? _part;

    /// <param name="root">"D:\", a folder to which a volume is mounted, the image file of a volume, or the address of a <see cref="LostPartition"/>.</param>
    public FileRecovery(string root)
    {
        _part = LostPartition.Parse(root);
        _image = _part is null && File.Exists(root);
        _root = _part is not null || _image || root.EndsWith('\\') ? root : root + "\\";
    }

    internal static string DeviceOf(string root)
    {
        if (root.Length == 3 && root[1] == ':') return $@"\\.\{root[..2]}";
        var name = new StringBuilder(64);
        if (!GetVolumeNameForVolumeMountPoint(root, name, name.Capacity)) throw new IOException("This is not a drive.");
        return name.ToString().TrimEnd('\\');
    }

    /// <summary>"raw" or "locked" for a drive that is there but cannot be opened by Windows; null for an empty card reader.</summary>
    public static string? Unopened(string root)
    {
        try
        {
            using var source = new VolumeSource(DeviceOf(root));
            LostVolume.Open(source);
            return "raw"; // the header is fine, but Windows does not get along with the rest
        }
        catch (LockedVolumeException) { return "locked"; }
        catch (NotSupportedException) { return "raw"; }
        catch (IOException ex) { return ex.Message.StartsWith("The drive", StringComparison.Ordinal) ? null : "raw"; }
    }

    /// <param name="finish">
    /// Ends the thorough search early and works out what it has found so far. Reading a large drive takes hours; nobody
    /// should have to choose between waiting for the end and losing everything.
    /// </param>
    public RecoveryResult Scan(RecoveryOptions options, IProgress<RecoveryProgress>? progress, CancellationToken token, CancellationToken finish = default)
    {
        var files = _image || _part is not null ? [] : Bin(_root);
        progress?.Report(new("bin", 1, files.Count));
        // Opening already reads the map of free space, the folders or the whole table; on a large drive that is most of the time.
        progress?.Report(new("table", 0, files.Count));
        IBlockSource source = _image ? new ImageSource(_root) : new VolumeSource(_part?.Device ?? DeviceOf(_root));
        _open.Add(source);
        var drive = source as VolumeSource;
        var whole = source;
        if (_part is not null) source = new PartSource(source, _part.Start, _part.Length);
        var volume = Open(source);
        // Nobody can reach any file of a lost partition or of a copy in any other way. A copy is made because a drive is dying,
        // and then the ordinary files are what matters most.
        if (_part is not null || _image) volume.AlsoExisting = true;
        volume.OnlyPersonal = !options.SystemFiles;
        bool unknown = volume is UnknownVolume;
        bool thorough = options.ByContent;
        volume.Inspect(token);
        if (volume.MustSearch) thorough = true;
        if (thorough || volume.AlsoExisting) volume.FindUnclaimed(token);
        // Windows cannot open this drive and the table has lost files as well: the quick way would miss too much.
        if (volume.AlsoExisting && volume.BrokenRecords > 0) thorough = true;
        volume.SearchUnclaimed = thorough;
        // Without any header there is no other way than reading everything.
        var sweep = thorough || unknown ? FreeSweep.Run(volume, source, (p, n) => progress?.Report(new("sweep", p, n)), token, finish) : null;
        volume.SearchUnclaimed = false; // whether a deleted file has been written over is a different question
        if (sweep is not null) (volume as UnknownVolume)?.Align(sweep);
        // A partition whose place nobody knew, or the copy of a whole disk: its files have names and folders, which their content alone does not tell.
        var inside = unknown && sweep is not null ? Inside(whole, sweep.Volumes, _part?.Start ?? 0, source.Length, options, _image ? 8 : drive?.Parallel ?? 8, drive?.Gap ?? 0, (p, n) => progress?.Report(new("table", p, n)), token) : [];
        if (sweep is not null) (volume.Stray, volume.StrayIndexes, volume.FilmIndexes) = (sweep.Folders, sweep.Indexes, sweep.Films);
        volume.OnFilms = p => progress?.Report(new("films", p, files.Count));
        volume.FilmPatience = options.FilmPatience;
        var table = volume.Deleted(p => progress?.Report(new("table", p, files.Count)), token);
        foreach (var (records, size) in sweep is null ? [] : new[] { (sweep.Records, FreeSweep.Record), (sweep.LargeRecords, FreeSweep.LargeRecord) })
        {
            if (NtfsVolume.Former(source, records, sweep!.Indexes, size) is not { } former) continue;
            former.OnlyPersonal = volume.OnlyPersonal;
            var present = table.Concat(inside.Select(x => x.Here)).Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            table.AddRange(former.All(p => progress?.Report(new("table", p, table.Count)), token).Where(x => !present.Contains(Key(x))));
        }
        if (sweep is not null)
            foreach (var earlier in Former(source, sweep, volume))
            {
                earlier.FilmIndexes = sweep.Films;
                var present = table.Concat(inside.Select(x => x.Here)).Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
                table.AddRange(earlier.Deleted(p => progress?.Report(new("table", p, table.Count)), token).Where(x => !present.Contains(Key(x))));
            }
        int copies = 0;
        if (options.ShadowCopies && !_image && _part is null && volume is NtfsVolume live) copies = Shadows(live, files, progress, token);

        // A file that a shadow copy still has complete need not be shown a second time as a deleted record.
        var better = files.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The size first: a key for each of half a million files is a lot of text for nothing.
        var sizes = files.Select(f => f.Size).ToHashSet();
        table.RemoveAll(f => sizes.Contains(f.Size) && better.Contains(Key(f)));
        Tidy();
        Assess(volume, table, _image ? 8 : drive?.Parallel ?? 8, p => progress?.Report(new("check", p, files.Count + table.Count)), token, sweep, drive?.Gap ?? 0);
        int unlisted = options.SystemFiles ? 0 : table.RemoveAll(f => f.State == LostState.Lost && f.Kind == "other");
        files.AddRange(table);
        files.AddRange(inside.Select(x => x.File).Where(f => options.SystemFiles || f.State != LostState.Lost || f.Kind != "other"));
        volume.SearchUnclaimed = true;
        if (sweep is not null)
        {
            var content = Content(volume, source, sweep, [.. table, .. inside.Select(x => x.Here)], (p, n) => progress?.Report(new("content", p, files.Count + n)), token);
            volume.NameFound(content);
            files.AddRange(content);
        }
        Tidy();
        return new(files, drive?.Trim, drive?.Rotating, copies, source.BadBytes, volume.Hidden, unlisted, volume.BrokenRecords, volume.BrokenFolders, volume.TableDamaged, sweep?.Share ?? 1, sweep is null ? volume.FilmsLeft : 0);
    }

    /// <summary>Several partitions may have the same folders and names; saved into one place, they would be mixed up.</summary>
    internal static string Apart(int number, LostPartition part, string folder)
    {
        double mb = part.Length / (double)(1 << 20);
        string size = mb >= 1024 ? $"{(mb / 1024).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} GB" : $"{mb.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} MB";
        return $"{number} - {part.FileSystem} {size}\\{folder}".TrimEnd('\\');
    }

    /// <summary>The files of partitions that were met on the way.</summary>
    /// <returns>Each file, and a stand-in for it whose place counts from the beginning of the searched room.</returns>
    private static List<(LostFile File, LostFile Here)> Inside(IBlockSource whole, List<long> places, long from, long length, RecoveryOptions options, int parallel, int gap, Action<double, int> progress, CancellationToken token)
    {
        var all = new List<(LostFile, LostFile)>();
        var parts = LostPartitions.Among(whole, places, from, from + length).Where(p => p.FileSystem != "BitLocker").ToList();
        foreach (var (number, p) in parts.Index())
        {
            try
            {
                var volume = Open(new PartSource(whole, p.Start, p.Length));
                if (volume is UnknownVolume) continue;
                (volume.AlsoExisting, volume.OnlyPersonal) = (true, !options.SystemFiles);
                volume.Inspect(token);
                volume.FindUnclaimed(token);
                var own = volume.Deleted(x => progress(x, all.Count), token);
                Assess(volume, own, parallel, _ => { }, token, null, gap);
                foreach (var f in own)
                {
                    all.Add((f, new() { Name = f.Name, Folder = f.Folder, ModifiedUtc = f.ModifiedUtc, Source = f.Source, Size = f.Size, State = f.State, Guessed = f.Guessed, Extents = [.. f.Extents.Select(e => e.Offset < 0 ? e : e with { Offset = e.Offset + p.Start - from })] }));
                    if (parts.Count > 1) f.Folder = Apart(number + 1, p, f.Folder);
                }
            }
            catch (Exception ex) when (ex is IOException and not DriveGoneException or NotSupportedException) { /* its files are still looked for by their content */ }
        }
        return all;
    }

    /// <summary>
    /// Reading a table of a million records leaves several times as much rubbish as results, and with plenty of memory in the PC
    /// .NET does not hurry to clear it. The finds stay on the page for a long time, so the rest is given back to the PC.
    /// </summary>
    private static void Tidy()
    {
        if (GC.GetTotalMemory(forceFullCollection: false) > 100L << 20) GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    /// <summary>The volume as it is, by its spare header, or as an unknown one.</summary>
    internal static LostVolume Open(IBlockSource source)
    {
        try { return LostVolume.Open(source); }
        catch (Exception ex) when (ex is IOException and not LockedVolumeException or NotSupportedException) { return DamagedVolume.BySpareHeader(source) ?? new UnknownVolume(source); }
    }

    /// <summary>FAT and exFAT from before formatting, also below another kind of file system.</summary>
    internal static IEnumerable<LostVolume> Former(IBlockSource source, FreeSweep sweep, LostVolume present)
    {
        if (FatVolume.Former(source, sweep, present) is { } fat) yield return fat;
        if (ExFatVolume.Former(source, sweep, present) is { } exfat) yield return exfat;
    }

    /// <summary>The same file in the finds of two searches.</summary>
    public static string Key(LostFile f) => $"{f.Folder}\\{f.Name}|{f.Size}|{f.ModifiedUtc?.Ticks}";

    // ---- recycle bin ----
    /// <summary>
    /// The bins of all accounts, the present one first. On a drive from another PC, or after Windows has been installed anew, what
    /// was deleted lies in the bin of an account that no longer exists, and the Explorer does not show it.
    /// </summary>
    internal static List<LostFile> Bin(string root)
    {
        var list = new List<LostFile>();
        string bin = Path.Combine(root, "$Recycle.Bin"), present = WindowsIdentity.GetCurrent().User?.Value ?? "";
        List<string> folders;
        try { folders = Directory.Exists(bin) ? [.. Directory.EnumerateDirectories(bin, "S-*").OrderByDescending(d => Path.GetFileName(d).Equals(present, StringComparison.OrdinalIgnoreCase)), bin] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return list; }
        foreach (string folder in folders)
            try { list.AddRange(BinFolder(folder)); }
            catch (IOException) { } catch (UnauthorizedAccessException) { } // without administrator rights the others are closed
        return list;
    }

    /// <summary>
    /// The bin of one user. For every deleted thing there are two: "$R..." is the thing itself, "$I..." a note with its name and
    /// place. Each stands for itself: one that cannot be read must not hide the others. Without a readable note the Explorer does
    /// not show a thing at all; here it is listed under the name it has in the bin.
    /// </summary>
    internal static List<LostFile> BinFolder(string folder)
    {
        var list = new List<LostFile>();
        var there = new DirectoryInfo(folder).EnumerateFileSystemInfos("$R*").ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        foreach (string note in Directory.EnumerateFiles(folder, "$I*").ToList())
        {
            string name = "$R" + Path.GetFileName(note)[2..];
            if (!there.TryGetValue(name, out var thing)) continue;
            (string Path, long Size, DateTime? DeletedUtc)? read = null;
            try { read = RecycleInfo.Parse(File.ReadAllBytes(note)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (read is not { } r) continue;
            there.Remove(name);
            string relative = r.Path.Length > 2 && r.Path[1] == ':' ? r.Path[2..].Trim('\\') : r.Path.Trim('\\');
            Take(thing, relative, r.DeletedUtc, note, known: true);
        }
        foreach (var thing in there.Values) Take(thing, thing.Name, null, null, known: false);
        return list;

        void Take(FileSystemInfo thing, string relative, DateTime? deleted, string? note, bool known)
        {
            if (thing is FileInfo single) { Add(single, Path.GetFileName(relative), Path.GetDirectoryName(relative) ?? "", deleted, note, known); return; }
            var open = new Stack<DirectoryInfo>([(DirectoryInfo)thing]);
            while (open.TryPop(out var d))
                try
                {
                    foreach (var entry in d.EnumerateFileSystemInfos("*", new System.IO.EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
                        if (entry is FileInfo f) Add(f, f.Name, Path.Combine(relative, Path.GetDirectoryName(Path.GetRelativePath(thing.FullName, f.FullName)) ?? ""), deleted, null, known);
                        else if ((entry.Attributes & FileAttributes.ReparsePoint) == 0) open.Push((DirectoryInfo)entry); // a link would lead to files that were never deleted
                }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // Size and date come with the listing of the folder; asking for every file would take a minute on a hard disk.
        void Add(FileInfo f, string name, string place, DateTime? deleted, string? note, bool known) => list.Add(new LostFile
        {
            Name = name, Folder = place, FolderUnknown = !known, Size = f.Length, ModifiedUtc = f.LastWriteTimeUtc, DeletedUtc = deleted, Source = LostSource.RecycleBin, State = LostState.Whole, LivePath = f.FullName, InfoPath = note,
        });
    }

    // ---- shadow copies ----
    private int Shadows(NtfsVolume live, List<LostFile> files, IProgress<RecoveryProgress>? progress, CancellationToken token)
    {
        var devices = new List<string>();
        try
        {
            var name = new StringBuilder(64);
            if (!GetVolumeNameForVolumeMountPoint(_root, name, name.Capacity)) return 0;
            using var search = new ManagementObjectSearcher("SELECT DeviceObject, VolumeName, InstallDate FROM Win32_ShadowCopy");
            using var found = search.Get();
            devices = found.Cast<ManagementObject>().Where(o => string.Equals(o["VolumeName"]?.ToString(), name.ToString(), StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(o => o["InstallDate"]?.ToString(), StringComparer.Ordinal).Select(o => o["DeviceObject"]!.ToString()!).ToList();
        }
        catch (ManagementException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }

        int read = 0;
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < devices.Count; i++)
            try
            {
                var source = new VolumeSource(devices[i]);
                _open.Add(source);
                if (LostVolume.Open(source) is not NtfsVolume copy) continue;
                copy.OnlyPersonal = live.OnlyPersonal;
                int at = i;
                foreach (var f in copy.MissingIn(live.Existing, p => progress?.Report(new("shadow", (at + p) / devices.Count, files.Count)), token))
                {
                    string path = Path.Combine(f.Folder, f.Name);
                    // Programs often save by replacing the file; then it is not lost. The newest copy of a file wins.
                    if (f.FolderUnknown || f.Folder.StartsWith("$", StringComparison.Ordinal) || f.Folder.StartsWith("System Volume Information", StringComparison.OrdinalIgnoreCase) || !known.Add(path) || File.Exists(_root + path)) continue;
                    f.State = f.Encrypted ? LostState.Damaged : LostState.Whole;
                    files.Add(f);
                }
                read++;
            }
            catch (IOException) { /* a copy may disappear at any time */ }
            catch (NotSupportedException) { }
        return read;
    }

    // ---- judgement ----
    internal static void Assess(LostVolume volume, List<LostFile> files, int parallel, Action<double> progress, CancellationToken token, FreeSweep? sweep = null, int gap = 0)
    {
        // Two lost files can claim the same place: the one written last is what is there now.
        var claims = files.SelectMany(f => f.Extents.Where(e => e.Offset >= 0).Select(e => (e.Offset, End: e.Offset + e.Length, File: f))).OrderBy(c => c.Offset).ToList();
        var covered = new Dictionary<LostFile, long>();
        var active = new List<(long Offset, long End, LostFile File)>();
        // Read in the order of the drive, and only where two files argue; still not for ever on a slow hard disk.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var stands = new Dictionary<LostFile, bool>();
        var head = new byte[512];
        bool Stands(LostFile f)
        {
            if (stands.TryGetValue(f, out bool known)) return known;
            if (clock.Elapsed > TimeSpan.FromSeconds(20) || f.Blocks is null || !FileCheck.Knows(f.Extension)) return false;
            token.ThrowIfCancellationRequested();
            f.Blocks.Read(f.Extents[0].Offset, head);
            return stands[f] = FileCheck.HeaderFits(f.Extension, head) == true;
        }
        foreach (var c in claims)
        {
            active.RemoveAll(a => a.End <= c.Offset);
            foreach (var a in active)
            {
                if (a.File == c.File) continue;
                if (a.File.Existing || c.File.Existing) continue; // the map of free space says it better
                // What they share are a few clusters where the cut was not certain. That costs a picture and not the film.
                if (a.File.Pieced && c.File.Pieced) continue;
                var older = a.File.Newest <= c.File.Newest ? a.File : c.File;
                // Both pieces only guessed and written at the same time: where one file begins the other cannot go on, so the
                // guess that runs over the beginning is the wrong one.
                if (a.File.Guessed && c.File.Guessed && c.Offset == c.File.Extents[0].Offset && a.Offset < c.Offset && (a.File.Newest - c.File.Newest).Duration() < TimeSpan.FromMinutes(1)) older = a.File;
                // The newer one would have overwritten the beginning of the older one. It is still there, so the newer one went on elsewhere.
                else if (older == c.File && a.File.Guessed && c.Offset == c.File.Extents[0].Offset && a.Offset < c.Offset && Stands(c.File)) older = a.File;
                covered[older] = covered.GetValueOrDefault(older) + Math.Min(a.End, c.End) - c.Offset;
            }
            active.Add(c);
        }

        Judgement.Run(volume, files, covered, sweep, parallel, progress, token, gap);
    }

    // ---- content of the free space ----
    /// <summary>Longer than nearly every file; films, archives and mailboxes may exceed it.</summary>
    private const long Ordinary = 8L << 30;

    internal static List<LostFile> Content(LostVolume volume, IBlockSource source, FreeSweep sweep, List<LostFile> known, Action<double, int> progress, CancellationToken token, long ordinary = Ordinary)
    {
        var result = new List<LostFile>();
        var starts = known.Where(f => f.State is LostState.Whole or LostState.Likely && f.Extents.Count > 0).Select(f => f.Extents[0].Offset).ToHashSet();
        int cluster = volume.Cluster, done = 0;
        long skip = 0, told = 0;
        var numbers = new Dictionary<string, int>();
        var apart = new List<long>();
        var free = new FreeRoom(volume, token);
        var packets = new PacketFilms(source, known);
        // Films whose pieces the table knows for certain. When some were overwritten, putting the same film together from its content
        // reads the whole drive for pictures that are gone.
        var placed = known.Where(f => !f.Guessed && FilmPieces.Has(f.Extension) && f.Extents.Count > 0 && f.Extents.Sum(e => e.Length) >= f.Size).ToLookup(f => f.Extents[0].Offset, f => f.Size);
        bool Placed(long place) => placed[place].Any() && FilmPieces.On(source, [place], 0, cluster, _ => false).Pictures() is > 0 and var pictures && placed[place].Any(size => pictures < size);
        foreach (var (at, format) in sweep.Starts)
        {
            token.ThrowIfCancellationRequested();
            done++;
            if (Environment.TickCount64 - told >= 200) { told = Environment.TickCount64; progress((double)done / sweep.Starts.Count, result.Count); }
            if (at < skip || starts.Contains(volume.ClusterBase + at * cluster)) continue;
            if (format == "ts" && packets.Has(volume.ClusterBase + at * cluster, sweep.Tables.Contains(volume.ClusterBase + at * cluster))) continue;
            var extents = free.From(at, FileCheck.MayBeHuge(format) ? long.MaxValue / 2 : ordinary);
            long room = extents.Sum(e => e.Length);
            long place = volume.ClusterBase + at * cluster;
            bool ended = format == "zip" && sweep.Archives.TryGetValue(place, out long behind) && extents.Count > 0 && extents[0].Offset == place && behind - place <= extents[0].Length;
            if ((ended ? sweep.Archives[place] - place : FileCheck.Measure(format, new ExtentStream(source, extents, room), token, format == "pdf" && sweep.Share >= 1 ? Within(sweep.PdfEnds, extents) : null)) is not { } size) { if (format == "mp4" && !Placed(place)) apart.Add(at); continue; }
            var own = new List<Extent>();
            // A little more than the file itself knows of may belong to it; where the next one begins counts from its own end.
            long end = size;
            size = Math.Min(size + FileCheck.Margin(format), room);
            long left = size;
            foreach (var e in extents) { if (left <= 0) break; own.Add(e with { Length = Math.Min(e.Length, left) }); left -= e.Length; }
            using var stream = new ExtentStream(source, own, size);
            string extension = FileCheck.Extension(format, stream);
            bool? complete = FileCheck.Complete(extension, stream);
            DateTime? taken = null;
            if (complete != false)
                try
                {
                    if (PhotoDate.Has(extension)) taken = PhotoDate.Read(stream, DateTime.Now) is { } t ? DateTime.SpecifyKind(t, DateTimeKind.Local).ToUniversalTime() : null;
                    else if (VideoDate.Has(extension)) taken = VideoDate.Read(stream, DateTime.UtcNow);
                }
                catch (IOException ex) when (ex is not DriveGoneException) { }
            bool locked = format == "ole" && extension == FileCheck.Locked;
            string called = locked ? "password" : extension;
            int number = numbers[called] = numbers.GetValueOrDefault(called) + 1;
            result.Add(new LostFile
            {
                Name = $"{called}-{number:0000}.{extension}", Locked = locked, FolderUnknown = true, Size = size, Source = LostSource.Content, Blocks = source, Extents = own, Guessed = true,
                ModifiedUtc = taken,
                State = complete switch { true when !FileCheck.OpenEnded(format) => LostState.Whole, false => LostState.Damaged, _ => LostState.Likely },
            });
            // A length that nobody has checked can say anything. Then nothing behind it may be hidden.
            if (end > ordinary && FileCheck.OnlySays(format)) continue;
            if (FileCheck.Claimed(format)) continue; // what else begins in there is looked at as well
            long over = size - end;
            var last = own[^1];
            skip = (last.Offset + Math.Max(1, last.Length - over) - volume.ClusterBase + cluster - 1) / cluster;
        }
        Apart(volume, source, apart, sweep, result, numbers, token);
        return result;
    }

    /// <summary>Which of these places lie in the pieces of a file, counted from its beginning.</summary>
    internal static IEnumerable<long> Within(List<long> places, IReadOnlyList<Extent> pieces)
    {
        long before = 0;
        foreach (var e in pieces)
        {
            int i = places.BinarySearch(e.Offset);
            for (i = i < 0 ? ~i : i; i < places.Count && places[i] < e.Offset + e.Length; i++) yield return before + places[i] - e.Offset;
            before += e.Length;
        }
    }

    /// <summary>
    /// Films that begin but do not go on in one piece, because a camera wrote another one at the same time. The largest come
    /// first; what they need is out of the way of the others then. What seemed to begin inside of them was a part of them.
    /// </summary>
    private static void Apart(LostVolume volume, IBlockSource source, List<long> begins, FreeSweep sweep, List<LostFile> result, Dictionary<string, int> numbers, CancellationToken token)
    {
        int cluster = volume.Cluster;
        long Place(long c) => volume.ClusterBase + c * cluster;
        var starts = begins.ToHashSet();
        var used = new HashSet<long>();
        var search = new FilmSearch(source, volume.ClusterBase, cluster, sweep.Films, FilmSearch.Thorough);
        foreach (var f in result) foreach (var e in f.Extents) if (f.State == LostState.Whole && FilmPieces.Has(f.Extension)) for (long o = e.Offset; o < e.Offset + e.Length; o += cluster) used.Add((o - volume.ClusterBase) / cluster);
        foreach (var (start, length) in begins.Select(b => (b, Length: FilmPieces.On(source, [Place(b)], 0, cluster, _ => false).Pictures())).Where(b => b.Length > 0).OrderByDescending(b => b.Length))
        {
            token.ThrowIfCancellationRequested();
            if (search.Tired) break;
            if (used.Contains(start)) continue;
            var free = new List<long>();
            int origin = 0;
            long reach = FilmPieces.Reach(length / cluster);
            for (long c = Math.Max(0, start - reach); c < volume.Clusters && c < start + reach; c++)
            {
                if (c == start) origin = free.Count;
                if (volume.IsFree(c) && !used.Contains(c)) free.Add(c);
            }
            var film = FilmPieces.On(source, free.ConvertAll(Place), origin, cluster, n => free[n] != start && starts.Contains(free[n]), search);
            long At(int n) => free[(n + origin) % free.Count];
            if (film.Find(0, token) is not { } pieces) continue;
            var own = new List<Extent>();
            long left = film.Size;
            foreach (int n in pieces)
            {
                long part = Math.Min(left, cluster), at = Place(At(n));
                if (own.Count > 0 && own[^1] is var last && last.Offset + last.Length == at) own[^1] = last with { Length = last.Length + part }; else own.Add(new(at, part));
                left -= part;
                if (!film.Doubtful.Contains(n)) used.Add(At(n));
            }
            using var stream = new ExtentStream(source, own, film.Size);
            string extension = FileCheck.Extension("mp4", stream);
            bool? complete = FileCheck.Complete(extension, stream);
            DateTime? taken = null;
            try { taken = VideoDate.Read(stream, DateTime.UtcNow); } catch (IOException ex) when (ex is not DriveGoneException) { }
            result.RemoveAll(f => f.Extents.Count > 0 && used.Contains((f.Extents[0].Offset - volume.ClusterBase) / cluster) && own.Any(e => f.Extents[0].Offset >= e.Offset && f.Extents[0].Offset < e.Offset + e.Length));
            int number = numbers[extension] = numbers.GetValueOrDefault(extension) + 1;
            result.Add(new LostFile
            {
                Name = $"{extension}-{number:0000}.{extension}", FolderUnknown = true, Size = film.Size, Source = LostSource.Content, Blocks = source, Extents = own, Guessed = true, Pieced = true, ModifiedUtc = taken,
                // Where one piece ends and the next begins is not certain everywhere; a few pictures may be wrong there.
                State = complete switch { true when film.Doubtful.Count > 0 => LostState.Likely, true => LostState.Whole, false => LostState.Damaged, _ => LostState.Likely },
            });
        }
    }

    // ---- saving ----
    /// <summary>
    /// True when both paths lie on the same volume, also when one of them leads there through a share of this PC, a network
    /// letter or "subst". Those have no volume name of their own, but Windows tells the number of the volume behind them.
    /// </summary>
    public static bool SameVolume(string a, string b)
    {
        static string? Name(string path)
        {
            var name = new StringBuilder(64);
            return GetVolumeNameForVolumeMountPoint(Mount(path), name, name.Capacity) ? name.ToString() : null;
        }
        return Same(Name(a), VolumeNumber(a), Name(b), VolumeNumber(b)) || string.Equals(Mount(a), Mount(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Names decide where both are known. The number helps only where a name is missing: a cloned drive has the number of the
    /// original, and saving to it is perfectly safe.
    /// </summary>
    internal static bool Same(string? nameA, uint? numberA, string? nameB, uint? numberB) =>
        nameA is not null && nameB is not null ? nameA.Equals(nameB, StringComparison.OrdinalIgnoreCase) : numberA is not null && numberA == numberB;

    /// <summary>Where the volume of a path begins. That need not be a letter: a drive can be attached as a folder.</summary>
    internal static string Mount(string path)
    {
        string full = Path.GetFullPath(path);
        var mount = new StringBuilder(1024);
        string root = GetVolumePathName(full, mount, mount.Capacity) ? mount.ToString() : Path.GetPathRoot(full) ?? "";
        return root.Length == 0 || root.EndsWith('\\') ? root : root + "\\";
    }

    /// <summary>The number a volume got when it was formatted; null when nobody tells.</summary>
    internal static uint? VolumeNumber(string path)
    {
        string root = Mount(path);
        return root.Length > 0 && GetVolumeInformation(root, IntPtr.Zero, 0, out uint number, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0) && number != 0 ? number : null;
    }

    /// <summary>Saving to the searched drive could overwrite the very files that are to be saved. Files in the recycle bin still exist.</summary>
    public bool Refuses(IReadOnlyList<LostFile> files, string target) => (_part is not null || files.Any(f => f.Source != LostSource.RecycleBin)) && WritesTo(target);

    /// <summary>Whether something saved there would be written to the searched drive.</summary>
    public bool WritesTo(string target) => _part is not null ? LostPartitions.Covers(_part, target) : !_image && SameVolume(_root, target);

    /// <summary>Creates the file to be written; replaceable for tests.</summary>
    internal Func<string, Stream> Create { get; set; } = path => new FileStream(path, FileMode.CreateNew, FileAccess.Write);

    /// <summary>Room for the user in a folder, also in one on the network, which has no drive letter. Null when nobody tells.</summary>
    public static long? FreeSpace(string folder) => GetDiskFreeSpaceEx(folder.EndsWith('\\') ? folder : folder + "\\", out ulong free, out _, out _) ? (long)Math.Min(free, long.MaxValue) : null;

    /// <summary>
    /// The folder itself when it is empty or already holds what was saved before, otherwise a new one inside it: a folder
    /// "Documents" that came back must not be mixed with the one that is there.
    /// </summary>
    public static string OwnFolder(string chosen, string name)
    {
        try { if (!Directory.Exists(chosen) || Path.GetFileName(Path.TrimEndingDirectorySeparator(chosen)).Equals(name, StringComparison.OrdinalIgnoreCase) || !Directory.EnumerateFileSystemEntries(chosen).Any()) return chosen; }
        catch (UnauthorizedAccessException) { }
        return Path.Combine(chosen, name);
    }

    /// <param name="damagedFolder">Folder inside the target for files that came back damaged, so that nobody has to open all of them to find those; null = among the others.</param>
    public RestoreResult Restore(IReadOnlyList<LostFile> files, string target, bool keepFolders, Action<double, string>? progress, CancellationToken token, string? damagedFolder = null)
    {
        void Closely(bool on) { foreach (var s in _open.OfType<VolumeSource>()) s.Closely = on; }
        Closely(true);
        try { return Save(files, target, keepFolders, progress, token, damagedFolder); }
        finally { Closely(false); }
    }

    /// <summary>
    /// Making a file takes time however small it is. Counted by bytes alone, ten thousand little files before some films promised
    /// five times as long as it took; measured on servers of GitHub, with this much for each file it fitted best.
    /// </summary>
    private const long PerFile = 64 << 10;

    private RestoreResult Save(IReadOnlyList<LostFile> files, string target, bool keepFolders, Action<double, string>? progress, CancellationToken token, string? damagedFolder)
    {
        if (Refuses(files, target)) throw new InvalidOperationException("same-drive");
        Directory.CreateDirectory(target);
        string root = Path.GetFullPath(target);
        long total = Math.Max(1, files.Sum(f => f.Size + PerFile)), passed = 0, done = 0;
        int written = 0, complete = 0, broken = 0, failed = 0, large = 0;
        string? stopped = null;
        var saved = new List<LostFile>();
        var errors = new List<string>();
        var buffer = new byte[1 << 20];
        foreach (var f in files)
        {
            if (token.IsCancellationRequested) { stopped = "user"; break; }
            string? path = null;
            bool made = false; // what another program has put there in this moment is not to be deleted
            long copied = 0;
            try
            {
                long unreadable = f.Blocks?.BadBytes ?? 0;
                string folder = root;
                if (keepFolders)
                    foreach (string part in f.Folder.Split('\\', StringSplitOptions.RemoveEmptyEntries).Select(Clean))
                    {
                        // A file and a folder of the same name may both have been deleted, one after the other.
                        string next = Path.Combine(folder, part);
                        for (int i = 2; File.Exists(next); i++) next = Path.Combine(folder, $"{part} ({i})");
                        folder = next;
                    }
                Directory.CreateDirectory(folder);
                path = Unused(Path.Combine(folder, Clean(f.Name)));
                bool? intact;
                using (var from = f.Open())
                {
                    using (var to = Create(path))
                    {
                        made = true;
                        for (int n; (n = from.Read(buffer)) > 0;)
                        {
                            token.ThrowIfCancellationRequested();
                            to.Write(buffer, 0, n);
                            done += n;
                            copied += n;
                            progress?.Invoke((double)(passed + Math.Min(copied, f.Size)) / total, f.Name);
                        }
                    }
                }
                bool holes = (f.Blocks?.BadBytes ?? 0) > unreadable;
                // Zeros because the drive has just been pulled out are no damage: such a file has to stay on the list.
                if (holes && f.Blocks is ICopySource drive) drive.MakeSure();
                using (var check = File.OpenRead(path)) intact = FileCheck.Complete(f.Extension, check);
                if (f.ModifiedUtc is { } time) File.SetLastWriteTimeUtc(path, time);
                written++;
                saved.Add(f);
                // Zeros stand where the drive could not be read; no check of the type would notice that everywhere.
                // Music and some films may end anywhere: found without a name, nobody knows whether there was more.
                if (intact == true && f.Source == LostSource.Content && f.State != LostState.Whole) intact = null;
                // The file as a whole decides, not the estimate made before. What still existed needs no check of its content.
                if (!holes && (intact == true || intact is null && f.Source is LostSource.RecycleBin or LostSource.ShadowCopy && f.State == LostState.Whole)) complete++;
                else if (holes || intact == false || f.State is LostState.Damaged or LostState.Lost)
                {
                    broken++;
                    if (damagedFolder is not null) Aside(path, root, damagedFolder);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or OperationCanceledException)
            {
                // A stump looks like the real file and would be found years later.
                if (made && path is not null) try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                stopped = ex is OperationCanceledException ? "user" : ex is DriveGoneException ? "source" : (ex.HResult & 0xFFFF) is 112 or 39 ? "full" : !Directory.Exists(root) ? "target" : null;
                if (stopped is not null) break; // none of the others would fare better
                failed++;
                if ((ex.HResult & 0xFFFF) == 223) large++;
                if (errors.Count < 20) errors.Add($"{f.Name}: {ex.Message}");
            }
            passed += f.Size + PerFile; // also when it failed: there is nothing left to do for it
            progress?.Invoke((double)passed / total, f.Name);
        }
        return new(written, complete, broken, failed, done, errors, stopped, large) { Saved = saved };
    }

    private static void Aside(string path, string root, string damagedFolder)
    {
        try
        {
            string to = Path.Combine(root, damagedFolder, Path.GetRelativePath(root, path));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(path, Unused(to));
            // Folders that held nothing but damaged files would stay behind empty.
            for (string? folder = Path.GetDirectoryName(path); folder is not null && folder.Length > root.Length && !Directory.EnumerateFileSystemEntries(folder).Any(); folder = Path.GetDirectoryName(folder)) Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* then it stays among the others and is only counted */ }
    }

    private static readonly HashSet<string> Reserved = new(["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })], StringComparer.OrdinalIgnoreCase);

    /// <summary>Names come from a possibly damaged table and must not lead anywhere else.</summary>
    internal static string Clean(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        string s = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
        if (s.Length > 200) s = s[..150] + Path.GetExtension(s) is var cut && cut.Length <= 200 ? cut : s[..200];
        return s.Length == 0 || Reserved.Contains(s.Split('.')[0]) ? "_" + s : s;
    }

    private static string Unused(string path)
    {
        if (!Path.Exists(path)) return path;
        string stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path)), extension = Path.GetExtension(path);
        for (int i = 2; ; i++) if (!Path.Exists($"{stem} ({i}){extension}")) return $"{stem} ({i}){extension}";
    }

    public void Dispose()
    {
        foreach (var s in _open) s.Dispose();
        _open.Clear();
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mount, StringBuilder name, int length);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetVolumeInformation(string root, IntPtr name, int nameLength, out uint number, IntPtr longest, IntPtr flags, IntPtr system, int systemLength);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string folder, out ulong free, out ulong total, out ulong all);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumePathName(string path, StringBuilder mount, int length);
}
