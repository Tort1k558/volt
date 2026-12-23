using System.Globalization;
using System.IO.Compression;
using System.Text;
using Volt.Windows.Inventory;

namespace Volt.Windows.Space;

/// <param name="Change">Bytes gained (positive) or lost since the earlier scan.</param>
public sealed record SpaceChange(string Path, bool Folder, long Before, long Now)
{
    public long Change => Now - Before;
}

public sealed record SpaceSnapshot(string File, DateTime TakenUtc);

/// <summary>
/// Keeps the sizes of folders and large files from earlier scans of a drive and tells what grew since then. Names and
/// sizes only, stored next to Volt's other data; nothing leaves the PC.
/// </summary>
public sealed class SpaceHistory(string directory)
{
    public const int Keep = 14;
    private const string Stamp = "yyyyMMdd-HHmmss";

    /// <summary>
    /// Scans made in different ways are never compared with each other: from the file table (u) and folder by folder (g). Until
    /// 0.53 they were called t and f and held lengths instead of the space taken; those are removed.
    /// </summary>
    private static string Drive(string root, bool fromTable) => char.ToUpperInvariant(root[0]) + (fromTable ? "u" : "g");

    /// <summary>Newest first.</summary>
    public List<SpaceSnapshot> List(string root, bool fromTable)
    {
        if (!Directory.Exists(directory)) return [];
        var list = new List<SpaceSnapshot>();
        foreach (string file in Directory.EnumerateFiles(directory, $"space-{Drive(root, fromTable)}-*.gz"))
            if (DateTime.TryParseExact(System.IO.Path.GetFileNameWithoutExtension(file)[9..], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at))
                list.Add(new(file, at));
        return list.OrderByDescending(s => s.TakenUtc).ToList();
    }

    /// <summary>
    /// Stores a scan of a whole drive. Scans less than an hour apart replace each other, so a few clicks on "Analyze"
    /// do not push out the older ones that are worth comparing with.
    /// </summary>
    public void Save(SpaceReport report)
    {
        Directory.CreateDirectory(directory);
        foreach (string outdated in Directory.EnumerateFiles(directory, "space-??-*.gz").Where(f => System.IO.Path.GetFileName(f)[7] is 't' or 'f')) File.Delete(outdated);
        var old = List(report.Root.Name, report.FromTable);
        string file = System.IO.Path.Combine(directory, $"space-{Drive(report.Root.Name, report.FromTable)}-{report.ScannedUtc.ToString(Stamp, CultureInfo.InvariantCulture)}.gz"), partial = file + ".tmp";
        using (var writer = new StreamWriter(new GZipStream(File.Create(partial), CompressionLevel.Fastest), new UTF8Encoding(false)))
        {
            // One line per item: depth, kind, size, name. The order alone gives the tree.
            void Write(SpaceNode node, int depth)
            {
                writer.Write(depth.ToString(CultureInfo.InvariantCulture));
                writer.Write(node.Folder ? "\tD\t" : "\tF\t");
                writer.Write(node.Bytes.ToString(CultureInfo.InvariantCulture));
                writer.Write('\t');
                writer.Write(node.Name);
                writer.Write('\n');
                foreach (var child in node.Children) Write(child, depth + 1);
            }
            Write(report.Root, 0);
        }
        File.Move(partial, file, overwrite: true);
        // The scan before the previous one stays when the previous one is younger than an hour.
        if (old.Count > 1 && report.ScannedUtc - old[0].TakenUtc < TimeSpan.FromHours(1) && old[0].TakenUtc - old[1].TakenUtc < TimeSpan.FromHours(1)) File.Delete(old[0].File);
        foreach (var extra in List(report.Root.Name, report.FromTable).Skip(Keep)) File.Delete(extra.File);
    }

    internal static SpaceNode? Load(string file)
    {
        try
        {
            using var reader = new StreamReader(new GZipStream(File.OpenRead(file), CompressionMode.Decompress), Encoding.UTF8);
            var path = new List<(SpaceNode Node, List<SpaceNode> Children)>();
            SpaceNode? root = null;
            while (reader.ReadLine() is { } line)
            {
                var p = line.Split('\t', 4);
                int depth = int.Parse(p[0], CultureInfo.InvariantCulture);
                if (depth > path.Count) return null;
                var children = new List<SpaceNode>();
                var node = new SpaceNode { Folder = p[1] == "D", Bytes = long.Parse(p[2], CultureInfo.InvariantCulture), Name = p[3], Children = children };
                path.RemoveRange(depth, path.Count - depth);
                if (depth == 0) root = node;
                else { node.Parent = path[depth - 1].Node; path[depth - 1].Children.Add(node); }
                path.Add((node, children));
            }
            return root;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or IndexOutOfRangeException or UnauthorizedAccessException) { return null; }
    }

    public static List<SpaceChange> Compare(string snapshotFile, SpaceNode now, long minimumBytes) =>
        Load(snapshotFile) is { } before ? Compare(before, now, minimumBytes) : [];

    /// <summary>
    /// The places where the change really happened. A folder is listed only for the part that its listed subfolders do
    /// not explain, so nothing appears twice.
    /// </summary>
    internal static List<SpaceChange> Compare(SpaceNode before, SpaceNode now, long minimumBytes)
    {
        var result = new List<SpaceChange>();
        void Visit(SpaceNode? a, SpaceNode? b)
        {
            var any = (b ?? a)!;
            long was = a?.Bytes ?? 0, bytes = b?.Bytes ?? 0;
            // New or gone as a whole: its contents add nothing.
            if (a is null || b is null || !any.Folder)
            {
                if (Math.Abs(bytes - was) >= minimumBytes) result.Add(new(any.Path, any.Folder, was, bytes));
                return;
            }
            var old = a.Children.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            int start = result.Count;
            foreach (var child in b.Children) { old.Remove(child.Name, out var same); Visit(same, child); }
            foreach (var gone in old.Values) Visit(gone, null);
            long explained = 0;
            for (int i = start; i < result.Count; i++) explained += result[i].Change;
            long rest = bytes - was - explained;
            if (Math.Abs(rest) >= minimumBytes) result.Add(new(any.Path, true, bytes - rest, bytes));
        }
        Visit(before, now);
        return result.OrderByDescending(c => c.Change).ToList();
    }
}
