using System.IO;
using Microsoft.Win32;

namespace Volt.Desktop.Services;

/// <summary>
/// A copy of Volt that winget has installed. winget remembers the checksum of every file and refuses to remove or update a
/// program that has replaced its own, so such a copy leaves updates to winget. All others are none of its business.
/// </summary>
public static class WingetCopy
{
    public const string Id = "Tort1k558.Volt", Command = "winget upgrade " + Id;

    private static readonly Lazy<bool> Here = new(() => Is(Updater.AppFolder));
    /// <summary>The Volt that is running now.</summary>
    public static bool Running => Here.Value;

    public static bool Is(string app) => Is(app, Installed());

    /// <summary>
    /// By the folder winget makes for a user or for everybody, and by its own list of installed programs: the folder can be chosen,
    /// and the list of the user is out of sight when Volt runs as another administrator.
    /// </summary>
    internal static bool Is(string app, IEnumerable<string> installed)
    {
        string folder = Plain(app);
        return folder.Contains(@"\WinGet\Packages\" + Id + "_", StringComparison.OrdinalIgnoreCase)
            || installed.Any(i => i.Length > 0 && Plain(i).Equals(folder, StringComparison.OrdinalIgnoreCase));
    }

    private static List<FileStream>? _held;

    /// <summary>
    /// winget removes the old files one by one, and only Volt.exe resists while it runs: an update then left nothing but Volt.exe.
    /// With all files in use it stops before the first one is gone, and works as soon as Volt has been closed.
    /// </summary>
    /// <param name="data">Folders of settings and recordings: beside the program in a portable copy, and Volt has to write there.</param>
    public static void HoldFiles(params string[] data) { if (Running) _held ??= Hold(Updater.AppFolder, data); }

    internal static List<FileStream> Hold(string app, params string[] data)
    {
        var held = new List<FileStream>();
        var own = data.Select(d => Plain(d) + Path.DirectorySeparatorChar).ToList();
        // The list of winget itself (".db") stays free.
        foreach (string file in Directory.EnumerateFiles(app, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".db", StringComparison.OrdinalIgnoreCase) && !own.Any(d => Path.GetFullPath(f).StartsWith(d, StringComparison.OrdinalIgnoreCase))))
            try { held.Add(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* somebody else has it */ }
        return held;
    }

    private static string Plain(string folder)
    {
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder.Trim('"'))); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return folder; }
    }

    /// <summary>Folders in which winget has put Volt, as it notes them for "Installed apps".</summary>
    private static List<string> Installed()
    {
        var found = new List<string>();
        foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) })
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var list = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                foreach (string name in list?.GetSubKeyNames().Where(n => n.StartsWith(Id + "_", StringComparison.OrdinalIgnoreCase)) ?? [])
                {
                    using var entry = list!.OpenSubKey(name);
                    if (entry?.GetValue("InstallLocation") is string folder) found.Add(folder);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { /* the folder still tells */ }
        return found;
    }
}
