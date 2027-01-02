using System.Globalization;
using System.Management;
using System.Text.Json;

namespace Volt.Windows.Optimization;

public sealed record PageFileEntry(string Path, int InitialMB, int MaximumMB)
{
    /// <summary>0/0 in Win32_PageFileSetting means "system managed size" for this drive.</summary>
    public bool SystemManaged => InitialMB == 0 && MaximumMB == 0;
}

public sealed record PageFileUsage(string Path, int AllocatedMB, int CurrentMB, int PeakMB);

/// <param name="unchanged">Everything is as it was before; otherwise somebody has to look before the next start.</param>
public sealed class PageFileRefusedException(bool unchanged, Exception why) : Exception(why.Message.Trim(), why)
{
    public bool Unchanged { get; } = unchanged;
}

public sealed class PageFileState
{
    public bool AutomaticAllDrives { get; set; }
    public List<PageFileEntry> Settings { get; set; } = [];
    public List<PageFileUsage> Usage { get; set; } = [];
    public long RamMB { get; set; }
    public bool Disabled => !AutomaticAllDrives && Settings.Count == 0;
}

/// <summary>Reads and changes the page file configuration through WMI (administrator, takes effect after a restart).</summary>
public static class PageFile
{
    private static ManagementScope Scope()
    {
        var scope = new ManagementScope(@"\\.\root\cimv2", new ConnectionOptions { EnablePrivileges = true, Impersonation = ImpersonationLevel.Impersonate });
        scope.Connect();
        return scope;
    }

    public static PageFileState Read()
    {
        var state = new PageFileState();
        var scope = Scope();
        using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT AutomaticManagedPagefile, TotalPhysicalMemory FROM Win32_ComputerSystem")))
        using (var c = s.Get())
            foreach (ManagementObject o in c) using (o)
            {
                state.AutomaticAllDrives = o["AutomaticManagedPagefile"] is true;
                state.RamMB = (long)(Convert.ToUInt64(o["TotalPhysicalMemory"], CultureInfo.InvariantCulture) >> 20);
            }
        using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Name, InitialSize, MaximumSize FROM Win32_PageFileSetting")))
        using (var c = s.Get())
            foreach (ManagementObject o in c) using (o)
                state.Settings.Add(new PageFileEntry(o["Name"]?.ToString() ?? "", Convert.ToInt32(o["InitialSize"] ?? 0, CultureInfo.InvariantCulture), Convert.ToInt32(o["MaximumSize"] ?? 0, CultureInfo.InvariantCulture)));
        using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Name, AllocatedBaseSize, CurrentUsage, PeakUsage FROM Win32_PageFileUsage")))
        using (var c = s.Get())
            foreach (ManagementObject o in c) using (o)
                state.Usage.Add(new PageFileUsage(o["Name"]?.ToString() ?? "", Convert.ToInt32(o["AllocatedBaseSize"] ?? 0, CultureInfo.InvariantCulture),
                    Convert.ToInt32(o["CurrentUsage"] ?? 0, CultureInfo.InvariantCulture), Convert.ToInt32(o["PeakUsage"] ?? 0, CultureInfo.InvariantCulture)));
        return state;
    }

    /// <summary>
    /// Recommended fixed size in MB. Rule (documented in the UI): enough to cover the highest commit charge Volt has seen
    /// with a 25 % margin, but never less than half of RAM (room for an automatic memory dump after a crash)
    /// and between 4 and 32 GB. The maximum is twice the initial size, up to 64 GB.
    /// </summary>
    public static (int InitialMB, int MaximumMB) Recommend(long ramMB, double peakCommitMB)
    {
        double need = double.IsFinite(peakCommitMB) && peakCommitMB > 0 ? peakCommitMB * 1.25 - ramMB : 0;
        double initial = Math.Max(need, ramMB / 2.0);
        int initialMB = (int)Math.Clamp(Math.Ceiling(initial / 1024) * 1024, 4096, 32768);
        int maximumMB = Math.Min(initialMB * 2, 65536);
        return (initialMB, maximumMB);
    }

    /// <summary>
    /// Whether the page file may become smaller: "short" when Windows has run out of memory before, "spare" when it is much
    /// larger than <see cref="Recommend"/> asks for, otherwise "needed".
    /// </summary>
    public static string Advice(long allocatedMB, long ramMB, double mostPromisedMB, int shortages) =>
        shortages >= 2 ? "short" : double.IsFinite(mostPromisedMB) && allocatedMB >= Recommend(ramMB, mostPromisedMB).InitialMB * 1.5 + 2048 ? "spare" : "needed";

    /// <summary>Room that stays free on the drive.</summary>
    public const int KeepFreeMB = 2048;

    /// <summary>
    /// How large a page file can become on a drive. What the present one takes there is free again after the restart. A size that
    /// does not fit is not refused by Windows: it makes no page file or a small one, and programs then have less memory than before.
    /// </summary>
    public static int RoomMB(PageFileState state, string drive, long freeBytes) => (int)Math.Clamp((freeBytes >> 20)
        + state.Usage.Where(u => u.Path.StartsWith(drive[..2], StringComparison.OrdinalIgnoreCase)).Sum(u => (long)u.AllocatedMB) - KeepFreeMB, 0, int.MaxValue);

    public static string Capture() => JsonSerializer.Serialize(Read());

    /// <summary>"System managed by Windows" — Microsoft's default and recommendation.</summary>
    public static void SetAutomatic() => SetAutomaticFlag(true);

    /// <summary>One page file on <paramref name="drive"/> ("C:"); 0/0 = system managed size on that drive. Other page files are removed.</summary>
    public static void SetSingle(string drive, int initialMB, int maximumMB)
    {
        if (initialMB < 0 || maximumMB < initialMB) throw new ArgumentException("Invalid page file size.");
        SetAll([new($"{drive.TrimEnd('\\').ToUpperInvariant()}\\pagefile.sys", initialMB, maximumMB)]);
    }

    /// <summary>
    /// Exactly these page files; an empty list means none. New ones are made before old ones go, and when Windows refuses in the middle the
    /// former ones come back: otherwise the PC could start without any page file.
    /// </summary>
    private static void SetAll(IReadOnlyList<PageFileEntry> wanted)
    {
        var before = Read();
        try { Put(wanted); }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            bool same = false;
            try
            {
                if (before.AutomaticAllDrives) SetAutomaticFlag(true); else Put(before.Settings);
                same = Same(before, Read());
            }
            catch (Exception no) when (no is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { /* the first error says more */ }
            throw new PageFileRefusedException(same, ex);
        }
    }

    internal static bool Same(PageFileState a, PageFileState b) => a.AutomaticAllDrives == b.AutomaticAllDrives
        && (a.AutomaticAllDrives || a.Settings.Select(s => s with { Path = s.Path.ToUpperInvariant() }).ToHashSet().SetEquals(b.Settings.Select(s => s with { Path = s.Path.ToUpperInvariant() })));

    /// <summary>What fits: a maximum beyond the room is refused by Windows as a whole. Null when not even the beginning fits.</summary>
    public static (int InitialMB, int MaximumMB)? Fit(int initialMB, int maximumMB, int roomMB) => initialMB > roomMB ? null : (initialMB, Math.Min(maximumMB, roomMB));

    private static void Put(IReadOnlyList<PageFileEntry> wanted)
    {
        SetAutomaticFlag(false);
        var scope = Scope();
        List<ManagementObject> All()
        {
            using var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM Win32_PageFileSetting"));
            using var c = s.Get();
            return [.. c.Cast<ManagementObject>()];
        }
        bool Is(ManagementObject o, PageFileEntry w) => string.Equals(o["Name"]?.ToString(), w.Path, StringComparison.OrdinalIgnoreCase);
        var present = All();
        try
        {
            // First only the name: where Windows uses a page file at this moment, it refuses a new entry that has sizes already.
            foreach (var w in wanted.Where(w => !present.Exists(o => Is(o, w))))
            {
                using var cls = new ManagementClass(scope, new ManagementPath("Win32_PageFileSetting"), null);
                using var instance = cls.CreateInstance();
                instance["Name"] = w.Path;
                instance.Put(new PutOptions { Type = PutType.CreateOnly });
            }
            present.ForEach(o => o.Dispose());
            present = All();
            foreach (var w in wanted)
            {
                var entry = present.Find(o => Is(o, w)) ?? throw new ManagementException(w.Path);
                (entry["InitialSize"], entry["MaximumSize"]) = ((uint)w.InitialMB, (uint)w.MaximumMB);
                entry.Put();
            }
            foreach (var o in present.Where(o => !wanted.Any(w => Is(o, w)))) o.Delete();
        }
        finally { foreach (var o in present) o.Dispose(); }
    }

    public static void Restore(string backup)
    {
        var state = JsonSerializer.Deserialize<PageFileState>(backup)!;
        // Volt never offers to switch the page file off, but undoing brings back even that choice of the user.
        if (state.AutomaticAllDrives) SetAutomatic(); else SetAll(state.Settings);
    }

    private static void SetAutomaticFlag(bool value)
    {
        var scope = Scope();
        using var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM Win32_ComputerSystem"));
        using var c = s.Get();
        foreach (ManagementObject o in c)
        {
            using (o)
            {
                if (o["AutomaticManagedPagefile"] is bool b && b == value) continue;
                o["AutomaticManagedPagefile"] = value;
                o.Put();
            }
        }
    }
}
