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

    /// <summary>Removes superseded Windows component versions (DISM /StartComponentCleanup). Can take several minutes.</summary>
    public static string ComponentCleanup() =>
        LastLine(Shell.Run("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup /NoRestart", throwOnError: false, timeoutMs: 3_600_000));

    public static string FlushDns() => LastLine(Shell.Run("ipconfig.exe", "/flushdns", throwOnError: false));

    public static void RestartExplorer()
    {
        // Only the own one: with administrator rights that of everybody else who is signed in was ended too.
        foreach (var p in Own()) { try { p.Kill(); } catch (Exception) { } p.Dispose(); }
        // Windows restarts the shell by itself; start it if it did not within a few seconds.
        Thread.Sleep(3000);
        if (Own().Count == 0) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = true });
        static List<System.Diagnostics.Process> Own()
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            return [.. System.Diagnostics.Process.GetProcessesByName("explorer").Where(p => p.SessionId == me.SessionId)];
        }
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
    /// <summary>How long a change waits for a file that another program holds.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>The file is there but could not be read yet. What is in it is unknown, so nothing may be written.</summary>
    private bool _held;
    private readonly object _lock = new();

    public OptimizationJournal(string path)
    {
        _path = path;
        _entries = [];
        _held = true;
        Load();
    }

    private void Load()
    {
        try
        {
            _entries = File.Exists(_path) ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_path)) ?? [] : [];
            _held = false;
        }
        catch (JsonException)
        {
            // Never write over the only record of the previous state.
            try { File.Copy(_path, _path + ".damaged", overwrite: true); _held = false; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a virus scanner, for example; tried again at the next use */ }
    }

    private List<Entry> Known()
    {
        lock (_lock) { if (_held) Load(); return _entries; }
    }

    /// <summary>Another program may hold the file for a moment. Without it nothing may be changed.</summary>
    private void Patiently(Action work)
    {
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); ; Thread.Sleep(100))
            try { work(); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && clock.Elapsed < Patience) { }
    }

    private void Need() => Patiently(() => { Known(); if (_held) throw new IOException($"{Path.GetFileName(_path)} is in use by another program."); });

    public IReadOnlyList<Entry> Entries => Known();
    public Entry? Find(string id) => Known().LastOrDefault(e => e.Id == id);

    /// <summary>
    /// Keeps the first backup: re-applying must not overwrite the original state with an already changed one. Throws when it
    /// could not be written; then the setting must not be changed.
    /// </summary>
    public void Record(string id, string backup)
    {
        Need();
        if (Find(id) is not null) return;
        Replace([.. _entries, new Entry(id, DateTime.UtcNow, backup)]);
    }

    /// <summary>Forces a setting that was put back onto the drive; replaceable for tests.</summary>
    internal Action Settle { get; init; } = RegistryDisk.Flush;

    /// <summary>To be called when the setting is as it was: only then may the way back be forgotten.</summary>
    public void Remove(string id)
    {
        Need();
        Settle();
        Replace(_entries.Where(e => e.Id != id).ToList());
    }

    /// <summary>In memory only what is on the drive as well.</summary>
    private void Replace(List<Entry> entries)
    {
        Patiently(() => Save(entries));
        lock (_lock) _entries = entries;
    }

    private void Save(List<Entry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string temp = _path + ".tmp";
        // On disk before the setting is changed: a crash in between must not cost the way back.
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write))
        {
            file.Write(JsonSerializer.SerializeToUtf8Bytes(entries, new JsonSerializerOptions { WriteIndented = true }));
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, _path, overwrite: true);
        // The new name has to be on the drive as well, not only the content.
        using var renamed = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        renamed.Flush(flushToDisk: true);
    }
}
