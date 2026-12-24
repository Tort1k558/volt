using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Volt.Windows.Cleanup;

/// <summary>A group of files that can be deleted safely, such as temporary files or a cache.</summary>
/// <param name="Id">Stable id; also the localisation key suffix ("clean.cat.&lt;id&gt;").</param>
/// <param name="Roots">Folders whose contents are cleaned; the folders themselves are kept.</param>
/// <param name="Pattern">File name pattern inside the roots.</param>
/// <param name="MinAgeHours">Only files neither created nor modified for at least this long are deleted (0 = any age); a folder below the root is cleaned only when this holds for everything in it.</param>
/// <param name="DefaultOn">Selected by default; categories with side effects (shader caches, dumps) are off.</param>
/// <param name="NotNow">True while Windows still needs these files, for example for an update that is finished at the next restart.</param>
/// <param name="BlockingProcesses">Process names that must not be running (a browser holding its cache open).</param>
public sealed record CleanCategory(
    string Id,
    IReadOnlyList<string> Roots,
    string Pattern = "*",
    double MinAgeHours = 0,
    bool DefaultOn = true,
    bool NeedsAdmin = false,
    IReadOnlyList<string>? BlockingProcesses = null,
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
    /// <summary>The largest first-level folders inside the category roots (name, bytes), biggest first.</summary>
    public List<(string Name, long Bytes)> Largest { get; set; } = [];
}

public sealed class CleanResult
{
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
        string[] chromium =
        [
            Path.Combine(local, "Google", "Chrome", "User Data"),
            Path.Combine(local, "Microsoft", "Edge", "User Data"),
            Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"),
            Path.Combine(local, "Yandex", "YandexBrowser", "User Data"),
            Path.Combine(local, "Vivaldi", "User Data"),
        ];
        var chromiumCaches = new List<string>();
        foreach (string root in chromium.Where(Directory.Exists))
        {
            foreach (string profile in SafeDirectories(root))
            {
                string name = Path.GetFileName(profile);
                if (name != "Default" && !name.StartsWith("Profile ", StringComparison.Ordinal)) continue;
                chromiumCaches.Add(Path.Combine(profile, "Cache", "Cache_Data"));
                chromiumCaches.Add(Path.Combine(profile, "Code Cache"));
                chromiumCaches.Add(Path.Combine(profile, "GPUCache"));
            }
        }
        string operaRoot = Path.Combine(local, "Opera Software");
        if (Directory.Exists(operaRoot))
            foreach (string profile in SafeDirectories(operaRoot)) chromiumCaches.Add(Path.Combine(profile, "Cache", "Cache_Data"));
        var firefoxCaches = new List<string>();
        string firefoxProfiles = Path.Combine(local, "Mozilla", "Firefox", "Profiles");
        if (Directory.Exists(firefoxProfiles))
            foreach (string profile in SafeDirectories(firefoxProfiles)) firefoxCaches.Add(Path.Combine(profile, "cache2"));

        return
        [
            new("usertemp", TempRoot(Path.GetTempPath()) is { } temp ? [temp] : [], MinAgeHours: 24),
            new("wintemp", [Path.Combine(windows, "Temp")], MinAgeHours: 24, NeedsAdmin: true),
            new("wer", [Path.Combine(local, "Microsoft", "Windows", "WER"), Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportArchive"),
                Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportQueue")]),
            new("thumbs", [Path.Combine(local, "Microsoft", "Windows", "Explorer")], "thumbcache_*.db", Recursive: false),
            new("browsers", chromiumCaches, BlockingProcesses: ["chrome", "msedge", "brave", "browser", "vivaldi", "opera"]),
            new("firefox", firefoxCaches, BlockingProcesses: ["firefox"]),
            new("crashdumps", [Path.Combine(local, "CrashDumps")], DefaultOn: false),
            new("shadercache", [Path.Combine(local, "D3DSCache"), Path.Combine(local, "NVIDIA", "DXCache"), Path.Combine(local, "NVIDIA", "GLCache"),
                Path.Combine(local, "AMD", "DxCache"), Path.Combine(local, "AMD", "DxcCache"), Path.Combine(local, "AMD", "VkCache"),
                Path.Combine(local, "Intel", "ShaderCache")], DefaultOn: false),
            new("winupdate", [Path.Combine(windows, "SoftwareDistribution", "Download")], DefaultOn: false, NeedsAdmin: true, MinAgeHours: 72, NotNow: () => Inventory.HealthCheck.RebootReasons().Count > 0),
            new("recyclebin", [], DefaultOn: false, IsRecycleBin: true),
        ];
    }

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

    public static List<CleanEstimate> Analyze(IEnumerable<CleanCategory> categories, bool elevated, CancellationToken cancellation = default)
    {
        var list = new List<CleanEstimate>();
        foreach (var c in categories)
        {
            cancellation.ThrowIfCancellationRequested();
            var e = new CleanEstimate { Category = c };
            if (c.IsRecycleBin)
            {
                (e.Bytes, e.Files) = RecycleBinSize();
            }
            else
            {
                var byFolder = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in EnumerateTargets(c, cancellation))
                {
                    e.Bytes += f.Length;
                    e.Files++;
                    string group = c.Roots.Count > 1 ? AppOf(f.FullName) : TopFolder(c.Roots, f.FullName);
                    byFolder[group] = byFolder.GetValueOrDefault(group) + f.Length;
                }
                e.Largest = byFolder.OrderByDescending(kv => kv.Value).Take(5).Select(kv => (kv.Key, kv.Value)).ToList();
                if (c.NeedsAdmin && !elevated) e.Blocked = "admin";
            }
            if (c.NotNow?.Invoke() == true) e.Blocked = "restart";
            string? running = RunningProcess(c.BlockingProcesses);
            if (running is not null) e.Blocked = "running:" + running;
            list.Add(e);
        }
        return list;
    }

    public static CleanResult Clean(IEnumerable<CleanCategory> categories, CancellationToken cancellation = default) => Clean(categories, null, cancellation);

    /// <param name="listed">For tests: called when the list is made and nothing has been deleted yet.</param>
    internal static CleanResult Clean(IEnumerable<CleanCategory> categories, Action? listed, CancellationToken cancellation = default)
    {
        var result = new CleanResult();
        foreach (var c in categories)
        {
            cancellation.ThrowIfCancellationRequested();
            if (RunningProcess(c.BlockingProcesses) is not null || c.NotNow?.Invoke() == true) continue;
            if (c.IsRecycleBin)
            {
                var (bytes, files) = RecycleBinSize();
                // SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND
                if (SHEmptyRecycleBin(IntPtr.Zero, null, 0x7) == 0) { result.FreedBytes += bytes; result.Deleted += files; }
                continue;
            }
            var folders = c.Recursive ? c.Roots.SelectMany(root => OldFolders(root, c.MinAgeHours)).ToList() : [];
            var units = EnumerateTargets(c, cancellation).ToList().GroupBy(f => c.MinAgeHours > 0 && TopFolder(c.Roots, f.FullName) is { Length: > 0 } top ? top : f.FullName, StringComparer.OrdinalIgnoreCase);
            listed?.Invoke();
            var real = c.Roots.Select(SafeDelete.RealPath).OfType<string>().ToList();
            foreach (var unit in units)
            {
                cancellation.ThrowIfCancellationRequested();
                // One file in use means that the program is running, and it needs the files next to it as well.
                if (unit.Count() > 1 && unit.Any(InUse)) { result.Skipped += unit.Count(); continue; }
                foreach (var f in unit)
                {
                    if (SafeDelete.File(f.FullName, real)) { result.FreedBytes += f.Length; result.Deleted++; }
                    else result.Skipped++;
                }
            }
            RemoveEmpty(folders);
        }
        return result;
    }

    /// <summary>First folder below the category root that contains the file; files directly in the root form one group ("").</summary>
    internal static string TopFolder(IEnumerable<string> roots, string file)
    {
        foreach (string root in roots)
        {
            string r = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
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
        string local = Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) + Path.DirectorySeparatorChar;
        if (!file.StartsWith(local, StringComparison.OrdinalIgnoreCase)) return Path.GetPathRoot(file) ?? "";
        var parts = file[local.Length..].Split(Path.DirectorySeparatorChar);
        return parts.Length > 2 ? $"{parts[0]}{Path.DirectorySeparatorChar}{parts[1]}" : parts[0];
    }

    /// <summary>Files of a category. Links and junctions are never followed, so cleaning cannot escape the root.</summary>
    internal static IEnumerable<FileInfo> EnumerateTargets(CleanCategory c, CancellationToken cancellation)
    {
        var now = DateTime.UtcNow;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = c.Recursive,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
            ReturnSpecialDirectories = false,
        };
        foreach (string root in c.Roots)
        {
            if (!Directory.Exists(root)) continue;
            var rootInfo = new DirectoryInfo(root);
            if ((rootInfo.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            IEnumerable<FileInfo> files;
            try { files = rootInfo.EnumerateFiles(c.Pattern, options); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (c.MinAgeHours <= 0)
            {
                foreach (var f in files) { cancellation.ThrowIfCancellationRequested(); yield return f; }
                continue;
            }
            foreach (var group in files.GroupBy(f => TopFolder([root], f.FullName), StringComparer.OrdinalIgnoreCase))
            {
                cancellation.ThrowIfCancellationRequested();
                // Files directly in the folder stand alone; what lies in a folder belongs together.
                if (group.Key.Length > 0 && group.Any(f => !Old(f, now, c.MinAgeHours))) continue;
                foreach (var f in group) if (Old(f, now, c.MinAgeHours)) yield return f;
            }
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
        try { return new DirectoryInfo(root).EnumerateDirectories("*", options).Where(d => (now - d.CreationTimeUtc).TotalHours >= hours).Select(d => d.FullName).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static void RemoveEmpty(IEnumerable<string> folders)
    {
        foreach (string dir in folders.OrderByDescending(d => d.Length))
        {
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static IEnumerable<string> SafeDirectories(string root)
    {
        try { return Directory.EnumerateDirectories(root).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static string? RunningProcess(IReadOnlyList<string>? names)
    {
        if (names is null) return null;
        foreach (string name in names)
        {
            var found = Process.GetProcessesByName(name);
            bool running = found.Length > 0;
            foreach (var p in found) p.Dispose();
            if (running) return name;
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? rootPath, ref SHQUERYRBINFO info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);

    private static (long Bytes, int Items) RecycleBinSize()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (info.i64Size, (int)Math.Min(int.MaxValue, info.i64NumItems)) : (0, 0);
    }
}
