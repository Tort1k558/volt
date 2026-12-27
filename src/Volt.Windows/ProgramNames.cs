using System.Runtime.InteropServices;

namespace Volt.Windows;

/// <summary>Names for programs that run inside of dotnet, python, java or node.</summary>
public static class ProgramNames
{
    private static readonly HashSet<string> Hosts = new(["dotnet.exe", "python.exe", "pythonw.exe", "java.exe", "javaw.exe", "node.exe"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Inner = new(["bin", "scripts", "venv", ".venv", "env", "runtime", "runtimes", "shared", "x64", "x86", "win64", "win32", "windows-x64", "lib", "tools", "app", "resources", "host"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Outer = new(["program files", "program files (x86)", "programdata", "appdata", "local", "locallow", "roaming", "programs", "packages", "desktop", "documents", "downloads", "windows", "system32"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Many games and programs run inside of dotnet, python or java, and "dotnet.exe crashes" tells nobody which one. The folder
    /// does. Nothing is returned when it is the common installation, and never the name of a user.
    /// </summary>
    public static string OwnerOf(string path)
    {
        string[] parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || !Hosts.Contains(parts[^1])) return "";
        int common = Array.FindIndex(parts, p => p.Equals("common", StringComparison.OrdinalIgnoreCase));
        if (common > 0 && parts[common - 1].Equals("steamapps", StringComparison.OrdinalIgnoreCase) && common + 2 < parts.Length) return parts[common + 1];
        for (int i = parts.Length - 2; i > 0; i--)
        {
            string p = parts[i];
            if (Outer.Contains(p) || parts[i - 1].Equals("Users", StringComparison.OrdinalIgnoreCase) || p.Equals("Users", StringComparison.OrdinalIgnoreCase)) return "";
            bool runtime = Inner.Contains(p) || new[] { "python", "java", "jre", "jdk", "dotnet", "node", "openjdk", "zulu", "temurin" }.Any(r => p.StartsWith(r, StringComparison.OrdinalIgnoreCase));
            if (!runtime && p.Any(char.IsLetter)) return p;
        }
        return "";
    }

    private static readonly string[] Libraries = [@"\steamapps\common\", @"\Epic Games\", @"\GOG Games\", @"\GOG Galaxy\Games\", @"\XboxGames\", @"\EA Games\"];

    /// <summary>
    /// The game inside of a host, or "". All of them were one game called "dotnet" or "javaw", and their recordings were compared with
    /// each other. This name also goes into reports, so only the folders of game libraries count, never a folder of the user.
    /// </summary>
    public static string GameOf(string path)
    {
        if (!Hosts.Contains(Path.GetFileName(path))) return "";
        // The Minecraft launcher of the Store keeps its Java in its own package, the older one in ".minecraft".
        if (path.Contains(@"\Packages\Microsoft.4297127D64EC6_", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\.minecraft\", StringComparison.OrdinalIgnoreCase)) return "Minecraft";
        foreach (string library in Libraries)
            if (path.IndexOf(library, StringComparison.OrdinalIgnoreCase) is >= 0 and var at && path[(at + library.Length)..].Split('\\') is { Length: > 1 } rest) return rest[0];
        return "";
    }

    /// <summary>For the names of games: "tModLoader" instead of "dotnet".</summary>
    public static string Game(int pid, string name) => Hosts.Contains(name + ".exe") && PathOf(pid) is { } path && GameOf(path) is { Length: > 0 } game ? game : name;

    /// <summary>For other programs, shown on this PC only: "ComfyUI (python)" instead of "python".</summary>
    public static string Shown(int pid, string name) => Hosts.Contains(name + ".exe") && PathOf(pid) is { } path && OwnerOf(path) is { Length: > 0 } owner ? $"{owner} ({name})" : name;

    /// <summary>The same for a name with ".exe", which stays as it is when there is nothing to add.</summary>
    public static string ShownFile(int pid, string file)
    {
        if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return file;
        string name = file[..^4], shown = Shown(pid, name);
        return ReferenceEquals(shown, name) ? file : shown;
    }

    /// <summary>Asks for nothing but the path: games with an anti-cheat refuse more than that.</summary>
    public static string? PathOf(int pid)
    {
        const uint limitedInformation = 0x1000;
        IntPtr process = OpenProcess(limitedInformation, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var text = new char[1024];
            int length = text.Length;
            return QueryFullProcessImageName(process, 0, text, ref length) ? new string(text, 0, length) : null;
        }
        finally { CloseHandle(process); }
    }

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref int length);
}
