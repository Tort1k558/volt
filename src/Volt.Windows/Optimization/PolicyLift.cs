using System.Text.Json;
using Microsoft.Win32;

namespace Volt.Windows.Optimization;

/// <summary>
/// Windows keeps changes of the registry in memory and writes them down later, when it suits. Volt's own notes are on the
/// drive at once. So before a note is thrown away, the change it was for has to be forced out as well: otherwise a power cut
/// leaves the changed setting and nobody who remembers the old one.
/// </summary>
internal static class RegistryDisk
{
    public static void Flush()
    {
        foreach (var (hive, path) in new[] { (Registry.CurrentUser, "Software"), (Registry.LocalMachine, "SOFTWARE"), (Registry.LocalMachine, "SYSTEM") })
            try { using var key = hive.OpenSubKey(path); key?.Flush(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { /* Windows writes it a little later */ }
    }
}

/// <summary>
/// Lifts a block of Windows Update for the time of a search or an installation. The state before is on the drive first:
/// installing a driver is a likely moment for a crash, and the block of the user must not be gone for good afterwards.
/// </summary>
internal sealed class PolicyLift(RegistryKey root, string policy, string? file)
{
    private const string Server = "UseWUServer", Internet = "DoNotConnectToWindowsUpdateInternetLocations";
    private string Au => policy + @"\AU";

    internal sealed record Saved(int? UseWuServer, int? DoNotConnect, bool AuExisted);

    /// <summary>Null when a value is of an unexpected kind; then nothing may be changed, because it could not be put back.</summary>
    public Saved? Capture()
    {
        using var wu = root.OpenSubKey(policy);
        using var au = root.OpenSubKey(Au);
        object? server = au?.GetValue(Server), internet = wu?.GetValue(Internet);
        return server is null or int && internet is null or int ? new(server as int?, internet as int?, au is not null) : null;
    }

    public bool Lift()
    {
        if (Capture() is not { } saved) return false;
        if (file is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var s = new FileStream(file, FileMode.Create, FileAccess.Write);
            s.Write(JsonSerializer.SerializeToUtf8Bytes(saved));
            s.Flush(flushToDisk: true);
        }
        using (var au = root.CreateSubKey(Au, writable: true)) au.SetValue(Server, 0, RegistryValueKind.DWord);
        using (var wu = root.CreateSubKey(policy, writable: true)) wu.SetValue(Internet, 0, RegistryValueKind.DWord);
        _lifted = saved;
        return true;
    }
    private Saved? _lifted;

    /// <summary>A lift that was never ended, because the PC or Volt went down.</summary>
    public bool Pending => file is not null && File.Exists(file);

    /// <summary>Puts the block back, of this run or of one that was cut off. False when there is nothing to put back.</summary>
    public bool Restore()
    {
        var saved = _lifted ?? Read();
        if (saved is null) return false;
        using (var au = root.CreateSubKey(Au, writable: true)) Put(au, Server, saved.UseWuServer);
        using (var wu = root.CreateSubKey(policy, writable: true)) Put(wu, Internet, saved.DoNotConnect);
        if (!saved.AuExisted) RemoveIfEmpty();
        _lifted = null;
        RegistryDisk.Flush();
        if (file is not null) File.Delete(file);
        return true;
    }

    private Saved? Read()
    {
        if (!Pending) return null;
        try { return JsonSerializer.Deserialize<Saved>(File.ReadAllText(file!)); }
        catch (JsonException) { File.Delete(file!); return null; } // cut off while it was written: nothing had been lifted yet
    }

    private void RemoveIfEmpty()
    {
        using (var au = root.OpenSubKey(Au)) if (au is null || au.ValueCount > 0 || au.SubKeyCount > 0) return;
        root.DeleteSubKey(Au, throwOnMissingSubKey: false);
    }

    private static void Put(RegistryKey key, string name, int? value)
    {
        if (value is { } v) key.SetValue(name, v, RegistryValueKind.DWord);
        else key.DeleteValue(name, throwOnMissingValue: false);
    }
}
