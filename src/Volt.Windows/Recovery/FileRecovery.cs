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
    /// <summary>Also look through the free space for tables from before formatting and for files that no table knows; reads all of it.</summary>
    public bool ByContent { get; init; }
    public bool ShadowCopies { get; init; } = true;
    /// <summary>Also list files of Windows and programs.</summary>
    public bool SystemFiles { get; init; }
}

/// <param name="Trim">Windows tells this drive which space is free, so deleted data is usually gone.</param>
/// <param name="ShadowCopies">Shadow copies that were looked through.</param>
/// <param name="LostUnlisted">Lost files of no usual personal kind; only counted, there can be a million of them.</param>
/// <param name="Hidden">Files of Windows and programs that were left out.</param>
public sealed record RecoveryResult(List<LostFile> Files, bool? Trim, bool? Rotating, int ShadowCopies, long BadBytes, int Hidden = 0, int LostUnlisted = 0);

public sealed record RestoreResult(int Written, int Complete, int Broken, int Failed, long Bytes, IReadOnlyList<string> Errors);

/// <summary>
/// Looks for lost files from the surest way to the least sure: recycle bin, shadow copies, records of deleted files, and
/// the content of free space. The searched drive is only read; saving to it is refused.
/// </summary>
public sealed class FileRecovery : IDisposable
{
    private readonly List<IBlockSource> _open = [];
    private readonly string _root;

    private readonly bool _image;

    /// <param name="root">"D:\", a folder to which a volume is mounted, or the image file of a volume.</param>
    public FileRecovery(string root)
    {
        _image = File.Exists(root);
        _root = _image || root.EndsWith('\\') ? root : root + "\\";
    }

    private static string DeviceOf(string root)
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

    public RecoveryResult Scan(RecoveryOptions options, IProgress<RecoveryProgress>? progress, CancellationToken token)
    {
        var files = _image ? [] : Bin(_root);
        progress?.Report(new("bin", 1, files.Count));
        IBlockSource source = _image ? new ImageSource(_root) : new VolumeSource(DeviceOf(_root));
        _open.Add(source);
        var volume = Open(source);
        volume.OnlyPersonal = !options.SystemFiles;
        bool unknown = volume is UnknownVolume;
        // Without any header there is no other way than reading everything.
        var sweep = options.ByContent || unknown ? FreeSweep.Run(volume, source, (p, n) => progress?.Report(new("sweep", p, n)), token) : null;
        if (sweep is not null) (volume as UnknownVolume)?.Align(sweep);
        if (sweep is not null) volume.Stray = sweep.Folders;
        var table = volume.Deleted(p => progress?.Report(new("table", p, files.Count)), token);
        if (sweep is not null && NtfsVolume.Former(source, sweep.Records, sweep.Indexes) is { } former)
        {
            former.OnlyPersonal = volume.OnlyPersonal;
            var present = table.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            table.AddRange(former.All(p => progress?.Report(new("table", p, table.Count)), token).Where(x => !present.Contains(Key(x))));
        }
        if (sweep is not null)
            foreach (var earlier in Former(source, sweep, volume))
            {
                var present = table.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
                table.AddRange(earlier.Deleted(p => progress?.Report(new("table", p, table.Count)), token).Where(x => !present.Contains(Key(x))));
            }
        int copies = 0;
        if (options.ShadowCopies && !_image && volume is NtfsVolume live) copies = Shadows(live, files, progress, token);

        // A file that a shadow copy still has complete need not be shown a second time as a deleted record.
        var better = files.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        table.RemoveAll(f => better.Contains(Key(f)));
        Assess(volume, table, (source as VolumeSource)?.Parallel ?? 8, p => progress?.Report(new("check", p, files.Count + table.Count)), token);
        int unlisted = options.SystemFiles ? 0 : table.RemoveAll(f => f.State == LostState.Lost && f.Kind == "other");
        files.AddRange(table);
        if (sweep is not null) files.AddRange(Content(volume, source, sweep, table, (p, n) => progress?.Report(new("content", p, files.Count + n)), token));
        var drive = source as VolumeSource;
        return new(files, drive?.Trim, drive?.Rotating, copies, source.BadBytes, volume.Hidden, unlisted);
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

    private static string Key(LostFile f) => $"{f.Folder}\\{f.Name}|{f.Size}|{f.ModifiedUtc?.Ticks}";

    // ---- recycle bin ----
    private static List<LostFile> Bin(string root)
    {
        var list = new List<LostFile>();
        string bin = Path.Combine(root, "$Recycle.Bin");
        IEnumerable<string> folders;
        try { folders = WindowsIdentity.GetCurrent().User is { } user && Directory.Exists(Path.Combine(bin, user.Value)) ? [Path.Combine(bin, user.Value)] : Directory.Exists(bin) && root.Length > 3 ? [bin] : []; }
        catch (Exception) { return list; }
        foreach (string folder in folders)
            try
            {
                var sizes = new DirectoryInfo(folder).EnumerateFiles("$R*").ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
                foreach (string info in Directory.EnumerateFiles(folder, "$I*"))
                {
                    if (RecycleInfo.Parse(File.ReadAllBytes(info)) is not { } r) continue;
                    string content = Path.Combine(folder, "$R" + Path.GetFileName(info)[2..]);
                    string relative = r.Path.Length > 2 && r.Path[1] == ':' ? r.Path[2..].Trim('\\') : r.Path.Trim('\\');
                    if (sizes.TryGetValue(Path.GetFileName(content), out var single)) Add(single, Path.GetFileName(relative), Path.GetDirectoryName(relative) ?? "", r.DeletedUtc, info);
                    else if (Directory.Exists(content))
                        foreach (var f in new DirectoryInfo(content).EnumerateFiles("*", new System.IO.EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }))
                            Add(f, f.Name, Path.Combine(relative, Path.GetDirectoryName(Path.GetRelativePath(content, f.FullName)) ?? ""), r.DeletedUtc, null);
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        return list;

        // Size and date come with the listing of the folder; asking for every file would take a minute on a hard disk.
        void Add(FileInfo f, string name, string folder, DateTime? deleted, string? info)
        {
            list.Add(new LostFile { Name = name, Folder = folder, Size = f.Length, ModifiedUtc = f.LastWriteTimeUtc, DeletedUtc = deleted, Source = LostSource.RecycleBin, State = LostState.Whole, LivePath = f.FullName, InfoPath = info });
        }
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
    internal static void Assess(LostVolume volume, List<LostFile> files, int parallel, Action<double> progress, CancellationToken token)
    {
        // Two lost files can claim the same place: the one written last is what is there now.
        var claims = files.SelectMany(f => f.Extents.Where(e => e.Offset >= 0).Select(e => (e.Offset, End: e.Offset + e.Length, File: f))).OrderBy(c => c.Offset).ToList();
        var covered = new Dictionary<LostFile, long>();
        var active = new List<(long Offset, long End, LostFile File)>();
        foreach (var c in claims)
        {
            active.RemoveAll(a => a.End <= c.Offset);
            foreach (var a in active)
            {
                if (a.File == c.File) continue;
                if (a.File.Existing || c.File.Existing) continue; // the map of free space says it better
                var older = a.File.Newest <= c.File.Newest ? a.File : c.File;
                // Both pieces only guessed and written at the same time: where one file begins the other cannot go on, so the
                // guess that runs over the beginning is the wrong one.
                if (a.File.Guessed && c.File.Guessed && c.Offset == c.File.Extents[0].Offset && a.Offset < c.Offset && (a.File.Newest - c.File.Newest).Duration() < TimeSpan.FromMinutes(1)) older = a.File;
                covered[older] = covered.GetValueOrDefault(older) + Math.Min(a.End, c.End) - c.Offset;
            }
            active.Add(c);
        }

        // Types that can be recognised first, then by place. A slow hard disk with very many files is not read for ever:
        // what has not been looked at stays "likely" and is checked when it is saved.
        var order = files.OrderBy(f => FileCheck.Knows(f.Extension) ? 0 : 1).ThenBy(f => f.Extents.Count > 0 ? f.Extents[0].Offset : 0).ToList();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int done = 0;
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(order, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering),
            new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = token }, () => new byte[4096], (f, _, sample) =>
            {
                int n = Interlocked.Increment(ref done);
                if ((n & 255) == 0) progress((double)n / order.Count);
                Judge(volume, f, covered.GetValueOrDefault(f), sample, read: clock.Elapsed < LongestCheck);
                return sample;
            }, _ => { });
        progress(1);
    }

    private static readonly TimeSpan LongestCheck = TimeSpan.FromMinutes(2);

    private static void Judge(LostVolume volume, LostFile f, long claimed, byte[] sample, bool read)
    {
        if (f.InRecord is not null) { f.State = FileCheck.Knows(f.Extension) && read && f.InRecord.Read() is { } small && FileCheck.HeaderFits(f.Extension, small) == true ? LostState.Whole : LostState.Likely; return; }
        long stored = f.Extents.Where(e => e.Offset >= 0).Sum(e => e.Length);
        long gone = Math.Min(stored, (f.Existing ? 0 : f.Extents.Sum(volume.Occupied)) + claimed);
        if (stored > 0) f.Intact *= 1 - (double)gone / stored;
        if (f.Intact <= 0.0001 || f.Extents.Count == 0) { (f.State, f.Intact, f.Extents) = (LostState.Lost, 0, f.Extents.Take(1).ToArray()); return; }
        bool damaged = f.Encrypted || f.Intact < 0.9999;
        if (!read) { f.State = damaged ? LostState.Damaged : LostState.Likely; return; }

        using var stream = f.Open();
        bool? header = null;
        bool zeros = stored > 0;
        for (int k = 0; k < 4 && zeros; k++)
        {
            stream.Position = Math.Max(0, (f.Size - sample.Length) * k / 3);
            int n = stream.ReadAtLeast(sample, (int)Math.Min(sample.Length, f.Size), throwOnEndOfStream: false);
            if (k == 0) header = FileCheck.HeaderFits(f.Extension, sample.AsSpan(0, n));
            zeros &= !sample.AsSpan(0, n).ContainsAnyExcept((byte)0);
            // A picture or an archive never begins with 4 KB of nothing; looking at more places would only cost time.
            if (k == 0 && zeros && header == false) break;
        }
        f.Zeros = zeros;
        f.State = zeros ? LostState.Lost : damaged || header == false ? LostState.Damaged : header == true && !f.Guessed ? LostState.Whole : LostState.Likely;
    }

    // ---- content of the free space ----
    internal static List<LostFile> Content(LostVolume volume, IBlockSource source, FreeSweep sweep, List<LostFile> known, Action<double, int> progress, CancellationToken token)
    {
        var result = new List<LostFile>();
        var starts = known.Where(f => f.State is LostState.Whole or LostState.Likely && f.Extents.Count > 0).Select(f => f.Extents[0].Offset).ToHashSet();
        int cluster = volume.Cluster, done = 0;
        long skip = 0;
        var numbers = new Dictionary<string, int>();
        foreach (var (at, format) in sweep.Starts)
        {
            token.ThrowIfCancellationRequested();
            if ((done++ & 63) == 0) progress((double)done / sweep.Starts.Count, result.Count);
            if (at < skip || starts.Contains(volume.ClusterBase + at * cluster)) continue;
            var extents = Free(volume, at, 8L << 30);
            long room = extents.Sum(e => e.Length);
            if (FileCheck.Measure(format, new ExtentStream(source, extents, room)) is not { } size) continue;
            var own = new List<Extent>();
            long left = size;
            foreach (var e in extents) { if (left <= 0) break; own.Add(e with { Length = Math.Min(e.Length, left) }); left -= e.Length; }
            using var stream = new ExtentStream(source, own, size);
            string extension = format == "zip" ? FileCheck.ZipKind(stream) : format;
            bool? complete = FileCheck.Complete(extension, stream);
            int number = numbers[extension] = numbers.GetValueOrDefault(extension) + 1;
            result.Add(new LostFile
            {
                Name = $"{extension}-{number:0000}.{extension}", FolderUnknown = true, Size = size, Source = LostSource.Content, Blocks = source, Extents = own, Guessed = true,
                State = complete switch { true => LostState.Whole, false => LostState.Damaged, _ => LostState.Likely },
            });
            skip = (own[^1].Offset + own[^1].Length - volume.ClusterBase + cluster - 1) / cluster;
        }
        return result;
    }

    /// <summary>Free clusters from here on; space of existing files in between is left out.</summary>
    private static List<Extent> Free(LostVolume volume, long from, long most)
    {
        var list = new List<Extent>();
        int cluster = volume.Cluster;
        for (long c = from; c < volume.Clusters && most > 0 && list.Count < 64; c++)
        {
            if (!volume.IsFree(c)) continue;
            long offset = volume.ClusterBase + c * cluster;
            if (list.Count > 0 && list[^1] is var last && last.Offset + last.Length == offset) list[^1] = last with { Length = last.Length + cluster };
            else list.Add(new(offset, cluster));
            most -= cluster;
        }
        return list;
    }

    // ---- saving ----
    /// <summary>True when both paths lie on the same volume.</summary>
    public static bool SameVolume(string a, string b)
    {
        static string Name(string path)
        {
            var mount = new StringBuilder(1024);
            var name = new StringBuilder(64);
            return GetVolumePathName(Path.GetFullPath(path), mount, mount.Capacity) && GetVolumeNameForVolumeMountPoint(mount.ToString(), name, name.Capacity) ? name.ToString() : Path.GetPathRoot(Path.GetFullPath(path)) ?? "";
        }
        return string.Equals(Name(a), Name(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Saving to the searched drive could overwrite the very files that are to be saved. Files in the recycle bin still exist.</summary>
    public bool Refuses(IReadOnlyList<LostFile> files, string target) => !_image && files.Any(f => f.Source != LostSource.RecycleBin) && SameVolume(_root, target);

    public RestoreResult Restore(IReadOnlyList<LostFile> files, string target, bool keepFolders, Action<double, string>? progress, CancellationToken token)
    {
        if (Refuses(files, target)) throw new InvalidOperationException("same-drive");
        Directory.CreateDirectory(target);
        string root = Path.GetFullPath(target);
        long total = Math.Max(1, files.Sum(f => f.Size)), done = 0;
        int written = 0, complete = 0, broken = 0, failed = 0;
        var errors = new List<string>();
        var buffer = new byte[1 << 20];
        foreach (var f in files)
        {
            token.ThrowIfCancellationRequested();
            string? path = null;
            try
            {
                string folder = keepFolders ? Path.Combine([root, .. f.Folder.Split('\\', StringSplitOptions.RemoveEmptyEntries).Select(Clean)]) : root;
                Directory.CreateDirectory(folder);
                path = Unused(Path.Combine(folder, Clean(f.Name)));
                bool? intact;
                using (var from = f.Open())
                {
                    using (var to = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                        for (int n; (n = from.Read(buffer)) > 0;)
                        {
                            token.ThrowIfCancellationRequested();
                            to.Write(buffer, 0, n);
                            done += n;
                            progress?.Invoke(Math.Min(1, (double)done / total), f.Name);
                        }
                }
                using (var check = File.OpenRead(path)) intact = FileCheck.Complete(f.Extension, check);
                if (f.ModifiedUtc is { } time) File.SetLastWriteTimeUtc(path, time);
                written++;
                // The file as a whole decides, not the estimate made before.
                if (intact == true || intact is null && f.State == LostState.Whole) complete++;
                else if (intact == false || f.State is LostState.Damaged or LostState.Lost) broken++;
            }
            catch (OperationCanceledException) { if (path is not null) try { File.Delete(path); } catch (IOException) { } throw; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                failed++;
                if (errors.Count < 20) errors.Add($"{f.Name}: {ex.Message}");
            }
        }
        return new(written, complete, broken, failed, done, errors);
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
        if (!File.Exists(path)) return path;
        string stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path)), extension = Path.GetExtension(path);
        for (int i = 2; ; i++) if (!File.Exists($"{stem} ({i}){extension}")) return $"{stem} ({i}){extension}";
    }

    public void Dispose()
    {
        foreach (var s in _open) s.Dispose();
        _open.Clear();
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mount, StringBuilder name, int length);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumePathName(string path, StringBuilder mount, int length);
}
