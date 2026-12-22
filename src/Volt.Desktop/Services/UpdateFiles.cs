using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Volt.Desktop.Services;

/// <summary>
/// Replaces the program files in place, so shortcuts, autostart and the administrator task keep working. Only files that
/// are part of the package are touched: recordings, settings and "portable.txt" are never part of it. The replaced files
/// stay in a hidden folder next to Volt until the next update and can be put back at any time.
/// </summary>
public static class UpdateFiles
{
    public const string WorkFolder = ".volt-update", Executable = "Volt.exe";
    private const string Swapping = "swapping", Swapped = "swapped", Confirmed = "confirmed";

    public static string Work(string app) => Path.Combine(app, WorkFolder);
    private static string New(string app) => Path.Combine(Work(app), "new");
    private static string Old(string app) => Path.Combine(Work(app), "old");
    private static string State(string app) => Path.Combine(Work(app), "state.txt");

    /// <summary>Empties the work folder. Throws UnauthorizedAccessException when Volt's folder is write-protected.</summary>
    public static void Begin(string app)
    {
        string work = Work(app);
        if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        Directory.CreateDirectory(work).Attributes |= FileAttributes.Hidden;
    }

    /// <summary>First 64 hexadecimal characters of a ".sha256" file, or null.</summary>
    public static string? ParseChecksum(string text)
    {
        string first = text.Trim().Split([' ', '\t', '\r', '\n'], 2)[0];
        return first.Length == 64 && first.All(Uri.IsHexDigit) ? first.ToLowerInvariant() : null;
    }

    public static string Checksum(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>Unpacks the package and refuses anything that does not look like exactly this version of Volt.</summary>
    /// <returns>The unpacked Volt.exe.</returns>
    public static string Unpack(string app, string zip, string version, Func<string, string?>? versionOf = null)
    {
        string target = New(app);
        using (var archive = ZipFile.OpenRead(zip))
            foreach (var entry in archive.Entries)
            {
                string name = entry.FullName.Replace('/', '\\');
                string top = name.Split('\\')[0];
                if (Path.IsPathRooted(name) || name.Split('\\').Contains("..") || top.Equals("data", StringComparison.OrdinalIgnoreCase) || top.Equals(WorkFolder, StringComparison.OrdinalIgnoreCase)
                    || name.Equals("portable.txt", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"unexpected file {name}");
            }
        ZipFile.ExtractToDirectory(zip, target);
        string exe = Path.Combine(target, Executable);
        if (!File.Exists(exe)) throw new InvalidDataException($"{Executable} is missing");
        string found = ((versionOf ?? ProductVersion)(exe) ?? "").Split('+')[0];
        if (found != version) throw new InvalidDataException($"the package contains version {found}");
        return exe;
    }

    private static string? ProductVersion(string exe) => FileVersionInfo.GetVersionInfo(exe).ProductVersion;

    private static List<string> Files(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f)).OrderBy(f => f == Executable).ToList();

    private static void WriteState(string app, string phase, IEnumerable<string> lines)
    {
        using var file = new FileStream(State(app), FileMode.Create, FileAccess.Write);
        file.Write(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', lines.Prepend(phase))));
        file.Flush(flushToDisk: true);
    }

    private static (string Phase, List<string> Files) ReadState(string app)
    {
        try
        {
            var lines = File.ReadAllText(State(app)).Split('\n');
            return (lines[0], lines.Skip(1).Where(l => l.Length > 1).ToList());
        }
        catch (IOException) { return ("", []); }
        catch (UnauthorizedAccessException) { return ("", []); }
    }

    /// <summary>Moves the old files aside and the new ones into place; Volt.exe last. Volt must not be running.</summary>
    public static void Swap(string app)
    {
        var plan = Files(New(app)).Select(f => (File.Exists(Path.Combine(app, f)) ? "=" : "+") + f).ToList();
        // On disk before the first move: after a power loss the next start knows what to put back.
        WriteState(app, Swapping, plan);
        try
        {
            foreach (string line in plan)
            {
                string f = line[1..], target = Path.Combine(app, f);
                if (line[0] == '=') Move(target, Path.Combine(Old(app), f));
                Move(Path.Combine(New(app), f), target);
            }
            WriteState(app, Swapped, plan);
        }
        catch
        {
            PutBack(app, plan);
            throw;
        }
    }

    private static void Move(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        // Virus scanners like to hold new files for a moment.
        for (int i = 0; ; i++)
            try { File.Move(from, to); return; }
            catch (IOException) when (i < 20 && File.Exists(from) && !File.Exists(to)) { Thread.Sleep(150); }
    }

    private static void PutBack(string app, IEnumerable<string> plan)
    {
        string aside = Path.Combine(Work(app), "removed-" + Guid.NewGuid().ToString("N")[..8]);
        foreach (string line in plan)
        {
            string f = line[1..], target = Path.Combine(app, f), old = Path.Combine(Old(app), f);
            if (line[0] == '=' ? !File.Exists(old) : File.Exists(Path.Combine(New(app), f))) continue; // was not moved yet
            if (File.Exists(target)) Move(target, Path.Combine(aside, f));
            if (line[0] == '=') Move(old, target);
        }
        File.Delete(State(app));
    }

    /// <summary>A replaced version is waiting and can be restored.</summary>
    public static bool CanRollBack(string app) => ReadState(app).Phase is Swapped or Confirmed && File.Exists(Path.Combine(Old(app), Executable));

    public static bool RollBack(string app)
    {
        if (!CanRollBack(app)) return false;
        PutBack(app, ReadState(app).Files);
        return true;
    }

    /// <summary>Called at every start: undoes a replacement that was cut off by a power loss.</summary>
    public static void Recover(string app)
    {
        var (phase, files) = ReadState(app);
        if (phase == Swapping) PutBack(app, files);
        // The guard of the last update has ended by now; 70 MB that nobody needs.
        else if (phase == Confirmed) try { Directory.Delete(Path.Combine(Work(app), "guard"), true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Called when the window is up. True once after an update.</summary>
    public static bool Confirm(string app)
    {
        var (phase, files) = ReadState(app);
        if (phase != Swapped) return false;
        WriteState(app, Confirmed, files);
        foreach (string rest in new[] { New(app) }.Concat(Directory.EnumerateFiles(Work(app), "*.zip")))
            try { if (Directory.Exists(rest)) Directory.Delete(rest, true); else File.Delete(rest); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return true;
    }

    public static bool IsConfirmed(string app) => ReadState(app).Phase == Confirmed;
}
