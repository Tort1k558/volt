namespace Volt.Windows.Recovery;

/// <summary>What lies directly in one folder of the search result.</summary>
/// <remarks>Counted once and where the folder is made, in the background: one folder may hold every find, half a million of them.</remarks>
public sealed class LostFolder
{
    public LostFolder(string name, string path, List<LostFile> files)
    {
        (Name, Path, Files) = (name, path, files);
        foreach (var f in files)
        {
            Size += f.Size;
            if (f.State == LostState.Lost) Lost++; else if (f.State == LostState.Damaged) Damaged++;
        }
    }

    public string Name { get; }
    public string Path { get; }
    public List<LostFile> Files { get; }
    public long Size { get; }
    public int Lost { get; }
    public int Damaged { get; }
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
        var result = folders.Select(p => Joined(path, p.Key, p.Value)).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (largestFirst) result = result.OrderByDescending(g => g.Size).ToList(); // equal ones stay in the order of their names
        if (unknown.Count > 0) result.Add(new("", Unknown, unknown));
        // Found by their content they are called jpg-0001 and lie in the order of the drive, a photo among a hundred little pictures
        // of web pages. Their size is the only thing that tells them apart.
        return (result, path == Unknown ? direct.OrderByDescending(f => f.Size).ToList() : direct);
    }

    /// <summary>
    /// A folder that holds nothing but one other folder is no place to stop at: "Users\\anna\\Pictures" is one line and one click.
    /// </summary>
    private static LostFolder Joined(string path, string name, List<LostFile> files)
    {
        string start = path.Length == 0 ? name : path + "\\" + name;
        var common = files[0].Folder.AsSpan();
        foreach (var f in files)
        {
            var other = f.Folder.AsSpan();
            while (common.Length > start.Length && !(other.StartsWith(common, StringComparison.OrdinalIgnoreCase) && (other.Length == common.Length || other[common.Length] == '\\')))
                common = common[..common.LastIndexOf('\\')];
            if (common.Length <= start.Length) return new(name, start, files);
        }
        return common.Length <= start.Length ? new(name, start, files) : new(common[(path.Length == 0 ? 0 : path.Length + 1)..].ToString(), common.ToString(), files);
    }

    public static string Parent(string path) => path.LastIndexOf('\\') is > 0 and var cut ? path[..cut] : "";
}
