using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;

namespace Volt.Windows.Optimization;

/// <summary>Windows blocks Defender changes while Tamper Protection is on; only the user can switch it off.</summary>
public sealed class TamperProtectionException() : InvalidOperationException("Tamper Protection is on.");

/// <summary>
/// Microsoft Defender Antivirus: real-time, behaviour, on-access and cloud protection switched off through the
/// documented group-policy values, plus the live preference. Reversible: the previous policy values are restored.
/// Windows refuses this while Tamper Protection is on, so that is checked first.
/// </summary>
public sealed class DefenderTweak : Tweak
{
    private const string Policy = @"SOFTWARE\Policies\Microsoft\Windows Defender";
    private readonly RegistryTweak _policies = new()
    {
        Id = "defender.policies", Category = "security",
        Values =
        [
            new(RegistryHive.LocalMachine, $@"{Policy}\Real-Time Protection", "DisableRealtimeMonitoring", 1),
            new(RegistryHive.LocalMachine, $@"{Policy}\Real-Time Protection", "DisableBehaviorMonitoring", 1),
            new(RegistryHive.LocalMachine, $@"{Policy}\Real-Time Protection", "DisableOnAccessProtection", 1),
            new(RegistryHive.LocalMachine, $@"{Policy}\Real-Time Protection", "DisableIOAVProtection", 1),
            new(RegistryHive.LocalMachine, $@"{Policy}\Spynet", "SpynetReporting", 0),
            new(RegistryHive.LocalMachine, $@"{Policy}\Spynet", "SubmitSamplesConsent", 2),
        ],
    };

    /// <summary>Tamper Protection from Defender's own feature key: 5 = on, 4 = off (missing = unknown, treated as off).</summary>
    public static bool TamperProtected()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Defender\Features");
        return key?.GetValue("TamperProtection") is int v && (v & 1) == 1;
    }

    /// <summary>The Defender service is missing or not running (removed, disabled, or another antivirus replaced it).</summary>
    public static bool ServiceInactive()
    {
        using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WinDefend");
        if (service is null || service.GetValue("Start") is 4) return true;
        var engines = System.Diagnostics.Process.GetProcessesByName("MsMpEng");
        foreach (var p in engines) p.Dispose();
        return engines.Length == 0;
    }

    public override TweakState Read() => ServiceInactive() || _policies.Read() == TweakState.Applied ? TweakState.Applied : TweakState.NotApplied;

    // The state says enough; Tamper Protection is explained when applying.

    /// <param name="WasOff">Somebody else had switched the real-time protection off already.</param>
    internal sealed record Before(string Policies, bool WasOff);

    /// <summary>Versions up to 1.0.0-beta.19 kept only the policies.</summary>
    internal static Before Understand(string backup) => backup.TrimStart().StartsWith('{') ? JsonSerializer.Deserialize<Before>(backup)! : new(backup, false);

    private static bool RealtimeOff()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Defender\Real-Time Protection");
        return key?.GetValue("DisableRealtimeMonitoring") is int and not 0;
    }

    public override string Capture() => JsonSerializer.Serialize(new Before(_policies.Capture(), RealtimeOff()));

    public override void Apply()
    {
        if (TamperProtected()) throw new TamperProtectionException();
        _policies.Apply();
        // The live switch acts at once; the policies keep it off after a restart.
        Shell.Run("powershell.exe", "-NoProfile -NonInteractive -Command \"Set-MpPreference -DisableRealtimeMonitoring $true\"", throwOnError: false);
    }

    public override void Restore(string backup)
    {
        var before = Understand(backup);
        _policies.Restore(before.Policies);
        if (!before.WasOff && !ServiceInactive())
            Shell.Run("powershell.exe", "-NoProfile -NonInteractive -Command \"Set-MpPreference -DisableRealtimeMonitoring $false\"", throwOnError: false);
    }
}

/// <summary>
/// Pauses Windows Update for the longest period Windows allows (35 days), the same way Settings → Windows Update →
/// Pause does. It ends by itself; Restore resumes updates at once.
/// </summary>
public sealed class UpdatePauseTweak : Tweak
{
    private const string Key = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";
    private static readonly string[] Names = ["PauseUpdatesStartTime", "PauseUpdatesExpiryTime", "PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime"];
    public const int Days = 35;

    public static DateTime? PausedUntil()
    {
        using var key = Registry.LocalMachine.OpenSubKey(Key);
        return key?.GetValue("PauseUpdatesExpiryTime") is string s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    }

    public override TweakState Read() => PausedUntil() is { } d && d > DateTime.UtcNow ? TweakState.Applied : TweakState.NotApplied;
    public override string? CurrentText() => PausedUntil() is { } d && d > DateTime.UtcNow ? d.ToLocalTime().ToString("d", CultureInfo.CurrentCulture) : null;

    public override string Capture()
    {
        using var key = Registry.LocalMachine.OpenSubKey(Key);
        return JsonSerializer.Serialize(Names.ToDictionary(n => n, n => key?.GetValue(n) as string));
    }

    public override void Apply()
    {
        var now = DateTime.UtcNow;
        string start = now.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture), end = now.AddDays(Days).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        using var key = Registry.LocalMachine.CreateSubKey(Key, writable: true);
        foreach (string n in Names) key.SetValue(n, n.Contains("Start") ? start : end, RegistryValueKind.String);
    }

    public override void Restore(string backup)
    {
        var saved = JsonSerializer.Deserialize<Dictionary<string, string?>>(backup) ?? [];
        using var key = Registry.LocalMachine.CreateSubKey(Key, writable: true);
        foreach (string n in Names)
        {
            if (saved.GetValueOrDefault(n) is { } v) key.SetValue(n, v, RegistryValueKind.String);
            else key.DeleteValue(n, throwOnMissingValue: false);
        }
    }
}

/// <summary>What Windows actually runs (Win32_DeviceGuard): VBS status and the security services in use.</summary>
public static class DeviceGuardState
{
    /// <summary>
    /// Whether Windows has been restarted after the key was last written. Before that a changed setting has had no chance yet;
    /// afterwards a protection that still runs is locked by the firmware or demanded by something else.
    /// </summary>
    internal static bool RestartedSince(string path)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return key is not null && LastWrite(key) is { } written && written < DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
    }

    internal static DateTime? LastWrite(RegistryKey key) =>
        RegQueryInfoKey(key.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out long time) == 0 ? DateTime.FromFileTimeUtc(time) : null;

    [System.Runtime.InteropServices.DllImport("advapi32.dll", EntryPoint = "RegQueryInfoKeyW")]
    private static extern int RegQueryInfoKey(Microsoft.Win32.SafeHandles.SafeRegistryHandle key, IntPtr type, IntPtr typeLength, IntPtr reserved, IntPtr keys, IntPtr longestKey, IntPtr longestType, IntPtr values, IntPtr longestName, IntPtr longestValue, IntPtr security, out long lastWrite);

    /// <summary>(VbsRunning, HvciRunning); null values when Windows does not say.</summary>
    public static (bool? Vbs, bool? Hvci) Read()
    {
        try
        {
            using var s = new System.Management.ManagementObjectSearcher(@"root\Microsoft\Windows\DeviceGuard", "SELECT VirtualizationBasedSecurityStatus, SecurityServicesRunning FROM Win32_DeviceGuard");
            using var c = s.Get();
            foreach (System.Management.ManagementBaseObject o in c)
            {
                using (o)
                {
                    bool vbs = Convert.ToInt32(o["VirtualizationBasedSecurityStatus"] ?? 0, CultureInfo.InvariantCulture) == 2;
                    bool hvci = o["SecurityServicesRunning"] is int[] running ? running.Contains(2) : o["SecurityServicesRunning"] is uint[] u && u.Contains(2u);
                    return (vbs, hvci);
                }
            }
        }
        catch (Exception) { }
        return (null, null);
    }
}
