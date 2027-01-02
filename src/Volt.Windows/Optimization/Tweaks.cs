using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace Volt.Windows.Optimization;

public enum TweakRisk { Safe = 0, Moderate = 1, Advanced = 2 }
public enum TweakState { NotApplied = 0, Applied = 1, NotApplicable = 2, Unknown = 3 }
public enum TweakEffect { Immediate = 0, SignOut = 1, Restart = 2 }

/// <summary>
/// One reversible system setting. Before applying, <see cref="Capture"/> records the current state; <see cref="Restore"/>
/// puts exactly that state back. Texts come from localisation keys "opt.&lt;id&gt;.title/.desc/.note".
/// </summary>
public abstract class Tweak
{
    public required string Id { get; init; }
    /// <summary>gaming, interface, privacy, power, system, services.</summary>
    public required string Category { get; init; }
    public TweakRisk Risk { get; init; }
    /// <summary>Selected by default as a recommendation.</summary>
    public bool Recommended { get; init; }
    /// <summary>Turned out to change nothing worth having. Shown only to those who have applied it, so that they can undo it.</summary>
    public bool Retired { get; init; }
    public bool NeedsAdmin { get; init; }
    public TweakEffect Effect { get; init; }

    public abstract TweakState Read();
    public abstract string Capture();
    public abstract void Apply();
    public abstract void Restore(string backup);
    /// <summary>What is noted and undone one by one; for most settings that is the setting itself.</summary>
    public virtual IReadOnlyList<Tweak> Parts => [this];
    /// <summary>Optional short description of the current value for the UI, e.g. "Automatic (delayed)".</summary>
    public virtual string? CurrentText() => null;
}

/// <summary>
/// One switch for several settings that serve the same wish. Each part keeps the number and the note it had when it was a switch of its own:
/// what an older Volt has applied is recognised and undone here, and an older one still understands what this one has noted.
/// </summary>
public sealed class GroupTweak(IReadOnlyList<Tweak> parts) : Tweak
{
    public override IReadOnlyList<Tweak> Parts => parts;
    private List<TweakState> States() => [.. parts.Select(p => p.Read()).Where(s => s != TweakState.NotApplicable)];

    public override TweakState Read() => States() is not { Count: > 0 } s ? TweakState.NotApplicable : s.Contains(TweakState.NotApplied) ? TweakState.NotApplied : s.Contains(TweakState.Unknown) ? TweakState.Unknown : TweakState.Applied;

    /// <summary>"half:&lt;id&gt;" of the part that is in place while another one is not.</summary>
    public override string? CurrentText() => Read() == TweakState.NotApplied && parts.FirstOrDefault(p => p.Read() == TweakState.Applied) is { } done ? "half:" + done.Id : null;

    public override string Capture() => JsonSerializer.Serialize(parts.Select(p => p.Read() == TweakState.NotApplicable ? null : p.Capture()));
    public override void Apply() { foreach (var p in parts.Where(p => p.Read() == TweakState.NotApplied)) p.Apply(); }
    public override void Restore(string backup)
    {
        var saved = JsonSerializer.Deserialize<string?[]>(backup) ?? [];
        for (int i = Math.Min(saved.Length, parts.Count) - 1; i >= 0; i--) if (saved[i] is { } s) parts[i].Restore(s);
    }
}

/// <summary>Applies and undoes a setting together with its notes.</summary>
public static class TweakNotes
{
    public static bool Noted(Tweak t, OptimizationJournal journal) => t.Parts.Any(p => journal.Find(p.Id) is not null);

    /// <summary>Only what is not in place yet, so that a part that was there without Volt gets no note and stays when this is undone.</summary>
    public static void Apply(Tweak t, OptimizationJournal journal)
    {
        foreach (var p in t.Parts)
        {
            if (t.Parts.Count > 1 && p.Read() != TweakState.NotApplied) continue;
            bool first = journal.Find(p.Id) is null;
            journal.Record(p.Id, p.Capture());
            try { p.Apply(); }
            catch (TamperProtectionException) { if (first) journal.Remove(p.Id); throw; } // nothing was changed now, but an earlier note is still the way back
        }
    }

    /// <summary>A part that cannot be undone keeps its note and does not stop the others.</summary>
    public static void Undo(Tweak t, OptimizationJournal journal)
    {
        Exception? failed = null;
        foreach (var p in t.Parts.Reverse())
        {
            if (journal.Find(p.Id) is not { } entry) continue;
            try { p.Restore(entry.Backup); journal.Remove(p.Id); }
            catch (Exception ex) { failed ??= ex; }
        }
        if (failed is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
    }
}

/// <summary>Sets registry values; the backup stores each previous value or its absence.</summary>
public sealed class RegistryTweak : Tweak
{
    public sealed record Value(RegistryHive Hive, string Path, string Name, object Data, RegistryValueKind Kind = RegistryValueKind.DWord);

    /// <param name="NewKey">Topmost key that did not exist before; it goes again if nothing else has moved in.</param>
    private sealed record Saved(RegistryHive Hive, string Path, string Name, bool Existed, RegistryValueKind Kind, string? Data, string? NewKey = null);

    public required IReadOnlyList<Value> Values { get; init; }
    /// <summary>Applied after writing (for example SystemParametersInfo or a settings broadcast).</summary>
    public Action? AfterChange { get; init; }
    /// <summary>When set, the tweak is shown only if this returns true.</summary>
    public Func<bool>? Applicable { get; init; }
    /// <summary>When it returns true, the desired effect is already in place whatever the registry says.</summary>
    public Func<bool>? AlreadyInEffect { get; init; }
    /// <summary>When it returns true, the values are set and Windows does not follow them.</summary>
    public Func<bool>? Refused { get; init; }

    internal static RegistryKey Root(RegistryHive hive) => RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);

    /// <summary>The topmost part of the path that does not exist, or null when all of it does.</summary>
    internal static string? FirstMissing(RegistryHive hive, string path)
    {
        using var root = Root(hive);
        for (int end = path.IndexOf('\\'); ; end = path.IndexOf('\\', end + 1))
        {
            string part = end < 0 ? path : path[..end];
            using (var key = root.OpenSubKey(part)) if (key is null) return part;
            if (end < 0) return null;
        }
    }

    /// <summary>Removes the key and its parents up to <paramref name="top"/> as far as they are empty.</summary>
    internal static void RemoveNewKeys(RegistryHive hive, string path, string? top)
    {
        if (top is null) return;
        using var root = Root(hive);
        for (string p = path; p.Length >= top.Length; p = p[..Math.Max(0, p.LastIndexOf('\\'))])
        {
            using (var key = root.OpenSubKey(p)) if (key is null || key.ValueCount > 0 || key.SubKeyCount > 0) { if (key is null) continue; return; }
            root.DeleteSubKey(p, throwOnMissingSubKey: false);
        }
    }

    public override TweakState Read()
    {
        if (Applicable is not null && !Applicable()) return TweakState.NotApplicable;
        if (AlreadyInEffect?.Invoke() == true) return TweakState.Applied;
        foreach (var v in Values)
        {
            using var key = Root(v.Hive).OpenSubKey(v.Path);
            var current = key?.GetValue(v.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (!Same(current, v.Data)) return TweakState.NotApplied;
        }
        return Refused?.Invoke() == true ? TweakState.NotApplied : TweakState.Applied;
    }

    internal static bool Same(object? current, object desired) => current switch
    {
        null => false,
        int i when desired is int d => i == d,
        int i when desired is uint u => unchecked((uint)i) == u,
        string s => string.Equals(s, Convert.ToString(desired, CultureInfo.InvariantCulture), StringComparison.Ordinal),
        _ => Equals(current, desired),
    };

    public override string Capture()
    {
        var saved = new List<Saved>();
        foreach (var v in Values)
        {
            using var key = Root(v.Hive).OpenSubKey(v.Path);
            object? current = key?.GetValue(v.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            var kind = current is null ? v.Kind : key!.GetValueKind(v.Name);
            string? data = current switch
            {
                null => null,
                byte[] b => Convert.ToBase64String(b),
                string[] a => string.Join("\0", a),
                _ => Convert.ToString(current, CultureInfo.InvariantCulture),
            };
            saved.Add(new Saved(v.Hive, v.Path, v.Name, current is not null, kind, data, FirstMissing(v.Hive, v.Path)));
        }
        return JsonSerializer.Serialize(saved);
    }

    public override void Apply()
    {
        foreach (var v in Values)
        {
            using var key = Root(v.Hive).CreateSubKey(v.Path, writable: true);
            key.SetValue(v.Name, v.Kind == RegistryValueKind.DWord && v.Data is uint u ? unchecked((int)u) : v.Data, v.Kind);
        }
        AfterChange?.Invoke();
    }

    public override void Restore(string backup)
    {
        var all = JsonSerializer.Deserialize<List<Saved>>(backup) ?? [];
        foreach (var s in all)
        {
            if (!s.Existed)
            {
                using var present = Root(s.Hive).OpenSubKey(s.Path, writable: true);
                present?.DeleteValue(s.Name, throwOnMissingValue: false);
                continue;
            }
            using var key = Root(s.Hive).CreateSubKey(s.Path, writable: true);
            object data = s.Kind switch
            {
                RegistryValueKind.DWord => unchecked((int)long.Parse(s.Data!, CultureInfo.InvariantCulture)),
                RegistryValueKind.QWord => long.Parse(s.Data!, CultureInfo.InvariantCulture),
                RegistryValueKind.Binary => Convert.FromBase64String(s.Data!),
                RegistryValueKind.MultiString => s.Data!.Split('\0'),
                _ => s.Data!,
            };
            key.SetValue(s.Name, data, s.Kind);
        }
        // Noted by an older version that did not set this value yet: left behind alone it could do harm.
        foreach (var v in Values.Where(v => !all.Any(s => s.Hive == v.Hive && s.Name.Equals(v.Name, StringComparison.OrdinalIgnoreCase) && s.Path.Equals(v.Path, StringComparison.OrdinalIgnoreCase))))
        {
            using var key = Root(v.Hive).OpenSubKey(v.Path, writable: true);
            if (Same(key?.GetValue(v.Name), v.Data)) key!.DeleteValue(v.Name, throwOnMissingValue: false);
        }
        foreach (var s in all) RemoveNewKeys(s.Hive, s.Path, s.NewKey);
        AfterChange?.Invoke();
    }
}

/// <summary>
/// Sets one "key=value;" pair inside HKCU\Software\Microsoft\DirectX\UserGpuPreferences\DirectXUserGlobalSettings,
/// keeping the other pairs that Windows Settings stores there.
/// </summary>
public sealed class DirectXSettingTweak : Tweak
{
    public const string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string ValueName = "DirectXUserGlobalSettings";
    public required string Setting { get; init; }
    public required string Desired { get; init; }
    public string RootPath { get; init; } = KeyPath;

    private string Current()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RootPath);
        return key?.GetValue(ValueName) as string ?? "";
    }

    public static Dictionary<string, string> ParsePairs(string text) =>
        text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last()[1]);

    public static string WithPair(string text, string name, string value)
    {
        var pairs = ParsePairs(text);
        pairs[name] = value;
        return string.Concat(pairs.Select(p => $"{p.Key}={p.Value};"));
    }

    public override TweakState Read() => ParsePairs(Current()).TryGetValue(Setting, out var v) && v == Desired ? TweakState.Applied : TweakState.NotApplied;
    /// <summary>The value, and the topmost key that did not exist before ("" when all of them did).</summary>
    public override string Capture() => JsonSerializer.Serialize(new[] { Current(), RegistryTweak.FirstMissing(RegistryHive.CurrentUser, RootPath) ?? "" });

    public override void Apply()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RootPath, writable: true);
        key.SetValue(ValueName, WithPair(Current(), Setting, Desired), RegistryValueKind.String);
    }

    public override void Restore(string backup)
    {
        var saved = JsonSerializer.Deserialize<string[]>(backup) ?? [];
        string old = saved.FirstOrDefault() ?? "", now = Current();
        if (now != WithPair(old, Setting, Desired))
        {
            // Something else was changed in Windows since: only this setting goes back.
            var pairs = ParsePairs(now);
            if (ParsePairs(old).TryGetValue(Setting, out var before)) pairs[Setting] = before; else pairs.Remove(Setting);
            old = string.Concat(pairs.Select(p => $"{p.Key}={p.Value};"));
        }
        using (var key = Registry.CurrentUser.CreateSubKey(RootPath, writable: true))
            if (old.Length == 0) key.DeleteValue(ValueName, throwOnMissingValue: false);
            else key.SetValue(ValueName, old, RegistryValueKind.String);
        // Backups of older versions do not know about the key; then it stays, empty and harmless.
        if (saved.Length > 1 && saved[1].Length > 0) RegistryTweak.RemoveNewKeys(RegistryHive.CurrentUser, RootPath, saved[1]);
    }
}

/// <summary>Changes the start type of a Windows service (the change takes effect at the next start; a disabled service is also stopped).</summary>
public sealed class ServiceTweak : Tweak
{
    /// <summary>2 = automatic, 3 = manual, 4 = disabled (registry "Start" values).</summary>
    public required string Service { get; init; }
    public required int DesiredStart { get; init; }
    public Func<bool>? Applicable { get; init; }

    private sealed record Saved(int Start, int Delayed, bool Running = false);

    /// <summary>Tests use a pretended service.</summary>
    internal Func<(int Start, int Delayed, bool Running)?>? Source { get; init; }
    /// <summary>
    /// sc.exe knows "delayed" for automatic services only and drops the mark of a manual one. It has no effect there, but
    /// Windows ships some services that way, and undoing means exactly as before.
    /// </summary>
    internal Action<string> MarkDelayed { get; init; } = service =>
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{service}", writable: true);
        key?.SetValue("DelayedAutostart", 1, RegistryValueKind.DWord);
    };
    internal Action<string, bool> Sc { get; init; } = (args, mustWork) => Shell.Run("sc.exe", args, mustWork);

    private bool Running() => Source is not null ? Source()?.Running == true : State() == "Running";

    /// <summary>As Windows calls it: "Running", "Stopped", "Stop Pending"; "" when it cannot be asked.</summary>
    private string State()
    {
        try
        {
            using var search = new System.Management.ManagementObjectSearcher(@"\\.\root\cimv2", $"SELECT State FROM Win32_Service WHERE Name='{Service}'");
            using var found = search.Get();
            return found.Cast<System.Management.ManagementBaseObject>().Select(o => o["State"] as string).FirstOrDefault() ?? "";
        }
        catch (Exception) { return ""; }
    }

    /// <summary>
    /// sc.exe returns while the service is still stopping or starting. Undone right away, the start met a service that was still
    /// stopping, Windows refused it, and the service stayed off until the next restart although Volt had said that all is as before.
    /// </summary>
    private bool Reaches(string state)
    {
        if (Source is not null) return true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (State() is var now && now != state)
        {
            if (now.Length == 0 || clock.Elapsed > TimeSpan.FromSeconds(15)) return false;
            Thread.Sleep(100);
        }
        return true;
    }

    private (int Start, int Delayed)? ReadStart()
    {
        if (Source is not null) return Source() is { } fake ? (fake.Start, fake.Delayed) : null;
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{Service}");
        if (key?.GetValue("Start") is not int start) return null;
        return (start, key.GetValue("DelayedAutostart") is int d ? d : 0);
    }

    public override TweakState Read()
    {
        if (Applicable is not null && !Applicable()) return TweakState.NotApplicable;
        var s = ReadStart();
        if (s is null) return TweakState.NotApplicable;
        // A service that is already "more off" than requested counts as applied.
        return s.Value.Start >= DesiredStart ? TweakState.Applied : TweakState.NotApplied;
    }

    public override string? CurrentText() => ReadStart() is { } s ? StartName(s.Start, s.Delayed) : null;

    public static string StartName(int start, int delayed) => start switch
    {
        0 => "boot", 1 => "system", 2 => delayed == 1 ? "auto-delayed" : "auto", 3 => "manual", 4 => "disabled", _ => "?",
    };

    public override string Capture()
    {
        var s = ReadStart() ?? throw new InvalidOperationException($"Service {Service} not found");
        return JsonSerializer.Serialize(new Saved(s.Start, s.Delayed, Running()));
    }

    public override void Apply()
    {
        Sc($"config \"{Service}\" start= {ScStart(DesiredStart, 0)}", true);
        if (DesiredStart != 4 || !Running()) return;
        Sc($"stop \"{Service}\"", false);
        Reaches("Stopped");
    }

    public override void Restore(string backup)
    {
        var s = JsonSerializer.Deserialize<Saved>(backup)!;
        Sc($"config \"{Service}\" start= {ScStart(s.Start, s.Delayed)}", true);
        if (s.Delayed == 1 && s.Start != 2) MarkDelayed(Service);
        // It was stopped by Volt, so Volt starts it again.
        if (DesiredStart != 4 || !s.Running || s.Start == 4) return;
        if (Source is null && State() == "Stop Pending") Reaches("Stopped");
        Sc($"start \"{Service}\"", false);
        Reaches("Running");
    }

    private static string ScStart(int start, int delayed) => start switch
    {
        2 => delayed == 1 ? "delayed-auto" : "auto", 3 => "demand", 4 => "disabled", 1 => "system", 0 => "boot", _ => "demand",
    };
}

/// <summary>Activates the High performance plan (creating it from the built-in template if hidden).</summary>
public sealed class PowerPlanTweak : Tweak
{
    public const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

    public static (string Guid, string Name) Active()
    {
        // The power API gives the exact name (powercfg output loses characters such as ™ in the console code page).
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr ptr) == 0)
            {
                var guid = Marshal.PtrToStructure<Guid>(ptr);
                LocalFree(ptr);
                uint size = 0;
                PowerReadFriendlyName(IntPtr.Zero, ref guid, IntPtr.Zero, IntPtr.Zero, null, ref size);
                var buffer = new byte[size];
                if (size > 0 && PowerReadFriendlyName(IntPtr.Zero, ref guid, IntPtr.Zero, IntPtr.Zero, buffer, ref size) == 0)
                    return (guid.ToString(), System.Text.Encoding.Unicode.GetString(buffer).TrimEnd('\0'));
                return (guid.ToString(), "");
            }
        }
        catch (Exception) { /* fall back to powercfg */ }
        return Parse(Shell.Run("powercfg.exe", "/getactivescheme")).FirstOrDefault();
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr subgroup, IntPtr setting, byte[]? buffer, ref uint size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    internal static List<(string Guid, string Name)> Parse(string output)
    {
        var list = new List<(string, string)>();
        foreach (var line in output.Split('\n'))
        {
            var m = System.Text.RegularExpressions.Regex.Match(line, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s+\((.+?)\)");
            if (m.Success) list.Add((m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value.Trim()));
        }
        return list;
    }

    public override TweakState Read()
    {
        var (guid, name) = Active();
        if (guid.Length == 0) return TweakState.Unknown;
        bool high = IsHigh(guid, name);
        return high ? TweakState.Applied : TweakState.NotApplied;
    }

    private static bool IsHigh(string guid, string name) => guid is HighPerformance or "e9a42b02-d5df-448d-aa00-03f14749eb61"
        || new[] { "High Performance", "Ultimate", "Высокая производительность", "Максимальная производительность" }.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>Tests use a pretended powercfg.</summary>
    internal Func<string, bool, string> PowerCfg { get; init; } = (args, mustWork) => Shell.Run("powercfg.exe", args, mustWork);
    internal Func<string> ActiveGuid { get; init; } = () => Active().Guid ?? "";

    public override string? CurrentText() => Active().Name;
    /// <summary>The active plan, and "new" when there is no high performance plan yet and Volt has to create it.</summary>
    public override string Capture() => JsonSerializer.Serialize(new[] { ActiveGuid(), Parse(PowerCfg("/list", true)).Any(p => IsHigh(p.Guid, p.Name)) ? "" : "new" });

    public override void Apply()
    {
        var plans = Parse(PowerCfg("/list", true));
        string? target = plans.Any(p => p.Guid == HighPerformance) ? HighPerformance : plans.Where(p => IsHigh(p.Guid, p.Name)).Select(p => p.Guid).FirstOrDefault();
        if (target is null)
        {
            // Under its original number, so that it is found again instead of being copied anew every time.
            PowerCfg($"-duplicatescheme {HighPerformance} {HighPerformance}", true);
            target = HighPerformance;
        }
        PowerCfg($"/setactive {target}", true);
    }

    public override void Restore(string backup)
    {
        var saved = JsonSerializer.Deserialize<string[]>(backup) ?? [];
        if (saved.Length == 0 || saved[0].Length == 0) return;
        PowerCfg($"/setactive {saved[0]}", true);
        if (saved.Length > 1 && saved[1] == "new" && saved[0] != HighPerformance) PowerCfg($"/delete {HighPerformance}", false);
    }
}

/// <summary>Turns hibernation off, which deletes hiberfil.sys (often 40 % of RAM on the system drive) and disables Fast Startup.</summary>
public sealed class HibernationTweak : Tweak
{
    public static bool Enabled()
    {
        // HibernateEnabled is written only after powercfg /hibernate; until then HibernateEnabledDefault applies.
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
        object? value = key?.GetValue("HibernateEnabled") ?? key?.GetValue("HibernateEnabledDefault");
        return value is int v ? v != 0 && (Supported() || HiberfilBytes() > 0) : HiberfilBytes() > 0;
    }

    /// <summary>
    /// Some PCs and all virtual ones cannot hibernate at all, although the registry says "on". There is nothing to gain there, and
    /// Windows would refuse to turn it on again. Unknown counts as yes.
    /// </summary>
    public static bool Supported()
    {
        const int s4 = 6;
        var able = new byte[128];
        return !GetPwrCapabilities(able) || able[s4] != 0;
    }

    [DllImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool GetPwrCapabilities([Out] byte[] capabilities);

    public static long HiberfilBytes()
    {
        try
        {
            string root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var file = new DirectoryInfo(root).EnumerateFiles("hiberfil.sys", new EnumerationOptions { AttributesToSkip = 0 }).FirstOrDefault();
            return file?.Length ?? 0;
        }
        catch (Exception) { return 0; }
    }

    public override TweakState Read() => Enabled() ? TweakState.NotApplied : Supported() ? TweakState.Applied : TweakState.NotApplicable;
    public override string? CurrentText() => Enabled() ? "hiberfil.sys " + Volt.Core.Localization.ValueFormatter.Bytes(HiberfilBytes(), System.Globalization.CultureInfo.CurrentCulture) : null;
    public override string Capture() => JsonSerializer.Serialize(new[] { Enabled() });
    public override void Apply() => Shell.Run("powercfg.exe", "/hibernate off");

    public override void Restore(string backup)
    {
        if (JsonSerializer.Deserialize<bool[]>(backup)?.FirstOrDefault() == true) Shell.Run("powercfg.exe", "/hibernate on");
    }
}

public static class Shell
{
    /// <summary>Runs a system tool without a window and returns its output; throws on a non-zero exit code.</summary>
    public static string Run(string exe, string args, bool throwOnError = true, int timeoutMs = 60_000)
    {
        var info = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = OfWindows, StandardErrorEncoding = OfWindows,
        };
        using var p = Process.Start(info)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch (Exception) { } throw new TimeoutException($"{exe} {args}"); }
        string output = stdout.Result + stderr.Result;
        if (throwOnError && p.ExitCode != 0) throw new InvalidOperationException($"{exe} {args}: exit {p.ExitCode}. {output.Trim()}");
        return output;
    }

    static Shell() => System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

    /// <summary>The character set in which the programs of Windows write. It belongs to Windows; the present culture is the language of Volt.</summary>
    private static System.Text.Encoding OfWindows => System.Text.Encoding.GetEncoding((int)GetOEMCP());
    [DllImport("kernel32.dll")] private static extern uint GetOEMCP();
}

internal static class NativeSettings
{
    private const uint SPI_SETMOUSE = 0x0004, SPI_SETANIMATION = 0x0049, SPI_SETMENUSHOWDELAY = 0x006B;
    private const uint SPIF_UPDATEINIFILE = 1, SPIF_SENDCHANGE = 2;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, int[] vparam, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, IntPtr vparam, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct ANIMATIONINFO { public uint cbSize; public int iMinAnimate; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref ANIMATIONINFO info, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    /// <summary>Applies the mouse values from the registry immediately (threshold1, threshold2, speed).</summary>
    public static void ReloadMouse()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse");
        int P(string n) => int.TryParse(key?.GetValue(n) as string, out int v) ? v : 0;
        SystemParametersInfo(SPI_SETMOUSE, 0, [P("MouseThreshold1"), P("MouseThreshold2"), P("MouseSpeed")], SPIF_SENDCHANGE);
    }

    public static void ReloadAnimation()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop\WindowMetrics");
        var info = new ANIMATIONINFO { cbSize = (uint)Marshal.SizeOf<ANIMATIONINFO>(), iMinAnimate = key?.GetValue("MinAnimate") as string == "0" ? 0 : 1 };
        SystemParametersInfo(SPI_SETANIMATION, info.cbSize, ref info, SPIF_SENDCHANGE);
    }

    public static void ReloadMenuDelay()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        uint delay = uint.TryParse(key?.GetValue("MenuShowDelay") as string, out uint v) ? v : 400;
        SystemParametersInfo(SPI_SETMENUSHOWDELAY, delay, IntPtr.Zero, SPIF_SENDCHANGE);
    }

    /// <summary>Tells running programs (Explorer, Settings) that settings changed.</summary>
    public static void Broadcast() => SendMessageTimeout((IntPtr)0xFFFF, 0x001A, IntPtr.Zero, "ImmersiveColorSet", 2, 1000, out _);
}
