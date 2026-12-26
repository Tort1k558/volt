using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text;

namespace Volt.Windows.Crashes;

public sealed class CrashInfo
{
    public DateTime TimeUtc { get; set; }
    public uint BugCheck { get; set; }
    public ulong[] Parameters { get; set; } = [];
    public string? DumpFile { get; set; }
    /// <summary>Driver that contains the faulting address or appears first on the crashing thread's stack, if any.</summary>
    public string? ProbableDriver { get; set; }
    /// <summary>Other non-Microsoft-core drivers seen on the stack, most relevant first.</summary>
    public List<string> StackDrivers { get; set; } = [];
    /// <summary>"dump" when the minidump was analysed, "event" when only the Windows log was available.</summary>
    public string Source { get; set; } = "event";
    public string Code => $"0x{BugCheck:X8}";
}

/// <summary>
/// Blue screen history from the Windows log (no rights needed) and, as administrator, from minidumps: bug check code,
/// parameters and the driver most likely involved (the module containing the faulting address or the first
/// third-party module on the crashing thread's stack — the same heuristic BlueScreenView uses).
/// </summary>
public static class CrashAnalyzer
{
    public static string MinidumpFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump");

    /// <summary>Kernel components that appear on almost every stack and therefore say little about the cause.</summary>
    private static readonly HashSet<string> CoreModules = new(StringComparer.OrdinalIgnoreCase)
    {
        "ntoskrnl.exe", "hal.dll", "ntkrnlmp.exe", "ntkrnlpa.exe", "ntkrpamp.exe", "Wdf01000.sys", "fltmgr.sys", "ksecdd.sys", "cng.sys",
        "clipsp.sys", "ci.dll", "msrpc.sys", "Ntfs.sys", "werkernel.sys", "tm.sys", "CLFS.SYS", "PSHED.dll", "BOOTVID.dll", "kdcom.dll",
    };

    /// <summary>Drivers that belong to Windows. They are on the stack because others called them, or because their data was damaged.</summary>
    private static readonly HashSet<string> WindowsParts = new(StringComparer.OrdinalIgnoreCase)
    {
        "win32k", "win32kbase", "win32kfull", "win32ksgd", "cdd", "dxgkrnl", "dxgmms1", "dxgmms2", "watchdog", "BasicDisplay", "BasicRender", "monitor",
        "tcpip", "ndis", "netio", "afd", "tdx", "http", "fwpkclnt", "wfplwfs", "nwifi", "vwififlt", "vwifibus", "ndisuio", "ndu", "pacer", "netbt", "msquic", "mrxsmb", "mrxsmb20", "rdbss", "srv2", "srvnet",
        "storport", "stornvme", "storahci", "classpnp", "disk", "partmgr", "volmgr", "volmgrx", "volsnap", "volume", "mountmgr", "spaceport", "fvevol", "rdyboost", "iorate", "crashdmp", "dumpfve", "dump_diskdump", "dump_stornvme", "dump_storahci",
        "fastfat", "exfat", "refs", "npfs", "msfs", "mup", "wof", "wcifs", "cldflt", "bindflt", "luafv", "filecrypt", "fileinfo", "applockerfltr", "storqosflt",
        "acpi", "pci", "intelppm", "amdppm", "processr", "mssmbios", "hdaudbus", "ks", "portcls", "drmk", "usbport", "usbhub", "usbhub3", "usbxhci", "ucx01000", "usbccgp", "usbstor", "hidclass", "hidparse", "hidusb", "mouclass", "kbdclass", "mouhid", "kbdhid", "bthport", "bthusb",
        "wdfldr", "wdfilter", "vhdmp", "vmswitch", "wpprecorder", "mssecflt", "bam", "ahcache", "condrv", "vmbus", "vmbkmcl", "hvservice", "winhvr", "vid", "mcupdate_GenuineIntel", "mcupdate_AuthenticAMD", "pcw", "wmilib", "umbus", "swenum", "compositebus", "vdrvroot", "null", "beep", "tbs", "tpm",
    };

    public static bool IsWindowsPart(string module) => CoreModules.Contains(module) || WindowsParts.Contains(Path.GetFileNameWithoutExtension(module));

    /// <summary>Minidumps mark some codes with 0x10000000 (0x1000007E is 0x7E).</summary>
    public static uint Normalize(uint code) => (code & 0xF0000000) == 0x10000000 ? code & 0x0FFFFFFF : code;

    /// <summary>Time of the oldest entry of the system log.</summary>
    public static DateTime? LogBegins()
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName));
            using var e = reader.ReadEvent();
            return e?.TimeCreated?.ToUniversalTime();
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { return null; }
    }

    public static bool HasDumps()
    {
        try { return Directory.Exists(MinidumpFolder) && Directory.EnumerateFiles(MinidumpFolder, "*.dmp").Any(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static List<CrashInfo> Read(int days = 365)
    {
        var crashes = FromEventLog(days);
        foreach (var dump in Dumps())
        {
            var info = ParseDump(dump);
            if (info is null) continue;
            // Match the event that the same crash wrote (same code, within 10 minutes), otherwise add the dump alone.
            var match = crashes.FirstOrDefault(c => c.BugCheck == info.BugCheck && Math.Abs((c.TimeUtc - info.TimeUtc).TotalMinutes) < 10 && c.DumpFile is null);
            if (match is null) crashes.Add(info);
            else { match.DumpFile = info.DumpFile; match.ProbableDriver = info.ProbableDriver; match.StackDrivers = info.StackDrivers; match.Source = "dump"; match.Parameters = info.Parameters; }
        }
        return crashes.OrderByDescending(c => c.TimeUtc).ToList();
    }

    private static IEnumerable<string> Dumps()
    {
        try { return Directory.Exists(MinidumpFolder) ? Directory.GetFiles(MinidumpFolder, "*.dmp") : []; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return []; }
    }

    /// <summary>True when minidumps exist but cannot be read (they are readable for administrators only).</summary>
    public static bool DumpsNeedAdmin()
    {
        try
        {
            // Listing the folder itself is already denied without administrator rights.
            if (!Directory.Exists(MinidumpFolder)) return false;
            foreach (string f in Directory.GetFiles(MinidumpFolder, "*.dmp")) { using var s = File.OpenRead(f); }
            return false;
        }
        catch (UnauthorizedAccessException) { return true; }
        catch (IOException) { return false; }
    }

    private static List<CrashInfo> FromEventLog(int days)
    {
        var list = new List<CrashInfo>();
        string query = $"*[System[Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and (EventID=1001) and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]";
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query));
            while (reader.ReadEvent() is { } record)
            {
                using (record)
                {
                    string text = record.Properties.Count > 0 ? record.Properties[0].Value?.ToString() ?? "" : "";
                    var info = ParseBugcheckText(text);
                    if (info is null || record.TimeCreated is null) continue;
                    info.TimeUtc = record.TimeCreated.Value.ToUniversalTime();
                    list.Add(info);
                }
            }
        }
        catch (Exception) { /* the log may be unreadable under some policies */ }
        return list;
    }

    /// <summary>Parses "0x0000003b (0x00000000c0000005, 0xfffff80a10372773, 0xffff980bba516ae0, 0x0000000000000000)".</summary>
    internal static CrashInfo? ParseBugcheckText(string text)
    {
        var parts = text.Replace("(", " ").Replace(")", " ").Replace(",", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !TryHex(parts[0], out ulong code)) return null;
        var parameters = parts.Skip(1).Take(4).Select(p => TryHex(p, out ulong v) ? v : 0).ToArray();
        return new CrashInfo { BugCheck = Normalize((uint)code), Parameters = parameters };
    }

    private static bool TryHex(string s, out ulong value) =>
        ulong.TryParse(s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);

    private sealed record Module(ulong Base, ulong End, string Name);

    /// <summary>Some dumps hold whole paths, like "\SystemRoot\system32\ntoskrnl.exe" or "\??\C:\...". Taken as a name, no part of Windows was recognised, and Volt blamed Windows itself.</summary>
    internal static string FileName(string module) => module[(module.LastIndexOfAny(['\\', '/']) + 1)..].TrimEnd('\0');

    /// <summary>Reads a 64-bit kernel minidump (PAGEDU64, triage dump). Returns null if the format is not recognised.</summary>
    public static CrashInfo? ParseDump(string path)
    {
        byte[] b;
        try { b = File.ReadAllBytes(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        return ParseDump(b, path, File.GetLastWriteTimeUtc(path));
    }

    internal static CrashInfo? ParseDump(byte[] b, string name, DateTime timeUtc)
    {
        if (b.Length < 0x2100 || Encoding.ASCII.GetString(b, 0, 8) != "PAGEDU64") return null;
        var info = new CrashInfo
        {
            BugCheck = Normalize(BitConverter.ToUInt32(b, 0x38)),
            Parameters = [BitConverter.ToUInt64(b, 0x40), BitConverter.ToUInt64(b, 0x48), BitConverter.ToUInt64(b, 0x50), BitConverter.ToUInt64(b, 0x58)],
            DumpFile = Path.GetFileName(name),
            TimeUtc = timeUtc,
            Source = "dump",
        };
        const int triage = 0x2000;
        uint U(int offset) => offset + 4 <= b.Length ? BitConverter.ToUInt32(b, offset) : 0;
        uint callStackOffset = U(triage + 40), callStackSize = U(triage + 44), driverListOffset = U(triage + 48), driverCount = U(triage + 52);
        uint stringPool = U(triage + 56);
        if (driverCount == 0 || driverCount > 4096 || driverListOffset == 0 || stringPool <= driverListOffset) return info;
        int entrySize = (int)((stringPool - driverListOffset) / driverCount);
        if (entrySize < 80 || entrySize > 512) return info;

        var modules = new List<Module>();
        for (int i = 0; i < driverCount; i++)
        {
            int e = (int)driverListOffset + i * entrySize;
            if (e + 80 > b.Length) break;
            uint nameOffset = U(e);
            ulong dllBase = BitConverter.ToUInt64(b, e + 8 + 6 * 8);
            uint size = U(e + 8 + 8 * 8);
            if (nameOffset + 4 > b.Length) continue;
            int chars = (int)U((int)nameOffset);
            if (chars <= 0 || chars > 260 || nameOffset + 4 + chars * 2 > b.Length) continue;
            string moduleName = Encoding.Unicode.GetString(b, (int)nameOffset + 4, chars * 2);
            if (dllBase != 0 && size != 0) modules.Add(new Module(dllBase, dllBase + size, FileName(moduleName)));
        }
        // Windows lists its kernel first. Some PCs start one with another name, which is no driver either; drivers do not end in .exe.
        string kernel = modules.Count > 0 && modules[0].Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? modules[0].Name : "";
        bool OfWindows(string module) => module == kernel || IsWindowsPart(module);
        string? Find(ulong address) => modules.FirstOrDefault(m => address >= m.Base && address < m.End)?.Name;

        // 1. A device that did not wake up or go to sleep: the driver that holds the request. The thread that noticed it has
        // nothing to do with it, so its stack names nobody.
        bool power = info.BugCheck == 0x9F;
        if (power) info.ProbableDriver ??= Holder(new Memory(b), info.Parameters) is { } start && Find(start) is { } holder && !OfWindows(holder) ? holder : null;
        // 2. A parameter that is a code address inside a module (for most bug checks the faulting instruction).
        foreach (ulong p in info.Parameters)
        {
            if (info.ProbableDriver is not null || power) break;
            if (p < 0xFFFF800000000000) continue;
            string? m = Find(p);
            if (m is not null && !OfWindows(m)) { info.ProbableDriver = m; break; }
        }
        // 3. Return addresses on the crashing thread's stack.
        if (callStackOffset > 0 && callStackSize > 0 && callStackOffset + callStackSize <= b.Length)
        {
            for (uint o = callStackOffset; o + 8 <= callStackOffset + callStackSize; o += 8)
            {
                ulong v = BitConverter.ToUInt64(b, (int)o);
                if (v < 0xFFFF800000000000) continue;
                string? m = Find(v);
                if (m is null || m == kernel || CoreModules.Contains(m) || info.StackDrivers.Contains(m, StringComparer.OrdinalIgnoreCase)) continue;
                info.StackDrivers.Add(m);
                if (info.StackDrivers.Count >= 8) break;
            }
        }
        // Parts of Windows stay in the list for the curious, but are not named as the culprit.
        if (!power) info.ProbableDriver ??= info.StackDrivers.FirstOrDefault(m => !OfWindows(m));
        return info;
    }

    /// <summary>Pieces of memory Windows has added to the dump, by their address at that time.</summary>
    private sealed class Memory
    {
        private readonly byte[] _dump;
        private readonly List<(ulong Address, uint Offset, uint Size)> _blocks = [];
        public Memory(byte[] dump)
        {
            const int triage = 0x2000;
            _dump = dump;
            uint list = BitConverter.ToUInt32(dump, triage + 120), count = BitConverter.ToUInt32(dump, triage + 124);
            for (uint i = 0; i < count && i < 100_000 && list > 0 && list + (long)(i + 1) * 16 <= dump.Length; i++)
            {
                int at = (int)(list + i * 16);
                _blocks.Add((BitConverter.ToUInt64(dump, at), BitConverter.ToUInt32(dump, at + 8), BitConverter.ToUInt32(dump, at + 12)));
            }
        }
        public ulong? Pointer(ulong address)
        {
            foreach (var (from, offset, size) in _blocks)
                if (address >= from && address + 8 <= from + size && offset + (long)(address - from) + 8 <= _dump.Length) return BitConverter.ToUInt64(_dump, (int)(offset + (address - from)));
            return null;
        }
    }

    /// <summary>Beginning of the driver that holds a power request too long: request → its present place → device → driver.</summary>
    private static ulong? Holder(Memory memory, ulong[] parameters)
    {
        // The first parameter tells what the others mean; 3 = a device has blocked a request for too long, which is the last one.
        if (parameters.Length < 4 || parameters[0] != 3) return null;
        const ulong currentPlace = 0xB8, device = 0x28, driver = 0x08, begins = 0x18;
        ulong? DriverOf(ulong? d) => d is > 0xFFFF800000000000 and { } x && memory.Pointer(x + driver) is { } o ? memory.Pointer(o + begins) : null;
        return (memory.Pointer(parameters[3] + currentPlace) is { } place ? DriverOf(memory.Pointer(place + device)) : null) ?? DriverOf(parameters[1]);
    }

    /// <summary>Common bug check names; the code itself is always shown too.</summary>
    public static string Name(uint code) => code switch
    {
        0x0A => "IRQL_NOT_LESS_OR_EQUAL",
        0x1A => "MEMORY_MANAGEMENT",
        0x1E => "KMODE_EXCEPTION_NOT_HANDLED",
        0x3B => "SYSTEM_SERVICE_EXCEPTION",
        0x4E => "PFN_LIST_CORRUPT",
        0x50 => "PAGE_FAULT_IN_NONPAGED_AREA",
        0x7E => "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED",
        0x7F => "UNEXPECTED_KERNEL_MODE_TRAP",
        0x9F => "DRIVER_POWER_STATE_FAILURE",
        0xA0 => "INTERNAL_POWER_ERROR",
        0x13A => "KERNEL_MODE_HEAP_CORRUPTION",
        0x3D => "INTERRUPT_EXCEPTION_NOT_HANDLED",
        0x7A => "KERNEL_DATA_INPAGE_ERROR",
        0xF4 => "CRITICAL_OBJECT_TERMINATION",
        0x109 => "CRITICAL_STRUCTURE_CORRUPTION",
        0x12B => "FAULTY_HARDWARE_CORRUPTED_PAGE",
        0x1A8 => "BUGCODE_ID_DRIVER",
        0xC2 => "BAD_POOL_CALLER",
        0xC5 => "DRIVER_CORRUPTED_EXPOOL",
        0xD1 => "DRIVER_IRQL_NOT_LESS_OR_EQUAL",
        0xEF => "CRITICAL_PROCESS_DIED",
        0x101 => "CLOCK_WATCHDOG_TIMEOUT",
        0x116 => "VIDEO_TDR_FAILURE",
        0x117 => "VIDEO_TDR_TIMEOUT_DETECTED",
        0x119 => "VIDEO_SCHEDULER_INTERNAL_ERROR",
        0x124 => "WHEA_UNCORRECTABLE_ERROR",
        0x133 => "DPC_WATCHDOG_VIOLATION",
        0x139 => "KERNEL_SECURITY_CHECK_FAILURE",
        0x154 => "UNEXPECTED_STORE_EXCEPTION",
        0x18B => "SECURE_KERNEL_ERROR",
        0x1E0 or 0x1E1 => "ILLEGAL_IOMMU_PAGE_FAULT",
        _ => "",
    };

    /// <summary>
    /// A program asked a monitor for its brightness or abilities (DDC/CI), and the answer overran a buffer inside Windows. Reported
    /// for PowerToys Power Display, Seelen UI and a mod of Windhawk, always like this: 0x139 with 2 (stack cookie) and win32kfull
    /// at the top of the stack. No driver and no memory is at fault.
    /// </summary>
    public static bool FromMonitorQuery(CrashInfo c) => c.BugCheck == 0x139 && c.Parameters is [2, ..] && c.ProbableDriver is null
        && "win32kfull.sys".Equals(c.StackDrivers.FirstOrDefault(), StringComparison.OrdinalIgnoreCase);

    public static string? HintKey(CrashInfo c) => FromMonitorQuery(c) ? "crash.hint.monitor" : HintKey(c.BugCheck);

    /// <summary>Localisation key with a short, honest hint for a bug check, or null.</summary>
    public static string? HintKey(uint code) => code switch
    {
        0x1A or 0x4E or 0x50 or 0xC5 or 0x139 => "crash.hint.memory",
        0x124 => "crash.hint.whea",
        0x116 or 0x117 or 0x119 => "crash.hint.gpu",
        0x9F or 0xA0 => "crash.hint.power",
        0x13A or 0x109 or 0x12B => "crash.hint.memory",
        0x7A or 0xF4 => "crash.hint.storage",
        0x133 or 0x101 => "crash.hint.dpc",
        0x0A or 0xD1 or 0x3B or 0x7E or 0x1E => "crash.hint.driver",
        0xEF or 0x154 => "crash.hint.storage",
        _ => null,
    };
}

/// <summary>A program crash from the Application log (event 1000): program, faulting module and exception code.</summary>
/// <param name="Owner">For programs that only run others (dotnet, python, java): the folder of the one they ran, or "".</param>
public sealed record AppCrash(DateTime TimeUtc, string App, string Module, string Exception, string Owner = "");

/// <summary>Program crashes grouped by program and faulting module, with the kind of module.</summary>
public sealed record AppCrashGroup(string App, string Module, int Count, DateTime LastUtc, string ModuleKind, string Owner = "")
{
    /// <summary>For the page only: the folder may bear a private name, so reports use <see cref="App"/>.</summary>
    public string Shown => Owner.Length > 0 ? $"{Owner} ({App})" : App;
}

public static class AppCrashes
{
    /// <summary>Program crashes of the last <paramref name="days"/> days (no rights needed).</summary>
    public static List<AppCrash> Read(int days = 30)
    {
        var list = new List<AppCrash>();
        try
        {
            var query = new System.Diagnostics.Eventing.Reader.EventLogQuery("Application", System.Diagnostics.Eventing.Reader.PathType.LogName,
                $"*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]");
            using var reader = new System.Diagnostics.Eventing.Reader.EventLogReader(query);
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
            {
                using (e)
                {
                    var p = e.Properties;
                    if (p.Count < 7) continue;
                    list.Add(new AppCrash(e.TimeCreated?.ToUniversalTime() ?? DateTime.MinValue, p[0].Value?.ToString() ?? "", p[3].Value?.ToString() ?? "",
                        p[6].Value is { } code ? (code is uint u ? $"0x{u:X8}" : code.ToString() ?? "") : "",
                        p.Count > 10 ? OwnerOf(p[10].Value?.ToString() ?? "") : ""));
                }
            }
        }
        catch (Exception ex) when (ex is System.Diagnostics.Eventing.Reader.EventLogException or UnauthorizedAccessException) { }
        return list;
    }

    /// <summary>
    /// First day the log still knows when it does not reach back over all of <paramref name="days"/>; otherwise null. It holds
    /// 20 MB, and one program that crashes all the time fills that within two days.
    /// </summary>
    public static DateTime? Since(int days = 30)
    {
        try
        {
            using var reader = new System.Diagnostics.Eventing.Reader.EventLogReader(new System.Diagnostics.Eventing.Reader.EventLogQuery("Application", System.Diagnostics.Eventing.Reader.PathType.LogName, "*"));
            using var oldest = reader.ReadEvent();
            return Since(oldest?.TimeCreated?.ToUniversalTime(), DateTime.UtcNow, days);
        }
        catch (Exception ex) when (ex is System.Diagnostics.Eventing.Reader.EventLogException or UnauthorizedAccessException) { return null; }
    }

    internal static DateTime? Since(DateTime? oldestUtc, DateTime nowUtc, int days) => oldestUtc > nowUtc.AddDays(-days) ? oldestUtc : null;

    /// <summary>The program behind most of the crashes, or "": a large number alone looks like a fault of the PC.</summary>
    public static string Mostly(IReadOnlyList<AppCrashGroup> groups)
    {
        int all = groups.Sum(g => g.Count);
        var top = groups.GroupBy(g => g.Shown, StringComparer.OrdinalIgnoreCase).Select(g => (Name: g.First().Shown, Count: g.Sum(x => x.Count))).OrderByDescending(g => g.Count).FirstOrDefault();
        return all >= 5 && top.Count * 2 > all ? top.Name : "";
    }

    public static List<AppCrashGroup> Group(IEnumerable<AppCrash> crashes) =>
        crashes.GroupBy(c => (App: c.App.ToLowerInvariant(), Module: c.Module.ToLowerInvariant(), Owner: c.Owner.ToLowerInvariant(), Missing: LibraryMissing(c.Exception)))
            .Select(g => new AppCrashGroup(g.First().App, g.First().Module, g.Count(), g.Max(c => c.TimeUtc), g.Key.Missing ? "missing" : KindOf(g.First().Module), g.First().Owner))
            .OrderByDescending(g => g.Count).ThenByDescending(g => g.LastUtc).ToList();

    /// <summary>Codes of delayed loading: the library was not found, or it lacks the function.</summary>
    internal static bool LibraryMissing(string code) =>
        (code.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? code[2..] : code).ToUpperInvariant() is "C06D007E" or "C06D007F";

    private static readonly HashSet<string> Hosts = new(["dotnet.exe", "python.exe", "pythonw.exe", "java.exe", "javaw.exe", "node.exe"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Inner = new(["bin", "scripts", "venv", ".venv", "env", "runtime", "runtimes", "shared", "x64", "x86", "win64", "win32", "windows-x64", "lib", "tools", "app", "resources", "host"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Outer = new(["program files", "program files (x86)", "programdata", "appdata", "local", "locallow", "roaming", "programs", "packages", "desktop", "documents", "downloads", "windows", "system32"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Many games and programs run inside of dotnet, python or java, and "dotnet.exe crashes" tells nobody which one. The folder
    /// does. Nothing is returned when it is the common installation, and never the name of a user.
    /// </summary>
    internal static string OwnerOf(string path)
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

    /// <summary>
    /// "gpu" for user-mode graphics driver modules (AMD, NVIDIA, Intel), "system" for core Windows modules, "app" otherwise.
    /// A crash inside a graphics driver module points to the driver or to an unstable GPU overclock.
    /// </summary>
    public static string KindOf(string module)
    {
        string m = module.ToLowerInvariant();
        string[] gpu = ["atiumd", "amdxx", "amdxc", "atio6axx", "aticfx", "amdvlk", "nvwgf2um", "nvd3dum", "nvoglv", "nvlddmkm", "nvcuda", "igd10", "igd12", "igxe", "ig9icd", "igc64", "dxgi.dll", "d3d11.dll", "d3d12.dll"];
        if (gpu.Any(m.StartsWith) || gpu.Any(g => m == g)) return "gpu";
        string[] system = ["kernelbase.dll", "ntdll.dll", "ucrtbase.dll", "msvcrt.dll", "kernel32.dll", "combase.dll"];
        return system.Contains(m) ? "system" : "app";
    }
}
