namespace Volt.Windows.Recovery;

/// <summary>What lies directly in one folder of the search result.</summary>
public sealed record LostFolder(string Name, string Path, List<LostFile> Files)
{
    public long Size => Files.Sum(f => f.Size);
}

public static class LostFolders
{
    /// <summary>Path of the group of files whose folder is not known.</summary>
    public const string Unknown = "?";

    /// <summary>Subfolders with everything below them, and the files directly in the folder.</summary>
    /// <param name="largestFirst">Whoever looks for photos finds them on top then, and the thousand little pictures of web pages below.</param>
    public static (List<LostFolder> Folders, List<LostFile> Files) Open(IEnumerable<LostFile> files, string path, bool largestFirst = false)
    {
        var folders = new Dictionary<string, List<LostFile>>(StringComparer.OrdinalIgnoreCase);
        var lookup = folders.GetAlternateLookup<ReadOnlySpan<char>>();
        var direct = new List<LostFile>();
        var unknown = new List<LostFile>();
        foreach (var f in files)
        {
            if (f.FolderUnknown) { if (path.Length == 0) unknown.Add(f); else if (path == Unknown) direct.Add(f); continue; }
            if (path == Unknown) continue;
            var rest = f.Folder.AsSpan();
            if (path.Length > 0)
            {
                if (!rest.StartsWith(path, StringComparison.OrdinalIgnoreCase) || rest.Length > path.Length && rest[path.Length] != '\\') continue;
                rest = rest.Length == path.Length ? default : rest[(path.Length + 1)..];
            }
            if (rest.IsEmpty) { direct.Add(f); continue; }
            int cut = rest.IndexOf('\\');
            var name = cut < 0 ? rest : rest[..cut];
            if (!lookup.TryGetValue(name, out var list)) lookup[name] = list = [];
            list.Add(f);
        }
        var result = folders.Select(p => new LostFolder(p.Key, path.Length == 0 ? p.Key : path + "\\" + p.Key, p.Value)).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (largestFirst) result = result.OrderByDescending(g => g.Size).ToList(); // equal ones stay in the order of their names
        if (unknown.Count > 0) result.Add(new("", Unknown, unknown));
        return (result, direct);
    }

    public static string Parent(string path) => path.LastIndexOf('\\') is > 0 and var cut ? path[..cut] : "";
}
