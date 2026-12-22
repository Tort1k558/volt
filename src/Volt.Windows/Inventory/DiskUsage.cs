using System.Diagnostics;
using System.IO;

namespace Volt.Windows.Inventory;

public sealed record SpaceEntry(string Path, bool Folder, long Bytes, DateTime? ActivityUtc);
public sealed record SpaceProgress(long Files, long Bytes, int Skipped);
public sealed record SpaceReport(SpaceProgress Totals, IReadOnlyList<SpaceEntry> Entries, DateTime ScannedUtc)
{
    public IEnumerable<SpaceEntry> Largest(bool folders, long minimumBytes, int days) =>
        Entries.Where(e => e.Folder == folders && e.Bytes >= minimumBytes &&
            (days == 0 || e.ActivityUtc <= ScannedUtc.AddDays(-days)))
            .OrderByDescending(e => e.Bytes).Take(DiskUsage.Limit);
}

/// <summary>Logical sizes only. Never open file contents or descend through reparse points.</summary>
public static class DiskUsage
{
    public const int Limit = 500;
    public const long MiB = 1L << 20;
    public static IReadOnlyList<int> Ages { get; } = [0, 30, 90, 180, 365];

    public static SpaceReport Scan(string root, CancellationToken token, IProgress<SpaceProgress>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        var directory = new DirectoryInfo(root);
        if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new DirectoryNotFoundException(directory.FullName);

        var now = DateTime.UtcNow;
        long files = 0, bytes = 0;
        int skipped = 0;
        var clock = Stopwatch.StartNew();
        // Keep the largest entries in each age bucket, so old files cannot be displaced by new ones.
        var heaps = new Dictionary<(bool, int), PriorityQueue<SpaceEntry, long>>();
        void Keep(FileSystemInfo item, long size, DateTime? activity)
        {
            if (size < MiB) return;
            int age = activity.HasValue ? (int)(now - activity.Value).TotalDays : 0;
            int bucket = Ages.LastOrDefault(days => days <= age);
            var key = (item is DirectoryInfo, bucket);
            if (!heaps.TryGetValue(key, out var heap)) heaps[key] = heap = new();
            if (heap.Count == Limit && heap.Peek().Bytes >= size) return;
            heap.Enqueue(new(item.FullName, key.Item1, size, activity), size);
            if (heap.Count > Limit) heap.Dequeue();
        }

        DateTime Visit(DirectoryInfo folder, int depth)
        {
            token.ThrowIfCancellationRequested();
            long start = bytes;
            int before = skipped;
            var newest = DateTime.MinValue;
            try
            {
                foreach (var item in folder.EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    if (clock.ElapsedMilliseconds >= 250)
                    {
                        progress?.Report(new(files, bytes, skipped));
                        clock.Restart();
                    }
                    try
                    {
                        if ((item.Attributes & FileAttributes.ReparsePoint) != 0) { skipped++; continue; }
                        DateTime activity;
                        if (item is DirectoryInfo child)
                        {
                            if (depth >= 128) { skipped++; continue; }
                            activity = Visit(child, depth + 1);
                        }
                        else if (item is FileInfo file)
                        {
                            long length = file.Length;
                            activity = file.LastAccessTimeUtc;
                            if (file.LastWriteTimeUtc > activity) activity = file.LastWriteTimeUtc;
                            if (file.CreationTimeUtc > activity) activity = file.CreationTimeUtc;
                            files++;
                            bytes += length;
                            Keep(file, length, activity.Year > 1601 ? activity : null);
                            if (activity.Year <= 1601) skipped++;
                        }
                        else continue;
                        if (activity > newest) newest = activity;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
                }
            }
            catch (Exception ex) when (depth > 0 && ex is (IOException or UnauthorizedAccessException)) { skipped++; }
            if (depth > 0) Keep(folder, bytes - start, before == skipped ? newest : null);
            return newest;
        }

        Visit(directory, 0);
        token.ThrowIfCancellationRequested();
        return new(new(files, bytes, skipped), heaps.Values.SelectMany(h => h.UnorderedItems.Select(x => x.Element)).ToList(), now);
    }
}
