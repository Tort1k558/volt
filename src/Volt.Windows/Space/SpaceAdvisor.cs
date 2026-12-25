using System.Text.RegularExpressions;
using Microsoft.Win32;
using Volt.Windows.Inventory;
using Volt.Windows.Optimization;

namespace Volt.Windows.Space;

/// <summary>Something large on the system drive that Volt recognises. Kind is a localisation key suffix ("space.kind.&lt;kind&gt;").</summary>
/// <param name="Name">Program name, for example "ComfyUI"; empty when the kind says it all.</param>
/// <param name="Reclaimable">Bytes known to be free for the taking inside (Docker build cache), or null.</param>
/// <param name="Command">Command that clears a re-downloadable cache, or "".</param>
/// <param name="Obstacle">Why the folder cannot be moved ("links", "cloud", "access"), or "".</param>
public sealed record SpaceFinding(string Kind, string Name, string Path, long Bytes, long? Reclaimable = null, string Command = "", string Obstacle = "");

/// <summary>
/// Finds the usual large residents of a full system drive by their well-known locations: AI models, Docker and WSL
/// disks, the page file, the hibernation file, Steam libraries and developer caches. Reads sizes only.
/// </summary>
public static class SpaceAdvisor
{
    public const long Minimum = 512L << 20;

    public static List<SpaceFinding> Find(CancellationToken token)
    {
        string system = Path.GetPathRoot(Environment.SystemDirectory)!;
        var found = new List<SpaceFinding>();
        void AddFolder(string kind, string name, string path, string command = "")
        {
            token.ThrowIfCancellationRequested();
            if (!path.StartsWith(system, StringComparison.OrdinalIgnoreCase) || FolderMover.IsLink(path)) return;
            long bytes = DiskUsage.Measure(path, token);
            if (bytes >= Minimum) found.Add(new(kind, name, path, bytes, Command: command, Obstacle: kind == "models" ? FolderMover.Obstacle(path) : ""));
        }

        foreach (var (name, path) in ModelFolders()) AddFolder("models", name, path);
        foreach (string file in VirtualDisks())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                // The disk of a Linux can have holes; then it takes less than its length.
                long bytes = FolderReader.OnDrive(file) ?? new FileInfo(file).Length;
                bool docker = file.Contains(@"\Docker\", StringComparison.OrdinalIgnoreCase);
                if (bytes >= Minimum && file.StartsWith(system, StringComparison.OrdinalIgnoreCase))
                    found.Add(new(docker ? "docker" : "wsl", "", file, bytes, docker ? VirtualDisk.DockerBuildCache() : null));
            }
            catch (IOException) { }
        }
        foreach (string library in SteamLibraries()) AddFolder("steam", "", Path.Combine(library, "steamapps", "common"));
        foreach (var (name, path, command) in DeveloperCaches()) AddFolder("cache", name, path, command);

        long hibernation = HibernationTweak.HiberfilBytes();
        if (hibernation >= Minimum) found.Add(new("hibernation", "", Path.Combine(system, "hiberfil.sys"), hibernation));
        long page = RootFile(system, "pagefile.sys");
        if (page >= Minimum) found.Add(new("pagefile", "", Path.Combine(system, "pagefile.sys"), page));
        return found.OrderByDescending(f => f.Bytes).ToList();
    }

    private static long RootFile(string root, string name)
    {
        try { return new DirectoryInfo(root).EnumerateFiles(name, new EnumerationOptions { AttributesToSkip = 0 }).FirstOrDefault()?.Length ?? 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static string Known(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);

    private static IEnumerable<string> Folders(string path)
    {
        try { return Directory.Exists(path) ? Directory.GetDirectories(path) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static IEnumerable<(string Name, string Path)> ModelFolders()
    {
        string local = Known(Environment.SpecialFolder.LocalApplicationData), roaming = Known(Environment.SpecialFolder.ApplicationData),
            profile = Known(Environment.SpecialFolder.UserProfile), documents = Known(Environment.SpecialFolder.MyDocuments);
        foreach (string install in Folders(Path.Combine(local, "Comfy-Desktop", "ComfyUI-Installs")))
            yield return ("ComfyUI", Path.Combine(install, "ComfyUI", "models"));
        yield return ("ComfyUI", Path.Combine(documents, "ComfyUI", "models"));
        yield return ("Stability Matrix", Path.Combine(roaming, "StabilityMatrix", "Models"));
        yield return ("Ollama", Environment.GetEnvironmentVariable("OLLAMA_MODELS") is { Length: > 0 } set ? set : Path.Combine(profile, ".ollama", "models"));
        yield return ("LM Studio", Path.Combine(profile, ".lmstudio", "models"));
        yield return ("LM Studio", Path.Combine(profile, ".cache", "lm-studio", "models"));
        yield return ("Hugging Face", Path.Combine(profile, ".cache", "huggingface", "hub"));
        yield return ("GPT4All", Path.Combine(local, "nomic.ai", "GPT4All"));
    }

    private static IEnumerable<string> VirtualDisks()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string docker = Path.Combine(Known(Environment.SpecialFolder.LocalApplicationData), "Docker", "wsl");
        try
        {
            if (Directory.Exists(docker)) files.UnionWith(Directory.GetFiles(docker, "*.vhdx", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }));
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            foreach (string id in key?.GetSubKeyNames() ?? [])
            {
                using var distribution = key!.OpenSubKey(id);
                if (distribution?.GetValue("BasePath") is not string folder) continue;
                if (folder.StartsWith(@"\\?\", StringComparison.Ordinal)) folder = folder[4..];
                string file = Path.Combine(folder, distribution.GetValue("VhdFileName") as string ?? "ext4.vhdx");
                if (File.Exists(file)) files.Add(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return files;
    }

    private static IEnumerable<string> SteamLibraries()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if (key?.GetValue("SteamPath") is not string steam) return [];
        try { return ParseLibraries(File.ReadAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static List<string> ParseLibraries(string vdf) =>
        Regex.Matches(vdf, "\"path\"\\s+\"([^\"]+)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\").Replace('/', '\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    internal static IEnumerable<(string Name, string Path, string Command)> DeveloperCaches()
    {
        string local = Known(Environment.SpecialFolder.LocalApplicationData), profile = Known(Environment.SpecialFolder.UserProfile);
        yield return ("NuGet", Path.Combine(profile, ".nuget", "packages"), "dotnet nuget locals global-packages --clear");
        yield return ("npm", Path.Combine(local, "npm-cache"), "npm cache clean --force");
        yield return ("pnpm", Path.Combine(local, "pnpm", "store"), "pnpm store prune");
        yield return ("Yarn", Path.Combine(local, "Yarn", "Cache"), "yarn cache clean");
        yield return ("pip", Path.Combine(local, "pip", "cache"), "pip cache purge");
        yield return ("uv", Path.Combine(local, "uv", "cache"), "uv cache clean");
        yield return ("Go", Path.Combine(profile, "go", "pkg", "mod"), "go clean -modcache");
        yield return ("Gradle", Path.Combine(profile, ".gradle", "caches"), "");
        yield return ("Maven", Path.Combine(profile, ".m2", "repository"), "");
        yield return ("Cargo", Path.Combine(profile, ".cargo", "registry"), "");
    }
}
