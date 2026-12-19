using System.Management;
using System.Text.Json;

namespace Volt.Windows.Optimization;

/// <summary>One-off maintenance actions. Each returns a short result text for the UI.</summary>
public static class Maintenance
{
    /// <summary>
    /// Creates a System Restore point (administrator, System Protection must be on for the system drive).
    /// Windows creates at most one point per 24 hours by default; then the call succeeds without a new point.
    /// </summary>
    public static bool CreateRestorePoint(string description, out string message)
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\default", new ConnectionOptions { EnablePrivileges = true });
            using var cls = new ManagementClass(scope, new ManagementPath("SystemRestore"), null);
            using var input = cls.GetMethodParameters("CreateRestorePoint");
            input["Description"] = description;
            input["RestorePointType"] = 12u;   // MODIFY_SETTINGS
            input["EventType"] = 100u;         // BEGIN_SYSTEM_CHANGE
            using var output = cls.InvokeMethod("CreateRestorePoint", input, null);
            uint code = Convert.ToUInt32(output?["ReturnValue"] ?? 1u);
            message = code == 0 ? "ok" : code == 1058 ? "disabled" : $"code {code}";
            return code == 0;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }

    /// <summary>Sends TRIM for the free space of every SSD volume (defrag /L), as Windows' weekly optimisation does.</summary>
    public static string TrimSsds()
    {
        var results = new List<string>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            string letter = drive.Name.TrimEnd('\\');
            string output = Shell.Run("defrag.exe", $"{letter} /L /U", throwOnError: false, timeoutMs: 600_000);
            results.Add($"{letter} " + (output.Contains("0x8900002A", StringComparison.OrdinalIgnoreCase) ? "—" : "✓"));
        }
        return string.Join("  ", results);
    }

    /// <summary>Removes superseded Windows component versions (DISM /StartComponentCleanup). Can take several minutes.</summary>
    public static string ComponentCleanup() =>
        LastLine(Shell.Run("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup /NoRestart", throwOnError: false, timeoutMs: 3_600_000));

    public static string FlushDns() => LastLine(Shell.Run("ipconfig.exe", "/flushdns", throwOnError: false));

    public static void RestartExplorer()
    {
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("explorer")) { try { p.Kill(); } catch (Exception) { } p.Dispose(); }
        // Windows restarts the shell by itself; start it if it did not within a few seconds.
        Thread.Sleep(3000);
        if (System.Diagnostics.Process.GetProcessesByName("explorer").Length == 0)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = true });
    }

    private static string LastLine(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";
}

/// <summary>Remembers what Volt changed and the previous state, so every change can be undone later, even after a restart.</summary>
public sealed class OptimizationJournal
{
    public sealed record Entry(string Id, DateTime AppliedUtc, string Backup);

    private readonly string _path;
    private List<Entry> _entries;

    public OptimizationJournal(string path)
    {
        _path = path;
        try { _entries = File.Exists(path) ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? [] : []; }
        catch (Exception) { _entries = []; }
    }

    public IReadOnlyList<Entry> Entries => _entries;
    public Entry? Find(string id) => _entries.LastOrDefault(e => e.Id == id);

    /// <summary>Keeps the first backup: re-applying must not overwrite the original state with an already changed one.</summary>
    public void Record(string id, string backup)
    {
        if (Find(id) is not null) return;
        _entries.Add(new Entry(id, DateTime.UtcNow, backup));
        Save();
    }

    public void Remove(string id)
    {
        _entries.RemoveAll(e => e.Id == id);
        Save();
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, _path, overwrite: true);
    }
}
