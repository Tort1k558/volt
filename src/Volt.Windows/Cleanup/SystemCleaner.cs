using System.Diagnostics;
using System.Runtime.InteropServices;
using Volt.Windows.Inventory;

namespace Volt.Windows.Cleanup;

/// <summary>A group of files that can be deleted safely, such as temporary files or a cache.</summary>
/// <param name="Id">Stable id; also the localisation key suffix ("clean.cat.&lt;id&gt;").</param>
/// <param name="Roots">Folders whose contents are cleaned; the folders themselves are kept.</param>
/// <param name="Pattern">File name pattern inside the roots.</param>
/// <param name="MinAgeHours">Only files neither created nor modified for at least this long are deleted (0 = any age); a folder below the root is cleaned only when this holds for everything in it.</param>
/// <param name="DefaultOn">Selected by default; categories with side effects (shader caches, dumps) are off.</param>
/// <param name="NotNow">True while Windows still needs these files, for example for an update that is finished at the next restart.</param>
/// <param name="Owners">Folder and the process it belongs to: while that runs (a browser with its cache open), the folder is left alone and the others are cleaned.</param>
public sealed record CleanCategory(
    string Id,
    IReadOnlyList<string> Roots,
    string Pattern = "*",
    double MinAgeHours = 0,
    bool DefaultOn = true,
    bool NeedsAdmin = false,
    IReadOnlyDictionary<string, string>? Owners = null,
    bool Recursive = true,
    bool IsRecycleBin = false,
    Func<bool>? NotNow = null);

public sealed class CleanEstimate
{
    public required CleanCategory Category { get; init; }
    public long Bytes { get; set; }
    public int Files { get; set; }
    /// <summary>Why the category cannot be cleaned now: "admin", "restart", "running:chrome", or null.</summary>
    public string? Blocked { get; set; }
    /// <summary>Processes whose folders are left out because they are running, although others of the category can be cleaned.</summary>
    public IReadOnlyList<string> Running { get; set; } = [];
    /// <summary>The largest first-level folders inside the category roots (name, bytes), biggest first.</summary>
    public List<(string Name, long Bytes)> Largest { get; set; } = [];
}

public sealed class CleanResult
{
    /// <summary>Ended early because the user asked for it.</summary>
    public bool Stopped { get; set; }
    public long FreedBytes { get; set; }
    public int Deleted { get; set; }
    /// <summary>Files that were in use or protected and were left alone.</summary>
    public int Skipped { get; set; }
}

/// <summary>
/// Deletes only well-known temporary data. It never touches the registry, cookies, passwords, browsing history,
/// documents or Prefetch, never follows links or junctions out of a category folder, and skips files in use.
/// </summary>
public static class SystemCleaner
{
    public static IReadOnlyList<CleanCategory> DefaultCategories()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        (string Root, string Process)[] chromium =
        [
            (Path.Combine(local, "Google", "Chrome", "User Data"), "chrome"),
            (Path.Combine(local, "Microsoft", "Edge", "User Data"), "msedge"),
            (Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"), "brave"),
            (Path.Combine(local, "Yandex", "YandexBrowser", "User Data"), "browser"),
            (Path.Combine(local, "Vivaldi", "User Data"), "vivaldi"),
        ];
        var browsers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, process) in chromium.Where(c => Directory.Exists(c.Root)))
        {
            foreach (string profile in SafeDirectories(root))
            {
                string name = Path.GetFileName(profile);
                if (name != "Default" && !name.StartsWith("Profile ", StringComparison.Ordinal)) continue;
                browsers[Path.Combine(profile, "Cache", "Cache_Data")] = process;
                browsers[Path.Combine(profile, "Code Cache")] = process;
                browsers[Path.Combine(profile, "GPUCache")] = process;
            }
        }
        string operaRoot = Path.Combine(local, "Opera Software");
        if (Directory.Exists(operaRoot))
            foreach (string profile in SafeDirectories(operaRoot)) browsers[Path.Combine(profile, "Cache", "Cache_Data")] = "opera";
        string firefoxProfiles = Path.Combine(local, "Mozilla", "Firefox", "Profiles");
        if (Directory.Exists(firefoxProfiles))
            foreach (string profile in SafeDirectories(firefoxProfiles)) browsers[Path.Combine(profile, "cache2")] = "firefox";

        return
        [
            new("usertemp", TempRoot(Path.GetTempPath()) is { } temp ? [temp] : [], MinAgeHours: 24),
            new("wintemp", [Path.Combine(windows, "Temp")], MinAgeHours: 24, NeedsAdmin: true),
            new("wer", [Path.Combine(local, "Microsoft", "Windows", "WER"), Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportArchive"),
                Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportQueue")]),
            new("thumbs", [Path.Combine(local, "Microsoft", "Windows", "Explorer")], "thumbcache_*.db", Recursive: false),
            new("browsers", [.. browsers.Keys], Owners: browsers),
            new("crashdumps", [Path.Combine(local, "CrashDumps")], DefaultOn: false),
            new("shadercache", [Path.Combine(local, "D3DSCache"), Path.Combine(local, "NVIDIA", "DXCache"), Path.Combine(local, "NVIDIA", "GLCache"),
                Path.Combine(local, "AMD", "DxCache"), Path.Combine(local, "AMD", "DxcCache"), Path.Combine(local, "AMD", "VkCache"),
                Path.Combine(local, "Intel", "ShaderCache")], DefaultOn: false),
            new("winupdate", [Path.Combine(windows, "SoftwareDistribution", "Download")], DefaultOn: false, NeedsAdmin: true, MinAgeHours: 72, NotNow: () => Inventory.HealthCheck.RebootReasons().Count > 0),
            new("recyclebin", [], DefaultOn: false, IsRecycleBin: true),
        ];
    }

    /// <summary>The same categories with the folders of one drive only.</summary>
    public static IEnumerable<CleanCategory> OnDrive(IEnumerable<CleanCategory> categories, string drive) => categories.Select(c => c with { Roots = [.. c.Roots.Where(r => r.StartsWith(drive, StringComparison.OrdinalIgnoreCase))] });

    /// <summary>
    /// The temporary folder, or null when the variable points to a place that also holds other things, such as a whole
    /// drive or the user's profile: there "old files" are not rubbish.
    /// </summary>
    internal static string? TempRoot(string path)
    {
        if (!Path.IsPathFullyQualified(path)) return null;
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        // "Temp" itself or a session folder in it ("Temp\2" with remote desktop).
        static bool Named(string? p) => Path.GetFileName(p ?? "").ToUpperInvariant() is "TEMP" or "TMP";
        return Named(full) || int.TryParse(Path.GetFileName(full), out _) && Named(Path.GetDirectoryName(full)) ? full : null;
    }

    /// <summary>The category without the folders of running programs, and the names of those programs.</summary>
    private static (CleanCategory Free, List<string> Running) Free(CleanCategory c, Func<string, bool>? runs)
    {
        if (c.Owners is not { } owners) return (c, []);
        var there = c.Roots.Where(Directory.Exists).ToList();
        var running = there.Select(r => owners.GetValueOrDefault(r)).OfType<string>().Distinct().Where(runs ?? Runs).ToList();
        return (c with { Roots = there.Where(r => !running.Contains(owners.GetValueOrDefault(r) ?? "")).ToList() }, running);
    }

    /// <param name="runs">For tests: whether a process of this name is running.</param>
    public static List<CleanEstimate> Analyze(IEnumerable<CleanCategory> categories, bool elevated, CancellationToken cancellation = default, Func<string, bool>? runs = null)
    {
        var list = new List<CleanEstimate>();
        foreach (var category in categories)
        {
            cancellation.ThrowIfCancellationRequested();
            var (free, running) = Free(category, runs);
            bool allBusy = running.Count > 0 && free.Roots.Count == 0;
            var c = allBusy ? category : free; // when nothing can be cleaned, the size still tells whether closing the program is worth it
            var e = new CleanEstimate { Category = category, Running = allBusy ? [] : running };
            if (c.IsRecycleBin)
            {
                (e.Bytes, e.Files) = RecycleBinSize();
            }
            else
            {
                var byFolder = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                var names = new OtherNames();
                foreach (var f in EnumerateTargets(c, cancellation))
                {
                    long size = names.Freed(f);
                    e.Bytes += size;
                    e.Files++;
                    string group = c.Roots.Count > 1 ? AppOf(f.FullName) : TopFolder(c.Roots, f.FullName);
                    byFolder[group] = byFolder.GetValueOrDefault(group) + size;
                }
                e.Largest = byFolder.OrderByDescending(kv => kv.Value).Take(5).Select(kv => (kv.Key, kv.Value)).ToList();
                if (c.NeedsAdmin && !elevated) e.Blocked = "admin";
            }
            if (c.NotNow?.Invoke() == true) e.Blocked = "restart";
            if (allBusy) e.Blocked = "running:" + string.Join(",", running);
            list.Add(e);
        }
        return list;
    }

    /// <summary>Deletes the files of the categories. Asked to stop, it ends at once and tells what has been deleted until then.</summary>
    /// <param name="progress">Files done, deleted or left out; called a few times a second.</param>
    public static CleanResult Clean(IEnumerable<CleanCategory> categories, CancellationToken cancellation = default, IProgress<int>? progress = null) => Clean(categories, null, cancellation, progress: progress);

    /// <param name="listed">For tests: called when the list is made and nothing has been deleted yet.</param>
    internal static CleanResult Clean(IEnumerable<CleanCategory> categories, Action? listed, CancellationToken cancellation = default, Func<string, bool>? runs = null, IProgress<int>? progress = null)
    {
        var result = new CleanResult();
        long told = Environment.TickCount64;
        void Tell()
        {
            if (progress is null || Environment.TickCount64 - told < 200) return;
            told = Environment.TickCount64;
            progress.Report(result.Deleted + result.Skipped);
        }
        foreach (var category in categories)
        {
            if (cancellation.IsCancellationRequested) break;
            if (category.NotNow?.Invoke() == true) continue;
            var c = Free(category, runs).Free; // asked again: a browser may have been opened since the analysis
            if (c.IsRecycleBin)
            {
                var (bytes, files) = RecycleBinSize();
                // SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND
                if (files > 0) SHEmptyRecycleBin(IntPtr.Zero, null, 0x7);
                // What is really gone: something in it may be in use and stay.
                var (stays, left) = RecycleBinSize();
                result.FreedBytes += Math.Max(0, bytes - stays);
                result.Deleted += Math.Max(0, files - left);
                result.Skipped += Math.Min(files, left);
                continue;
            }
            // Asked before the list is made: when a root itself is exchanged for a link afterwards, its real place would be the wrong one.
            var real = c.Roots.Select(SafeDelete.RealPath).OfType<string>().ToList();
            var folders = c.Recursive ? c.Roots.SelectMany(root => OldFolders(root, c.MinAgeHours)).ToList() : [];
            List<FileInfo> targets;
            try { targets = EnumerateTargets(c, cancellation).ToList(); }
            catch (OperationCanceledException) { break; } // nothing of this category has been touched yet
            var units = targets.GroupBy(f => c.MinAgeHours > 0 && TopFolder(c.Roots, f.FullName) is { Length: > 0 } top ? top : f.FullName, StringComparer.OrdinalIgnoreCase);
            listed?.Invoke();
            var emptied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var unit in units)
            {
                if (cancellation.IsCancellationRequested) break;
                // One file in use means that the program is running, and it needs the files next to it as well.
                if (unit.Count() > 1 && unit.Any(f => cancellation.IsCancellationRequested || InUse(f))) { if (cancellation.IsCancellationRequested) break; result.Skipped += unit.Count(); Tell(); continue; }
                foreach (var f in unit)
                {
                    if (cancellation.IsCancellationRequested) break;
                    Tell();
                    long size = OnDrive(f);
                    if (SafeDelete.File(f.FullName, real, out bool last)) { if (last) result.FreedBytes += size; result.Deleted++; emptied.Add(TopPath(c.Roots, f.FullName)); }
                    else result.Skipped++;
                }
            }
            // A folder that was empty before takes no room, and a program may count on finding it. "Low" belongs to programs with
            // few rights; made anew by anybody else it would lack the permission they need.
            RemoveEmpty(folders.Where(d => TopPath(c.Roots, Path.Combine(d, "x")) is { Length: > 0 } top && emptied.Contains(top) && !Path.GetFileName(top).Equals("Low", StringComparison.OrdinalIgnoreCase)), real);
        }
        result.Stopped = cancellation.IsCancellationRequested;
        return result;
    }

    /// <summary>What a file takes: one with holes or a compressed one takes less than its length.</summary>
    private static long OnDrive(FileInfo f) => (f.Attributes & (FileAttributes.SparseFile | FileAttributes.Compressed)) != 0 ? FolderReader.OnDrive(f.FullName) ?? f.Length : f.Length;

    /// <summary>
    /// A file can have several names (hard links), and its room becomes free with the last of them only. Large files are asked; for the
    /// many small ones it would take long and change little.
    /// </summary>
    private sealed class OtherNames
    {
        private readonly Dictionary<(uint, uint, uint), uint> _left = [];
        public long Freed(FileInfo f)
        {
            long size = OnDrive(f);
            if (size < DiskUsage.MiB || SafeDelete.NamesOf(f.FullName) is not { Names: > 1 } file) return size;
            return (_left[file.Id] = _left.GetValueOrDefault(file.Id, file.Names) - 1) == 0 ? size : 0;
        }
    }

    /// <summary>Full path of the first folder below its root that contains the file; "" for files directly in the root.</summary>
    private static string TopPath(IEnumerable<string> roots, string file)
    {
        foreach (string root in roots)
            if (TopFolder([root], file) is { Length: > 0 } top) return Path.Combine(root, top);
        return "";
    }

    /// <summary>First folder below the category root that contains the file; files directly in the root form one group ("").</summary>
    internal static string TopFolder(IEnumerable<string> roots, string file)
    {
        file = RawPath.Plain(file);
        foreach (string root in roots)
        {
            string r = Path.TrimEndingDirectorySeparator(RawPath.Plain(root)) + Path.DirectorySeparatorChar;
            if (!file.StartsWith(r, StringComparison.OrdinalIgnoreCase)) continue;
            string rest = file[r.Length..];
            int slash = rest.IndexOf(Path.DirectorySeparatorChar);
            return slash < 0 ? "" : rest[..slash];
        }
        return "";
    }

    /// <summary>
    /// For categories spread over several programs (browser caches, shader caches): "Google\\Chrome",
    /// "Yandex\\YandexBrowser", "NVIDIA\\DXCache" — the two folders below Local AppData.
    /// </summary>
    internal static string AppOf(string file)
    {
        file = RawPath.Plain(file);
        string local = Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) + Path.DirectorySeparatorChar;
        if (!file.StartsWith(local, StringComparison.OrdinalIgnoreCase)) return Path.GetPathRoot(file) ?? "";
        var parts = file[local.Length..].Split(Path.DirectorySeparatorChar);
        return parts.Length > 2 ? $"{parts[0]}{Path.DirectorySeparatorChar}{parts[1]}" : parts[0];
    }

    /// <summary>
    /// Files of a category. Links and junctions are never followed, so cleaning cannot escape the root. The paths are literal (see
    /// <see cref="RawPath"/>): without that, an old "report." led to the deletion of a new "report".
    /// </summary>
    internal static IEnumerable<FileInfo> EnumerateTargets(CleanCategory c, CancellationToken cancellation)
    {
        var now = DateTime.UtcNow;
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
            ReturnSpecialDirectories = false,
        };
        foreach (string root in c.Roots)
        {
            if (!Directory.Exists(root)) continue;
            var rootInfo = new DirectoryInfo(RawPath.Of(root));
            if ((rootInfo.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var files = Walk(rootInfo, c, options, held);
            if (c.MinAgeHours <= 0)
            {
                foreach (var f in files) { cancellation.ThrowIfCancellationRequested(); yield return f; }
                continue;
            }
            foreach (var group in files.GroupBy(f => TopFolder([root], f.FullName), StringComparer.OrdinalIgnoreCase))
            {
                cancellation.ThrowIfCancellationRequested();
                // Files directly in the folder stand alone; what lies in a folder belongs together.
                if (held.Contains(group.Key)) continue;
                if (group.Key.Length > 0 && group.Any(f => !Old(f, now, c.MinAgeHours))) continue;
                foreach (var f in group) if (Old(f, now, c.MinAgeHours)) yield return f;
            }
        }
    }

    /// <summary>
    /// One folder after the other, so that a single one that cannot be opened does not end everything.
    /// </summary>
    /// <param name="held">Receives the first folder below the root when a program keeps something in it to itself: it is in use.</param>
    private static IEnumerable<FileInfo> Walk(DirectoryInfo root, CleanCategory c, EnumerationOptions options, HashSet<string> held)
    {
        var open = new Stack<DirectoryInfo>([root]);
        while (open.TryPop(out var folder))
        {
            // Files and folders in one go: asking for them one after the other reads every folder twice.
            var files = new List<FileInfo>();
            try
            {
                foreach (var entry in folder.EnumerateFileSystemInfos("*", options))
                    if (entry is FileInfo f) { if (c.Pattern == "*" || System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(c.Pattern, f.Name)) files.Add(f); }
                    else if (c.Recursive) open.Push((DirectoryInfo)entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if ((ex.HResult & 0xFFFF) is 32 or 33) held.Add(TopFolder([root.FullName], Path.Combine(folder.FullName, "x")));
                continue;
            }
            foreach (var f in files) yield return f;
        }
    }

    /// <summary>Unpacking an archive keeps the old date of change; only the date of creation tells that the file is new here.</summary>
    private static bool Old(FileSystemInfo f, DateTime now, double hours) => (now - f.LastWriteTimeUtc).TotalHours >= hours && (now - f.CreationTimeUtc).TotalHours >= hours;

    /// <summary>Whether a program has the file open or runs from it.</summary>
    private static bool InUse(FileInfo f)
    {
        try
        {
            // Write access is what Windows refuses for a running program; a read-only file can only be asked for reading.
            using var h = new FileStream(f.FullName, FileMode.Open, (f.Attributes & FileAttributes.ReadOnly) != 0 ? FileAccess.Read : FileAccess.ReadWrite, FileShare.None, 1);
            return false;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return false; } // protected, not in use: deleting decides
    }

    /// <summary>Folders that may go once they are empty; a new one is probably waiting for its files.</summary>
    private static List<string> OldFolders(string root, double hours)
    {
        if (!Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return [];
        var now = DateTime.UtcNow;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try { return new DirectoryInfo(RawPath.Of(root)).EnumerateDirectories("*", options).Where(d => (now - d.CreationTimeUtc).TotalHours >= hours).Select(d => d.FullName).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <param name="real">As for files: a folder on the way may have become a link to another place.</param>
    private static void RemoveEmpty(IEnumerable<string> folders, IReadOnlyList<string> real)
    {
        foreach (string dir in folders.OrderByDescending(d => d.Length))
        {
            if (SafeDelete.RealPath(dir) is not { } at || !real.Any(r => at.StartsWith(r + '\\', StringComparison.OrdinalIgnoreCase))) continue;
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static IEnumerable<string> SafeDirectories(string root)
    {
        try { return Directory.EnumerateDirectories(root).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static bool Runs(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <summary>Packed tightly only in 32-bit Windows. With the wrong size Windows refuses to answer, and every Recycle Bin seemed empty.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? rootPath, ref SHQUERYRBINFO info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);

    /// <param name="drive">"C:\\", or null for all drives together.</param>
    public static (long Bytes, int Items) RecycleBinSize(string? drive = null)
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(drive, ref info) == 0 ? (info.i64Size, (int)Math.Min(int.MaxValue, info.i64NumItems)) : (0, 0);
    }
}
