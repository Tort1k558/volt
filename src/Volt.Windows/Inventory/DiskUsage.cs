using System.Diagnostics;
using System.IO.Enumeration;
using System.Runtime.InteropServices;

namespace Volt.Windows.Inventory;

/// <summary>
/// A folder or a file in the scanned tree. A folder's size includes everything inside it, so a child is always a part
/// of its parent: <c>Bytes = sum of Children + SmallBytes</c>.
/// </summary>
public sealed class SpaceNode
{
    public required string Name { get; init; }
    public SpaceNode? Parent { get; internal set; }
    public bool Folder { get; init; }
    public long Bytes { get; internal set; }
    /// <summary>Files inside the folder and its subfolders (1 for a file).</summary>
    public long Files { get; internal set; }
    /// <summary>Newest access, write or creation time of anything inside; null when a part could not be read.</summary>
    public DateTime? ActivityUtc { get; internal set; }
    /// <summary>Folders and files of at least 1 MB, largest first.</summary>
    public IReadOnlyList<SpaceNode> Children { get; internal set; } = [];
    /// <summary>Everything smaller than 1 MB directly inside this folder, as one sum.</summary>
    public long SmallBytes { get; internal set; }
    public string Path => Parent is null ? Name : System.IO.Path.Combine(Parent.Path, Name);

    public IEnumerable<SpaceNode> Descendants()
    {
        var stack = new Stack<SpaceNode>(Children);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            foreach (var child in node.Children) stack.Push(child);
        }
    }
}

public sealed record SpaceProgress(long Files, long Bytes, int Skipped);

public sealed record SpaceReport(SpaceProgress Totals, SpaceNode Root, DateTime ScannedUtc)
{
    /// <summary>Read from the file table: linked files are counted once, so the sums differ from a folder walk.</summary>
    public bool FromTable { get; init; }

    public List<SpaceNode> LargestFiles(long minimumBytes) =>
        Root.Descendants().Where(n => !n.Folder && n.Bytes >= minimumBytes).OrderByDescending(n => n.Bytes).Take(DiskUsage.Limit).ToList();

    /// <summary>
    /// Items without activity for the given days. Only the topmost match of a branch is returned: a folder and its own
    /// subfolder never appear side by side, so the sizes can be added up.
    /// </summary>
    public List<SpaceNode> Unused(int days, long minimumBytes)
    {
        var limit = ScannedUtc.AddDays(-days);
        var found = new List<SpaceNode>();
        var stack = new Stack<SpaceNode>(Root.Children);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node.Bytes < minimumBytes) continue;
            if (node.ActivityUtc <= limit) found.Add(node);
            else foreach (var child in node.Children) stack.Push(child);
        }
        return found.OrderByDescending(n => n.Bytes).Take(DiskUsage.Limit).ToList();
    }
}

/// <summary>Reads names, sizes and dates only. Never opens file contents or follows links and junctions.</summary>
public static class DiskUsage
{
    public const int Limit = 500;
    public const long MiB = 1L << 20;
    private const int MaxDepth = 200;
    /// <summary>Folders down to this depth are read in parallel; deeper ones belong to one of those branches.</summary>
    private const int ParallelDepth = 5;

    private readonly record struct Entry(string? Name, bool Folder, FileAttributes Attributes, long Length, DateTime Activity);

    private static readonly EnumerationOptions Options = new()
    {
        AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false, ReturnSpecialDirectories = false, BufferSize = 64 * 1024,
    };

    /// <summary>Whole NTFS drives are read from their file table when Volt runs as administrator; everything else folder by folder.</summary>
    public static SpaceReport ScanFast(string root, CancellationToken token, IProgress<SpaceProgress>? progress = null)
    {
        if (MftScanner.Supports(root))
            try { return MftScanner.Scan(root, token, progress); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException or ArgumentException or IndexOutOfRangeException) { /* an unusual table: walk the folders */ }
        return Scan(root, token, progress);
    }

    public static SpaceReport Scan(string root, CancellationToken token, IProgress<SpaceProgress>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        var directory = new DirectoryInfo(root);
        if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new DirectoryNotFoundException(directory.FullName);

        long files = 0, bytes = 0, lastReport = Stopwatch.GetTimestamp();
        int skipped = 0;
        var parallel = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 8) };

        void Report()
        {
            long last = Interlocked.Read(ref lastReport), now = Stopwatch.GetTimestamp();
            if (progress is null || now - last < Stopwatch.Frequency / 4 || Interlocked.CompareExchange(ref lastReport, now, last) != last) return;
            progress.Report(new(Interlocked.Read(ref files), Interlocked.Read(ref bytes), Volatile.Read(ref skipped)));
        }

        SpaceNode Visit(string path, string name, int depth)
        {
            token.ThrowIfCancellationRequested();
            var folders = new List<string>();
            var children = new List<SpaceNode>();
            long own = 0, count = 0, small = 0;
            var newest = DateTime.MinValue;
            bool complete = true;
            try
            {
                var entries = new FileSystemEnumerable<Entry>(path, static (ref FileSystemEntry e) =>
                {
                    long length = e.IsDirectory ? 0 : e.Length;
                    var time = e.LastWriteTimeUtc;
                    if (e.LastAccessTimeUtc > time) time = e.LastAccessTimeUtc;
                    if (e.CreationTimeUtc > time) time = e.CreationTimeUtc;
                    return new Entry(e.IsDirectory || length >= MiB ? e.FileName.ToString() : null, e.IsDirectory, e.Attributes, length, time.UtcDateTime);
                }, Options);
                foreach (var e in entries)
                {
                    if ((e.Attributes & FileAttributes.ReparsePoint) != 0 && (e.Folder || e.Length == 0)) { Interlocked.Increment(ref skipped); continue; }
                    if (e.Folder) { folders.Add(e.Name!); continue; }
                    long size = e.Name is null ? e.Length : SizeOnDisk(System.IO.Path.Combine(path, e.Name), e.Attributes, e.Length);
                    own += size;
                    count++;
                    DateTime? activity = e.Activity.Year > 1601 ? e.Activity : null;
                    if (activity is null) complete = false;
                    else if (activity > newest) newest = activity.Value;
                    if (size >= MiB) children.Add(new SpaceNode { Name = e.Name!, Bytes = size, Files = 1, ActivityUtc = activity });
                    else small += size;
                }
            }
            catch (Exception ex) when ((depth > 0 && ex is IOException) || ex is UnauthorizedAccessException)
            {
                Interlocked.Increment(ref skipped);
                complete = false;
            }
            Interlocked.Add(ref files, count);
            Interlocked.Add(ref bytes, own);
            Report();

            if (depth >= MaxDepth && folders.Count > 0)
            {
                Interlocked.Add(ref skipped, folders.Count);
                complete = false;
                folders.Clear();
            }
            var nodes = new SpaceNode[folders.Count];
            void One(int i) => nodes[i] = Visit(System.IO.Path.Combine(path, folders[i]), folders[i], depth + 1);
            if (depth < ParallelDepth && folders.Count > 1) Parallel.For(0, folders.Count, parallel, One);
            else for (int i = 0; i < folders.Count; i++) One(i);

            var node = new SpaceNode { Name = name, Folder = true };
            foreach (var child in nodes)
            {
                own += child.Bytes;
                count += child.Files;
                if (child.ActivityUtc is { } time) { if (time > newest) newest = time; }
                else if (child.Files > 0) complete = false;
                if (child.Bytes >= MiB) children.Add(child);
                else small += child.Bytes;
            }
            foreach (var child in children) child.Parent = node;
            children.Sort(static (a, b) => b.Bytes.CompareTo(a.Bytes));
            children.TrimExcess();
            node.Children = children;
            node.Bytes = own;
            node.Files = count;
            node.SmallBytes = small;
            node.ActivityUtc = complete && newest > DateTime.MinValue ? newest : null;
            return node;
        }

        SpaceNode tree;
        try { tree = Visit(directory.FullName, directory.FullName, 0); }
        catch (AggregateException ex)
        {
            token.ThrowIfCancellationRequested();
            throw ex.Flatten().InnerExceptions[0];
        }
        token.ThrowIfCancellationRequested();
        return new(new(files, bytes, skipped), tree, DateTime.UtcNow);
    }

    /// <summary>Size of one folder; 0 when it does not exist or cannot be read.</summary>
    public static long Measure(string path, CancellationToken token = default)
    {
        try { return Directory.Exists(path) ? Scan(path, token).Totals.Bytes : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Compressed, sparse and cloud-only files take less space than their length says.</summary>
    private static long SizeOnDisk(string path, FileAttributes attributes, long length)
    {
        const FileAttributes recall = (FileAttributes)0x400000;
        if ((attributes & (FileAttributes.Compressed | FileAttributes.SparseFile | FileAttributes.Offline | recall)) == 0) return length;
        uint low = GetCompressedFileSize(path.Length < 248 ? path : @"\\?\" + path, out uint high);
        if (low == uint.MaxValue && Marshal.GetLastWin32Error() != 0) return length;
        return ((long)high << 32) | low;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetCompressedFileSizeW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSize(string fileName, out uint high);
}
