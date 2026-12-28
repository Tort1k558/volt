namespace Volt.Windows.Recovery;

/// <summary>A copy that a program made of a document before it was saved.</summary>
public sealed record Draft(string Path, string Name, DateTime ChangedUtc, long Bytes);

/// <summary>
/// "I did not save it" is asked more often than "I deleted it", and the text is mostly still there: Office and Notepad++ keep copies in
/// hidden folders under names that no program opens. Needs no administrator rights and searches no drive.
/// </summary>
public static class Drafts
{
    private static readonly HashSet<string> Documents = new(StringComparer.OrdinalIgnoreCase) { ".asd", ".wbk", ".doc", ".docx", ".docm", ".xls", ".xlsx", ".xlsm", ".xlsb", ".ppt", ".pptx", ".pptm" };

    public static List<Draft> Find() => Find(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    internal static List<Draft> Find(string roaming, string local)
    {
        var found = new List<Draft>();
        void Look(string folder, bool deep, Func<string, bool> wanted)
        {
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = deep, MaxRecursionDepth = 2, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                foreach (var f in new DirectoryInfo(folder).EnumerateFiles("*", options))
                    // "~$" marks a document that is open; XLSTART and STARTUP hold templates that are loaded at every start.
                    if (f.Length > 0 && !f.Name.StartsWith("~$", StringComparison.Ordinal) && f.Directory?.Name.ToUpperInvariant() is not ("XLSTART" or "STARTUP") && wanted(f.Name))
                        found.Add(new(f.FullName, NameFor(f.FullName), f.LastWriteTimeUtc, f.Length));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the program is not installed */ }
        }
        bool Document(string name) => Documents.Contains(Path.GetExtension(name));
        Look(Path.Combine(local, @"Microsoft\Office\UnsavedFiles"), true, Document);
        foreach (string program in new[] { "Word", "Excel", "PowerPoint" }) Look(Path.Combine(roaming, "Microsoft", program), true, Document);
        Look(Path.Combine(roaming, @"Notepad++\backup"), false, _ => true);
        return found.OrderByDescending(d => d.ChangedUtc).ToList();
    }

    /// <summary>
    /// "new 1@2026-12-15_131721" is what Notepad++ calls the copy of "new 1", and ".asd" is an ordinary Word document that Word refuses
    /// to open by a double click. The first bytes tell which kind it is.
    /// </summary>
    internal static string NameFor(string path)
    {
        string name = Path.GetFileName(path), kind = Path.GetExtension(name);
        if (System.Text.RegularExpressions.Regex.Match(name, @"^(.+)@\d{4}-\d\d-\d\d_\d{6}$") is { Success: true } m)
        {
            string plain = m.Groups[1].Value;
            return Path.HasExtension(plain) ? plain : plain + ".txt";
        }
        if (!kind.Equals(".asd", StringComparison.OrdinalIgnoreCase) && !kind.Equals(".wbk", StringComparison.OrdinalIgnoreCase)) return name;
        try
        {
            Span<byte> head = stackalloc byte[4];
            using var file = Open(path);
            if (file.ReadAtLeast(head, 4, throwOnEndOfStream: false) < 4) return name;
            if (head.SequenceEqual("PK\u0003\u0004"u8)) return Path.ChangeExtension(name, ".docx");
            if (head.SequenceEqual<byte>([0xD0, 0xCF, 0x11, 0xE0])) return Path.ChangeExtension(name, ".doc");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return name;
    }

    /// <summary>Copies them side by side; an existing file is never replaced. Returns how many succeeded.</summary>
    public static int Save(IEnumerable<Draft> drafts, string folder)
    {
        int done = 0;
        foreach (var d in drafts)
            try
            {
                string target = Path.Combine(folder, d.Name);
                for (int n = 2; File.Exists(target); n++) target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(d.Name)} ({n}){Path.GetExtension(d.Name)}");
                using (var from = Open(d.Path))
                using (var to = new FileStream(target, FileMode.CreateNew, FileAccess.Write)) from.CopyTo(to);
                File.SetLastWriteTimeUtc(target, d.ChangedUtc);
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the others may still work */ }
        return done;
    }

    /// <summary>The program may have the copy open itself.</summary>
    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}
