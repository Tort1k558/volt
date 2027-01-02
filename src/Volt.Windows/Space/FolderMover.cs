using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Space;

/// <summary>Why a folder cannot be moved; <see cref="Key"/> is the suffix of a localisation key.</summary>
public sealed class MoveException(string key, string detail = "") : IOException(key + (detail.Length > 0 ? ": " + detail : ""))
{
    public string Key { get; } = key;
    public string Detail { get; } = detail;
}

/// <param name="Phase">"copy" or "verify".</param>
public sealed record MoveProgress(string Phase, long Done, long Total);

/// <param name="Leftover">Old copy that could not be deleted completely, or null.</param>
/// <param name="Gone">The drive with the old copy disappeared at the very end; what was saved there in the last moment is only there.</param>
public sealed record MoveResult(long Bytes, string? Leftover, bool Gone = false);

/// <summary>
/// Moves a folder to another drive and leaves a junction at the old path, so programs keep working. The original is
/// deleted only after every file was read back from the new drive and matched, and nothing changed meanwhile. Any
/// failure or cancellation before that point leaves the original exactly as it was.
/// </summary>
public static class FolderMover
{
    public const string OldSuffix = ".volt-old", PartialSuffix = ".volt-partial", BackSuffix = ".volt-back";
    /// <summary>Free space that stays on the target drive.</summary>
    public const long Reserve = 2L << 30;

    /// <summary>Tests run on one drive.</summary>
    [ThreadStatic] internal static bool AllowSameDrive;

    /// <summary>Called when the copy is verified and the original still in its place; for tests.</summary>
    [ThreadStatic] internal static Action? BeforeSwap;

    /// <summary>Called when the link stands and the original is about to be deleted; for tests.</summary>
    [ThreadStatic] internal static Action? BeforeDelete;

    /// <summary>Seconds to wait for a folder in use, where a test holds it on purpose and waiting proves nothing. Null = as long as always.</summary>
    [ThreadStatic] internal static double? Patience;

    private sealed record Item(string Relative, long Length, DateTime WriteUtc, FileAttributes Attributes, bool Folder, DateTime MadeUtc);

    public static MoveResult Move(string source, string target, CancellationToken token, IProgress<MoveProgress>? progress = null)
    {
        source = Normalize(source);
        target = Normalize(target);
        using var alone = Alone(source, target);
        GuardSource(source);
        if (IsLink(source)) throw new MoveException("link");
        if (Directory.Exists(target) || File.Exists(target)) throw new MoveException("targetExists", target);
        var items = Snapshot(source);
        CheckTarget(source, target, items.Sum(i => i.Length));
        CheckNotBusy(source);

        CopyVerified(source, target, items, token, progress);
        string old = source + OldSuffix;
        BeforeSwap?.Invoke();
        try { Settle(target); Rename(source, old, Patience ?? 15); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            bool there = There(target, items);
            if (there && !There(source, items)) throw new MoveException("sourceGone", target);
            DeleteTree(target);
            throw there ? new MoveException("busy", ex.Message) : new MoveException("gone", Path.GetPathRoot(target)!);
        }
        // Until now a program could still save into the folder, and that would be deleted with the original. Under its new name
        // nobody finds the folder, and no file in it is open, or it could not have been renamed.
        if (!Unchanged(old, items))
        {
            if (!There(old, items)) throw new MoveException("sourceGone", target);
            Rename(old, source, 60);
            DeleteTree(target);
            throw new MoveException("changed");
        }
        try { CreateJunction(source, target); Settle(source); }
        catch (Exception)
        {
            if (Directory.Exists(source)) Directory.Delete(source, recursive: false);
            Rename(old, source, 60);
            DeleteTree(target);
            throw;
        }
        BeforeDelete?.Invoke();
        // The original is the only copy anybody can reach as long as the other drive does not answer.
        if (!There(target, items))
        {
            Directory.Delete(source, recursive: false);
            Rename(old, source, 60);
            throw new MoveException("gone", Path.GetPathRoot(target)!);
        }
        return new(items.Sum(i => i.Length), DeleteTree(old) ? null : old);
    }

    /// <summary>
    /// Whether the drive really gives something of this folder. Names alone prove nothing: for some seconds after a drive has
    /// been pulled out Windows answers from memory.
    /// </summary>
    private static unsafe bool There(string folder, List<Item> items)
    {
        try
        {
            if (!Directory.Exists(folder)) return false;
            if (items.Where(i => !i.Folder && i.Length > 0).MaxBy(i => i.Length) is not { } largest) return true;
            using var file = File.OpenHandle(Path.Combine(folder, largest.Relative), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, (FileOptions)0x20000000);
            byte* memory = (byte*)NativeMemory.AlignedAlloc(4096, 4096);
            try { return RandomAccess.Read(file, new Span<byte>(memory, 4096), 0) >= 0; }
            finally { NativeMemory.AlignedFree(memory); }
        }
        catch (FileNotFoundException) { return Directory.Exists(folder); } // deleted by a program, which is a change and no loss of the drive
        catch (IOException ex) { return (ex.HResult & 0xFFFF) is 32 or 33; } // in use by a program
        catch (UnauthorizedAccessException) { return true; }
    }

    /// <summary>For the message: did it end because a drive is no longer there?</summary>
    private static bool Lost(IOException ex, string path)
    {
        string root = Path.GetPathRoot(Inventory.RawPath.Plain(path))!;
        if ((ex.HResult & 0xFFFF) is 21 or 433 or 1006 or 1167 && ex.Message.Contains(root, StringComparison.OrdinalIgnoreCase)) return true;
        try { return !new DriveInfo(root).IsReady; } catch (ArgumentException) { return false; }
    }

    /// <summary>Brings a moved folder back: the junction is replaced by the real files and the copy on the other drive is removed.</summary>
    public static MoveResult Restore(string source, string target, CancellationToken token, IProgress<MoveProgress>? progress = null)
    {
        source = Normalize(source);
        target = Normalize(target);
        using var alone = Alone(source, target);
        if (!IsLink(source) || !SamePath(LinkTarget(source), target)) throw new MoveException("notMoved");
        var items = Snapshot(target);
        CheckTarget(target, source, items.Sum(i => i.Length));
        CheckNotBusy(target);

        string staged = source + BackSuffix;
        CopyVerified(target, staged, items, token, progress);
        Settle(staged);
        BeforeSwap?.Invoke();
        Directory.Delete(source, recursive: false); // removes the junction only
        // Whatever was saved through the junction meanwhile is in the target alone.
        bool unchanged = Unchanged(target, items), gone = !unchanged && !There(target, items);
        // Without the other drive the new copy is the only one: it has to stay, whatever may have been saved over there.
        if (!unchanged && !gone)
        {
            CreateJunction(source, target);
            DeleteTree(staged);
            throw new MoveException("changed");
        }
        try { Rename(staged, source, 60); Settle(source); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The files on the other drive are still complete: point to them again.
            if (Directory.Exists(source)) return new(items.Sum(i => i.Length), target, gone); // back in place, only not certain to be on the drive yet
            // If they are not, the new copy waits under its other name, and the next start puts it in place.
            if (gone || !There(target, items)) throw new MoveException("busy", ex.Message);
            CreateJunction(source, target);
            DeleteTree(staged);
            throw new MoveException("busy", ex.Message);
        }
        return new(items.Sum(i => i.Length), !gone && DeleteTree(target) ? null : target, gone);
    }

    /// <summary>
    /// A copy that grows looks like one that was cut off. Another Volt, of somebody else who is signed in or with another window, cleared it
    /// away in the middle of the move. So whoever works on a folder says so to all others.
    /// </summary>
    private static Volt.Core.Files.OnlyOnce Alone(string source, string target) =>
        Volt.Core.Files.OnlyOnce.Take("move " + source, "move " + target) ?? throw new MoveException("elsewhere", source);

    /// <summary>Something of an unfinished move is lying around. Only looks, so it can be asked at every start.</summary>
    public static bool Unfinished(string source, string target) =>
        !Directory.Exists(source) || new[] { source + OldSuffix, source + BackSuffix, source + BackSuffix + PartialSuffix, target + PartialSuffix }.Any(Directory.Exists);

    private static readonly object Recovering = new();

    /// <summary>
    /// Finishes or undoes a move that was interrupted by a power loss or a crash. Returns true when the folder is a
    /// junction to the target (the move is complete), false when it is an ordinary folder again. Throws "leftover" when only
    /// the user can decide. Nothing is deleted before the same files are known to be complete in another place.
    /// </summary>
    public static bool Recover(string source, string target)
    {
        source = Normalize(source);
        target = Normalize(target);
        string old = source + OldSuffix, back = source + BackSuffix, partial = target + PartialSuffix;
        using var alone = Alone(source, target);
        lock (Recovering)
        {
            if (Directory.Exists(source) && IsLink(source))
            {
                if (!SamePath(LinkTarget(source), target)) return false;
                // The link is made only after the copy was verified and got its name. If the name is missing, it did not
                // reach the drive in time: what looks unfinished is the complete copy, perhaps the only one.
                if (!Directory.Exists(target)) { if (!Directory.Exists(partial)) return true; Rename(partial, target, 5); }
                Drop(partial);
                Drop(back + PartialSuffix);
                Drop(back);
                Drop(old);
                return true;
            }
            // An empty folder is a link that was not finished.
            if (Directory.Exists(source) && Directory.Exists(old) && !Directory.EnumerateFileSystemEntries(source).Any()) Directory.Delete(source, recursive: false);
            if (!Directory.Exists(source))
            {
                if (Directory.Exists(old) && Directory.Exists(target) && !Covers(old, target))
                {
                    // Deleting the original had begun, so the copy is complete and the link only got lost.
                    if (!Covers(target, old)) throw new MoveException("leftover", old);
                    CreateJunction(source, target);
                    Settle(source);
                    Drop(old);
                    return true;
                }
                if (Directory.Exists(old)) Rename(old, source, 5);
                else if (Directory.Exists(back)) Rename(back, source, 5);
                else return false;
            }
            if (Directory.Exists(old)) throw new MoveException("leftover", old);
            Drop(partial);
            Drop(back + PartialSuffix);
            // A complete second copy would only take up room. Whatever else is there belongs to the user.
            foreach (string copy in new[] { back, target }) if (Directory.Exists(copy) && Covers(source, copy)) DeleteTree(copy);
            return false;
        }
        static void Drop(string folder) { if (Directory.Exists(folder)) DeleteTree(folder); }
    }

    /// <summary>Every file of the copy is in the whole folder as well, with the same size and time.</summary>
    private static bool Covers(string whole, string copy)
    {
        try
        {
            var have = Snapshot(whole).Where(i => !i.Folder).ToDictionary(i => i.Relative, StringComparer.OrdinalIgnoreCase);
            return Snapshot(copy).Where(i => !i.Folder).All(i => have.TryGetValue(i.Relative, out var h) && h.Length == i.Length && h.WriteUtc == i.WriteUtc);
        }
        catch (IOException) { return false; }
    }

    /// <summary>
    /// Makes sure that a new name is on the drive and not only in memory. Two drives write their notes independently: without
    /// this the old files could be gone while the other drive does not know the new folder yet.
    /// </summary>
    private static void Settle(string folder)
    {
        foreach (string path in new[] { folder, Path.GetDirectoryName(folder)! })
        {
            // Backup semantics open a folder, "reparse point" the link itself.
            using var handle = CreateFile(path, 0x40000000, 7, IntPtr.Zero, 3, 0x02000000 | 0x00200000, IntPtr.Zero);
            // The parent may be write-protected (the root of a drive without administrator rights); the folder itself never is.
            if (handle.IsInvalid && path != folder) continue;
            if (handle.IsInvalid || !FlushFileBuffers(handle)) throw new IOException(new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);
        }
    }

    /// <summary>What would make the move of this folder be refused, whatever the target; "" when nothing does. Reads names only.</summary>
    public static string Obstacle(string folder)
    {
        try { GuardSource(Normalize(folder)); Snapshot(folder); return ""; }
        catch (MoveException ex) { return ex.Key; }
        catch (IOException) { return "access"; }
    }

    public static bool IsLink(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string Normalize(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) throw new MoveException("path", path);
        // "Games." would become "Games", and another folder than the one that was chosen would be moved.
        if (path.Split('\\', '/').Any(p => p is not ("." or "..") && Inventory.RawPath.IsOdd(p))) throw new MoveException("names", path);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static bool SamePath(string? a, string b) => a is not null && string.Equals(Path.TrimEndingDirectorySeparator(a), b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the link at the old place still leads to where the folder was moved.</summary>
    public static bool LeadsTo(string source, string target)
    {
        try { return IsLink(source) && SamePath(LinkTarget(source), target); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string? LinkTarget(string path) => new DirectoryInfo(path).LinkTarget;

    /// <summary>Folders of Windows and installed programs, drive roots and whole profile folders are never moved.</summary>
    private static void GuardSource(string source)
    {
        if (!Directory.Exists(source)) throw new MoveException("missing", source);
        if (string.Equals(Path.GetPathRoot(source), source, StringComparison.OrdinalIgnoreCase)) throw new MoveException("system");
        static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        foreach (string tree in new[] { Folder(Environment.SpecialFolder.Windows), Folder(Environment.SpecialFolder.ProgramFiles), Folder(Environment.SpecialFolder.ProgramFilesX86) })
            if (tree.Length > 0 && (source + "\\").StartsWith(tree + "\\", StringComparison.OrdinalIgnoreCase)) throw new MoveException("system");
        // A folder that contains the profile's own folders is the profile or one of its containers.
        foreach (string inner in new[] { Folder(Environment.SpecialFolder.LocalApplicationData), Folder(Environment.SpecialFolder.ApplicationData), Folder(Environment.SpecialFolder.UserProfile), Folder(Environment.SpecialFolder.CommonApplicationData), Folder(Environment.SpecialFolder.Windows) })
            if (inner.Length > 0 && (inner + "\\").StartsWith(source + "\\", StringComparison.OrdinalIgnoreCase)) throw new MoveException("system");
        // OneDrive does not follow links: to it a moved folder is a deleted one, and it would delete it on the server as well.
        foreach (string? cloud in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }.Select(Environment.GetEnvironmentVariable))
            if (cloud is { Length: > 3 } && ((source + "\\").StartsWith(Path.TrimEndingDirectorySeparator(cloud) + "\\", StringComparison.OrdinalIgnoreCase) || (cloud + "\\").StartsWith(source + "\\", StringComparison.OrdinalIgnoreCase))) throw new MoveException("cloud", source);
    }

    private static void CheckTarget(string from, string to, long bytes)
    {
        string fromRoot = Path.GetPathRoot(from)!, toRoot = Path.GetPathRoot(to)!;
        if (!AllowSameDrive && fromRoot.Equals(toRoot, StringComparison.OrdinalIgnoreCase)) throw new MoveException("sameDrive");
        var drive = new DriveInfo(toRoot);
        if (!drive.IsReady || drive.DriveType != DriveType.Fixed || drive.DriveFormat is not ("NTFS" or "ReFS")) throw new MoveException("drive", toRoot);
        if (drive.AvailableFreeSpace < bytes + Reserve) throw new MoveException("space");
    }

    /// <summary>A folder with open files cannot be renamed; finding that out before copying saves the user a long wait.</summary>
    private static void CheckNotBusy(string folder)
    {
        string probe = folder + OldSuffix;
        if (Directory.Exists(probe)) throw new MoveException("leftover", probe);
        try { Rename(folder, probe, Patience ?? 5); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new MoveException("busy", ex.Message); }
        Rename(probe, folder, 60); // the folder must never stay under the other name
    }

    /// <summary>
    /// Virus scanners and the search index open new files for a moment, and a folder with an open file cannot be renamed.
    /// Waiting a little is better than giving up, above all when hours of copying are already done.
    /// </summary>
    private static void Rename(string from, string to, double seconds)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try { Directory.Move(from, to); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && clock.Elapsed.TotalSeconds < seconds && Directory.Exists(from) && !Directory.Exists(to)) { Thread.Sleep(100); }
        }
    }

    private static List<Item> Snapshot(string root)
    {
        var list = new List<Item>();
        root = Inventory.RawPath.Of(root); // "nul" in it is a file, and names may be longer than 260 characters
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false };
        void Visit(string folder)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
            {
                // Links inside would be copied as contents or break; encrypted files would silently lose their protection.
                if ((info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Encrypted)) != 0) throw new MoveException("links", Inventory.RawPath.Plain(info.FullName));
                // Opened by its name, "report." is the file "report": it would be copied twice and the other one be lost.
                if (Inventory.RawPath.IsOdd(info.Name)) throw new MoveException("names", Inventory.RawPath.Plain(info.FullName));
                // Made by Linux programs: an ordinary folder would mix "Data" and "data".
                if (!names.Add(info.Name)) throw new MoveException("case", Inventory.RawPath.Plain(info.FullName));
                // Only the name is here, the content lies on a server: 0x1000 offline, 0x40000 and 0x400000 fetched when opened.
                if (((int)info.Attributes & 0x441000) != 0) throw new MoveException("cloud", Inventory.RawPath.Plain(info.FullName));
                bool isFolder = info is DirectoryInfo;
                // The list of a folder may hold an old size and date: for a file with two names Windows renews only the one it was opened by.
                if (!isFolder) info.Refresh();
                list.Add(new(Path.GetRelativePath(root, info.FullName), info is FileInfo f ? f.Length : 0, info.LastWriteTimeUtc, info.Attributes, isFolder, info.CreationTimeUtc));
                if (isFolder) Visit(info.FullName);
            }
        }
        try { Visit(root); }
        catch (UnauthorizedAccessException ex) { throw new MoveException("access", ex.Message); }
        return list;
    }

    private static void CopyVerified(string from, string to, List<Item> items, CancellationToken token, IProgress<MoveProgress>? progress)
    {
        (from, to) = (Inventory.RawPath.Of(from), Inventory.RawPath.Of(to));
        string partial = to + PartialSuffix;
        if (Directory.Exists(partial)) DeleteTree(partial); // our own unfinished copy
        long total = items.Sum(i => i.Length), done = 0;
        try
        {
            Directory.CreateDirectory(partial);
            var root = new DirectoryInfo(from);
            var (made, written, form) = (root.CreationTimeUtc, root.LastWriteTimeUtc, root.Attributes);
            // Before the first file is in it: nobody else may read it, not even for a moment.
            FileExtras.RootAccess(from, partial);
            FileExtras.TakeForm(partial, form);
            FileExtras.CopyStreams(from, partial, token);
            const FileAttributes kept = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive | FileAttributes.NotContentIndexed | FileAttributes.Temporary;
            var hashes = new byte[items.Count][];
            var first = new Dictionary<(uint, uint, uint), int>();
            var buffer = new byte[1 << 20];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            void Report(string phase, bool force = false)
            {
                if (!force && clock.ElapsedMilliseconds < 200) return;
                progress?.Report(new(phase, done, total));
                clock.Restart();
            }
            foreach (var folder in items.Where(i => i.Folder))
            {
                string path = Path.Combine(partial, folder.Relative);
                Directory.CreateDirectory(path);
                FileExtras.OwnAccess(Path.Combine(from, folder.Relative), path, folder: true);
                FileExtras.TakeForm(path, folder.Attributes);
                FileExtras.CopyStreams(Path.Combine(from, folder.Relative), path, token);
            }
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Folder) continue;
                string destination = Path.Combine(partial, items[i].Relative);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using (var input = new FileStream(Path.Combine(from, items[i].Relative), FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan))
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite, 1))
                {
                    FileExtras.TakeForm(destination, items[i].Attributes);
                    bool holes = (items[i].Attributes & FileAttributes.SparseFile) != 0;
                    if (items[i].Length > 0) output.SetLength(items[i].Length);
                    int read;
                    long got = 0;
                    while ((read = input.Read(buffer)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        hash.AppendData(buffer, 0, read);
                        // The disk of a virtual machine is mostly holes. Skipped, they stay holes; reading back checks them like everything else.
                        if (holes && !buffer.AsSpan(0, read).ContainsAnyExcept((byte)0)) output.Position += read; else output.Write(buffer, 0, read);
                        got += read;
                        done += read;
                        Report("copy");
                    }
                    if (got != items[i].Length) throw new MoveException("changed", items[i].Relative);
                    output.Flush(flushToDisk: true);
                }
                hashes[i] = hash.GetHashAndReset();
                // One file with two names stays one: changed under one name, the other shows it too. Only when the contents agree as well.
                if (Cleanup.SafeDelete.NamesOf(Path.Combine(from, items[i].Relative)) is { Names: > 1 } file)
                {
                    if (first.TryGetValue(file.Id, out int same) && hashes[same].AsSpan().SequenceEqual(hashes[i]) && FileExtras.SameFile(Path.Combine(partial, items[same].Relative), destination)) continue;
                    first.TryAdd(file.Id, i);
                }
                FileExtras.CopyStreams(Path.Combine(from, items[i].Relative), destination, token);
                File.SetCreationTimeUtc(destination, items[i].MadeUtc);
                File.SetLastWriteTimeUtc(destination, items[i].WriteUtc);
                File.SetAttributes(destination, (items[i].Attributes & kept) is var own && own == 0 ? FileAttributes.Normal : own);
                // Last: a file that may only be read would take neither dates nor attributes any more.
                FileExtras.OwnAccess(Path.Combine(from, items[i].Relative), destination, folder: false);
            }
            Report("copy", force: true);
            done = 0;
            Report("verify", force: true); // at once, also where everything is read back within the first fifth of a second
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Folder) continue;
                byte[] found = HashOnDrive(Path.Combine(partial, items[i].Relative), n => { token.ThrowIfCancellationRequested(); done += n; Report("verify"); });
                if (!found.AsSpan().SequenceEqual(hashes[i])) throw new MoveException("mismatch", items[i].Relative);
            }
            // Folders last: every file made in them has changed their date.
            foreach (var item in items.AsEnumerable().Reverse())
            {
                string path = Path.Combine(partial, item.Relative);
                if (item.Folder)
                {
                    Directory.SetCreationTimeUtc(path, item.MadeUtc);
                    Directory.SetLastWriteTimeUtc(path, item.WriteUtc);
                }
                // "Archive" is set by writing, so a file without any of them has to be told as well.
                if ((item.Attributes & kept) != (File.GetAttributes(path) & kept)) File.SetAttributes(path, (item.Attributes & kept) is var a && a == 0 ? FileAttributes.Normal : a);
            }
            if ((form & kept) != 0) File.SetAttributes(partial, form & kept);
            token.ThrowIfCancellationRequested();
            // When the drive it came from is gone, this is the last copy: it gets its name and stays.
            if (!Unchanged(from, items) && There(from, items)) throw new MoveException("changed");
            Rename(partial, to, 60);
            try { Directory.SetCreationTimeUtc(to, made); Directory.SetLastWriteTimeUtc(to, written); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a date is no reason to begin again */ }
        }
        catch (Exception ex)
        {
            if (Directory.Exists(partial)) DeleteTree(partial);
            if (ex is IOException lost and not MoveException)
                foreach (string side in new[] { to, from }) if (Lost(lost, side)) throw new MoveException("gone", Path.GetPathRoot(Inventory.RawPath.Plain(side))!);
            throw;
        }
    }

    private static bool Unchanged(string folder, List<Item> items)
    {
        static IEnumerable<(string, long, DateTime)> Files(List<Item> list) => list.Where(i => !i.Folder).Select(i => (i.Relative, i.Length, i.WriteUtc)).Order();
        try { return Files(Snapshot(folder)).SequenceEqual(Files(items)); }
        catch (IOException) { return false; } // for example a link that was not there before
    }

    /// <summary>Reads a file from the drive itself. An ordinary read would be answered from the memory of Windows, which still holds what was just written.</summary>
    private static unsafe byte[] HashOnDrive(string path, Action<int> read)
    {
        const FileOptions noBuffering = (FileOptions)0x20000000;
        const int size = 1 << 20;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, noBuffering);
        // Such reads need whole sectors, in memory as well as on the drive.
        byte* memory = (byte*)NativeMemory.AlignedAlloc(size, 4096);
        try
        {
            for (long at = 0, length = RandomAccess.GetLength(file); at < length;)
            {
                int n = RandomAccess.Read(file, new Span<byte>(memory, size), at);
                if (n <= 0) break;
                hash.AppendData(new ReadOnlySpan<byte>(memory, n));
                at += n;
                read(n);
            }
        }
        finally { NativeMemory.AlignedFree(memory); }
        return hash.GetHashAndReset();
    }

    /// <summary>Deletes a folder without following links. Returns false when something remained.</summary>
    private static bool DeleteTree(string root)
    {
        bool all = true;
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true, RecurseSubdirectories = false };
        void Visit(string folder)
        {
            List<FileSystemInfo> entries;
            try { entries = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { all = false; return; } // the drive is gone, for example
            foreach (var info in entries)
            {
                try
                {
                    if (info is DirectoryInfo && (info.Attributes & FileAttributes.ReparsePoint) == 0) { Visit(info.FullName); continue; }
                    if ((info.Attributes & FileAttributes.ReadOnly) != 0) info.Attributes &= ~FileAttributes.ReadOnly;
                    if (info is DirectoryInfo link) link.Delete(false); else info.Delete();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { all = false; }
            }
            try
            {
                var self = new DirectoryInfo(folder);
                if ((self.Attributes & FileAttributes.ReadOnly) != 0) self.Attributes &= ~FileAttributes.ReadOnly;
                self.Delete(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { all = false; }
        }
        Visit(Inventory.RawPath.Of(root)); // literally: ".. " inside would be the folder above
        return all;
    }

    /// <summary>A junction needs no administrator rights, unlike a symbolic link.</summary>
    internal static void CreateJunction(string link, string target)
    {
        const uint genericWrite = 0x40000000, openExisting = 3, backupSemantics = 0x02000000, openReparsePoint = 0x00200000, setReparsePoint = 0x000900A4, mountPoint = 0xA0000003;
        Directory.CreateDirectory(link);
        byte[] substitute = Encoding.Unicode.GetBytes(@"\??\" + target + "\\"), print = Encoding.Unicode.GetBytes(target);
        var data = new byte[8 + 8 + substitute.Length + 2 + print.Length + 2];
        BinaryPrimitives.WriteUInt32LittleEndian(data, mountPoint);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), (ushort)(data.Length - 8));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), (ushort)substitute.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), (ushort)(substitute.Length + 2));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), (ushort)print.Length);
        substitute.CopyTo(data, 16);
        print.CopyTo(data, 16 + substitute.Length + 2);
        using var handle = CreateFile(link, genericWrite, 0, IntPtr.Zero, openExisting, backupSemantics | openReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid || !DeviceIoControl(handle, setReparsePoint, data, data.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
            throw new MoveException("junction", new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlushFileBuffers(SafeFileHandle handle);
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
}
