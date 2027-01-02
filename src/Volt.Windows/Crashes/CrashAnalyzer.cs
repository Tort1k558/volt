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
    /// <summary>Who reported the hardware error, for the stop code 0x124.</summary>
    public HardwareError? Hardware { get; set; }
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

    /// <summary>Ends with an error when this log cannot be read. All readers of crashes answer "none" then, which is no answer for a check.</summary>
    public static void MustRead(string log)
    {
        using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName));
        using var e = reader.ReadEvent();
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
            else { match.DumpFile = info.DumpFile; match.ProbableDriver = info.ProbableDriver; match.StackDrivers = info.StackDrivers; match.Source = "dump"; match.Parameters = info.Parameters; match.Hardware = info.Hardware ?? match.Hardware; }
        }
        if (crashes.Any(HardwareErrors.Unnamed)) HardwareErrors.Attach(crashes, HardwareErrors.Read(days));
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
                    info.Hardware = HardwareErrors.FromStop(info);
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
        if (info.BugCheck == 0x124) info.Hardware = HardwareErrors.ParseRecord(new Memory(b).From(info.Parameters[1]), timeUtc) is { Kind.Length: > 0 } record ? record : HardwareErrors.FromStop(info);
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
        // The hardware reported the error; the driver that ran at that moment is a bystander.
        if (info.BugCheck == 0x124) info.ProbableDriver = null;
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
        /// <summary>Everything the dump holds from this address on; empty when it was not saved.</summary>
        public ReadOnlySpan<byte> From(ulong address)
        {
            foreach (var (from, offset, size) in _blocks)
                if (address >= from && address < from + size && offset + (long)size <= _dump.Length) return _dump.AsSpan((int)(offset + (address - from)), (int)(size - (address - from)));
            return default;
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
        0x01 => "APC_INDEX_MISMATCH",
        0x80 => "NMI_HARDWARE_FAILURE",
        0x0A => "IRQL_NOT_LESS_OR_EQUAL",
        0x18 => "REFERENCE_BY_POINTER",
        0x19 => "BAD_POOL_HEADER",
        0x24 => "NTFS_FILE_SYSTEM",
        0x44 => "MULTIPLE_IRP_COMPLETE_REQUESTS",
        0x51 => "REGISTRY_ERROR",
        0x77 => "KERNEL_STACK_INPAGE_ERROR",
        0x7B => "INACCESSIBLE_BOOT_DEVICE",
        0x9C => "MACHINE_CHECK_EXCEPTION",
        0xBE => "ATTEMPTED_WRITE_TO_READONLY_MEMORY",
        0xC1 => "SPECIAL_POOL_DETECTED_MEMORY_CORRUPTION",
        0xC4 => "DRIVER_VERIFIER_DETECTED_VIOLATION",
        0xC9 => "DRIVER_VERIFIER_IOMANAGER_VIOLATION",
        0xCE => "DRIVER_UNLOADED_WITHOUT_CANCELLING_PENDING_OPERATIONS",
        0xDE => "POOL_CORRUPTION_IN_FILE_AREA",
        0xE2 => "MANUALLY_INITIATED_CRASH",
        0xEA => "THREAD_STUCK_IN_DEVICE_DRIVER",
        0xFC => "ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY",
        0xFE => "BUGCODE_USB_DRIVER",
        0x10D => "WDF_VIOLATION",
        0x10E => "VIDEO_MEMORY_MANAGEMENT_INTERNAL",
        0x113 => "VIDEO_DXGKRNL_FATAL_ERROR",
        0x141 => "VIDEO_ENGINE_TIMEOUT_DETECTED",
        0x144 => "BUGCODE_USB3_DRIVER",
        0x14F => "PDC_WATCHDOG_TIMEOUT",
        0x1C7 => "STORE_DATA_STRUCTURE_CORRUPTION",
        0x20001 => "HYPERVISOR_ERROR",
        0xC000021A => "WINLOGON_FATAL_ERROR",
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

    public static string? HintKey(CrashInfo c) => FromMonitorQuery(c) ? "crash.hint.monitor" : c.Hardware?.Kind switch
    {
        "pcie" => "crash.hint.whea.pcie",
        "memory" => "crash.hint.whea.memory",
        "bus" => "crash.hint.whea.bus",
        "cache" or "core" => "crash.hint.whea.core",
        _ => HintKey(c.BugCheck),
    };

    /// <summary>Localisation key with a short, honest hint for a bug check, or null.</summary>
    public static string? HintKey(uint code) => code switch
    {
        0x1A or 0x4E or 0x1C7 => "crash.hint.memory",
        // Microsoft names drivers first for these, for 0xC5 "almost certainly".
        0x19 or 0x50 or 0xC5 or 0x139 or 0x13A => "crash.hint.overwritten",
        0x124 or 0x9C or 0x80 => "crash.hint.whea",
        0x116 or 0x117 or 0x119 or 0x141 or 0xEA or 0x10E or 0x113 => "crash.hint.gpu",
        0x9F or 0xA0 or 0x14F => "crash.hint.power",
        0x109 or 0x12B => "crash.hint.memory",
        0x7A or 0x77 or 0xF4 => "crash.hint.storage",
        0x133 or 0x101 => "crash.hint.dpc",
        0x24 or 0x51 => "crash.hint.files",
        0x7B => "crash.hint.boot",
        0xFE or 0x144 => "crash.hint.usb",
        0xC4 or 0xC9 => "crash.hint.verifier",
        0xE2 => "crash.hint.manual",
        0xC000021A => "crash.hint.system",
        0x20001 => "crash.hint.hypervisor",
        0x01 or 0x18 or 0x3D or 0x44 or 0x7F or 0xBE or 0xC1 or 0xC2 or 0xCE or 0xDE or 0xFC or 0x10D or 0x1A8 => "crash.hint.driver",
        0x0A or 0xD1 or 0x3B or 0x7E or 0x1E => "crash.hint.driver",
        0xEF => "crash.hint.process",
        0x154 => "crash.hint.store",
        _ => null,
    };
}

/// <summary>A program crash from the Application log (event 1000): program, faulting module and exception code.</summary>
/// <param name="Owner">For programs that only run others (dotnet, python, java): the folder of the one they ran, or "".</param>
/// <param name="By">The other program the faulting library belongs to, or "".</param>
/// <param name="Net">Type of the .NET error, such as "System.IO.FileNotFoundException", or "".</param>
public sealed record AppCrash(DateTime TimeUtc, string App, string Module, string Exception, string Owner = "", string By = "", string Net = "")
{
    /// <summary>Place in the module; the same one again means a fault in the program.</summary>
    public string Place { get; init; } = "";
    /// <summary>Somebody's own program under development, by its folder.</summary>
    public bool OwnBuild { get; init; }
    /// <summary>It did not even start: "missing" (a library), "bits", "refused", "version" or "net"; "" for a crash.</summary>
    public string Start { get; init; } = "";
    /// <summary>What was missing: a library, or a version of .NET.</summary>
    public string Needs { get; init; } = "";
    /// <summary>Windows had no memory left to promise at that moment.</summary>
    public bool Short { get; init; }
}

/// <summary>Program crashes grouped by program and faulting module, with the kind of module.</summary>
public sealed record AppCrashGroup(string App, string Module, int Count, DateTime LastUtc, string ModuleKind, string Owner = "", string By = "", string Net = "")
{
    /// <summary>For the page only: the folder may bear a private name, so reports use <see cref="App"/>.</summary>
    public string Shown => Owner.Length > 0 ? $"{Owner} ({App})" : App;
    public string Needs { get; init; } = "";
    public bool NotStarted => ModuleKind.StartsWith("start.", StringComparison.Ordinal);
}

public static partial class AppCrashes
{
    /// <summary>Program crashes of the last <paramref name="days"/> days (no rights needed).</summary>
    public static List<AppCrash> Read(int days = 30)
    {
        var list = new List<AppCrash>();
        var net = NetErrors(days);
        var shortages = MemoryShortages.Read(days).Select(s => s.TimeUtc).ToList();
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
                    if (p.Count < 8) continue;
                    string app = p[0].Value?.ToString() ?? "", module = p[3].Value?.ToString() ?? "", path = p.Count > 10 ? p[10].Value?.ToString() ?? "" : "";
                    string code = p[6].Value is { } c ? (c is uint u ? $"0x{u:X8}" : c.ToString() ?? "") : "";
                    var time = e.TimeCreated?.ToUniversalTime() ?? DateTime.MinValue;
                    list.Add(new AppCrash(time, app, module, code, ProgramNames.OwnerOf(path), StrangerIn(path, module, p.Count > 11 ? p[11].Value?.ToString() ?? "" : ""),
                        Code(code) == "E0434352" ? net.Where(n => n.App.Equals(app, StringComparison.OrdinalIgnoreCase) && (n.TimeUtc - time).Duration() < TimeSpan.FromMinutes(1)).Select(n => n.Error).FirstOrDefault() ?? "" : "")
                        { Place = p[7].Value?.ToString() ?? "", OwnBuild = Built(path), Short = shortages.Any(s => (s - time).Duration() < TimeSpan.FromMinutes(3)) });
                }
            }
        }
        catch (Exception ex) when (ex is System.Diagnostics.Eventing.Reader.EventLogException or UnauthorizedAccessException) { }
        return list;
    }

    /// <summary>
    /// Programs that did not even start because something they need is not there. Windows shows a window and notes its words in the log of
    /// the system (event 26), where nobody looks for programs; .NET has an event of its own (no rights needed).
    /// </summary>
    public static List<AppCrash> Starts(int days = 30)
    {
        var list = new List<AppCrash>();
        string recent = $"TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]";
        void From(string log, string query, Func<string, string, DateTime, AppCrash?> parse)
        {
            try
            {
                using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query));
                while (reader.ReadEvent() is { } e)
                    using (e)
                        if (e.TimeCreated is { } time && e.Properties.Count > 0 && parse(e.Properties[0].Value?.ToString() ?? "", e.Properties.Count > 1 ? e.Properties[1].Value?.ToString() ?? "" : "", time.ToUniversalTime()) is { } c) list.Add(c);
            }
            catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { /* nothing is claimed then */ }
        }
        From("System", $"*[System[Provider[@Name='Application Popup'] and EventID=26 and {recent}]]", NotStarted);
        From("Application", $"*[System[Provider[@Name='.NET Runtime'] and EventID=1023 and {recent}]]", (text, _, time) => NoRuntime(text, time));
        return Attempts(list);
    }

    /// <summary>One start with three missing libraries shows three windows, one after the other. That is one failure and not three.</summary>
    internal static List<AppCrash> Attempts(IEnumerable<AppCrash> windows)
    {
        var all = new List<AppCrash>();
        foreach (var w in windows.OrderBy(w => w.TimeUtc))
        {
            int at = all.FindLastIndex(a => a.App.Equals(w.App, StringComparison.OrdinalIgnoreCase) && StartKind(a) == StartKind(w));
            // The same library once more is the next attempt.
            if (at >= 0 && w.Needs.Length > 0 && w.TimeUtc - all[at].TimeUtc < TimeSpan.FromMinutes(1) && !all[at].Needs.Split(", ").Contains(w.Needs, StringComparer.OrdinalIgnoreCase)) all[at] = all[at] with { TimeUtc = w.TimeUtc, Needs = all[at].Needs + ", " + w.Needs };
            else all.Add(w);
        }
        return all;
    }

    /// <summary>The name of a file: after a folder it may have spaces; in a sentence Korean and Japanese words follow it without one.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"(?:(?<=\\)[^\\/:*?""<>|\r\n]+?|(?<![\w.+\--[\u3040-\u30FF\u3400-\u9FFF\uAC00-\uD7AF]])[\w.+\--[\u3040-\u30FF\u3400-\u9FFF\uAC00-\uD7AF]]+)\.(?:dll|ocx)(?![A-Za-z0-9_])", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex LibraryName();

    /// <summary>"game.exe - System Error" and "… because VCRUNTIME140.dll was not found". The words are translated, the names and codes are not.</summary>
    internal static AppCrash? NotStarted(string title, string text, DateTime timeUtc)
    {
        int end = title.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (end <= 0) return null;
        // Programs may write their own title, with a folder or a document in it. That is private and would stand in the report.
        string app = title[..(end + 4)];
        app = app[(app.LastIndexOfAny(['\\', '/']) + 1)..];
        app = app[(app.LastIndexOf(" - ", StringComparison.Ordinal) is >= 0 and var dash ? dash + 3 : 0)..].Trim();
        var code = System.Text.RegularExpressions.Regex.Match(text, @"0xc[0-9a-f]{7}(?![0-9a-f])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var library = LibraryName().Match(text);
        string start = code.Value.ToLowerInvariant() switch
        {
            "0xc000007b" => "bits", "0xc0000142" => "refused", "0xc0000139" => "version", "0xc0000135" => "missing",
            // "x.dll is either not designed to run on Windows or it contains an error": the code is that of the damaged file.
            { Length: > 0 } => library.Success ? "bits" : "",
            // Where a function is missing the library is named with its folder, or the program itself is.
            _ => library.Success ? text.Contains('\\') ? "version" : "missing" : text.Contains("\\" + app, StringComparison.OrdinalIgnoreCase) ? "version" : "",
        };
        return start.Length == 0 ? null : new(timeUtc, app, "", code.Value) { Start = start, Needs = library.Value };
    }

    /// <summary>.NET writes this in English everywhere: "Framework: 'Microsoft.WindowsDesktop.App', version '8.0.0' (x64)".</summary>
    internal static AppCrash? NoRuntime(string text, DateTime timeUtc)
    {
        var app = System.Text.RegularExpressions.Regex.Match(text, @"^Application: *([^\r\n]+\.exe)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);
        var wanted = System.Text.RegularExpressions.Regex.Match(text, @"Framework: *'([\w.]+)', version '(\d+)\.(\d+)");
        if (!app.Success || !wanted.Success) return null;
        string name = wanted.Groups[1].Value switch { "Microsoft.WindowsDesktop.App" => ".NET Desktop Runtime", "Microsoft.AspNetCore.App" => "ASP.NET Core Runtime", _ => ".NET Runtime" };
        // Whoever has the one for 64 bit does not understand why a program for 32 bit still asks for it.
        var kind = System.Text.RegularExpressions.Regex.Match(text, @"^Architecture: *(x86|x64|arm64)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);
        return new(timeUtc, Path.GetFileName(app.Groups[1].Value.Trim()), "", "") { Start = "net", Needs = $"{name} {wanted.Groups[2].Value}.{wanted.Groups[3].Value}" + (kind.Success ? $" ({kind.Groups[1].Value})" : "") };
    }

    private static string StartKind(AppCrash c)
    {
        bool Is(params string[] starts) => starts.Any(s => c.Needs.StartsWith(s, StringComparison.OrdinalIgnoreCase));
        return "start." + (c.Start != "missing" ? c.Start : Is("vcruntime", "msvcp", "msvcr", "concrt", "vcomp", "ucrtbase", "api-ms-win-crt") ? "vc" : Is("d3dx", "xinput1_", "x3daudio", "xaudio2_", "d3dcompiler_4") ? "directx" : c.Needs.Length > 0 ? "missing" : "files");
    }

    /// <summary>Programs that Windows closed or reported because they no longer answered, those with the most first (no rights needed).</summary>
    public static List<(string App, int Count, DateTime LastUtc)> Hangs(int days = 30)
    {
        var list = new List<(string, DateTime)>();
        try
        {
            using var reader = new System.Diagnostics.Eventing.Reader.EventLogReader(new System.Diagnostics.Eventing.Reader.EventLogQuery("Application", System.Diagnostics.Eventing.Reader.PathType.LogName,
                $"*[System[Provider[@Name='Application Hang'] and EventID=1002 and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
                using (e) list.Add((e.Properties.Count > 0 ? e.Properties[0].Value?.ToString() ?? "" : "", e.TimeCreated?.ToUniversalTime() ?? DateTime.MinValue));
        }
        catch (Exception ex) when (ex is System.Diagnostics.Eventing.Reader.EventLogException or UnauthorizedAccessException) { }
        return Hangs(list);
    }

    internal static List<(string App, int Count, DateTime LastUtc)> Hangs(IEnumerable<(string App, DateTime Utc)> notes) =>
        notes.Where(n => n.App.Length > 0).GroupBy(n => n.App, StringComparer.OrdinalIgnoreCase).Select(g => (g.First().App, Count: g.Count(), LastUtc: g.Max(n => n.Utc)))
            .OrderByDescending(g => g.Count).ThenByDescending(g => g.LastUtc).ToList();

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

    /// <summary>A program that ends in the same way while there is memory does not do it for lack of memory.</summary>
    private static IEnumerable<AppCrash> WithoutChance(IReadOnlyCollection<AppCrash> crashes)
    {
        static (string, string, string) Same(AppCrash c) => (c.App.ToLowerInvariant(), c.Module.ToLowerInvariant(), Code(c.Exception));
        var always = crashes.Where(c => !c.Short && c.Start.Length == 0).Select(Same).ToHashSet();
        return crashes.Select(c => c.Short && always.Contains(Same(c)) ? c with { Short = false } : c);
    }

    public static List<AppCrashGroup> Group(IEnumerable<AppCrash> crashes) =>
        WithoutChance([.. crashes]).GroupBy(c => (App: c.App.ToLowerInvariant(), Module: c.Module.ToLowerInvariant(), Owner: c.Owner.ToLowerInvariant(), Kind: KindOf(c), c.By, c.Net, c.Needs))
            .Select(g => new AppCrashGroup(g.First().App, g.First().Module, g.Count(), g.Max(c => c.TimeUtc), g.Key.Kind, g.First().Owner, g.Key.By, g.Key.Net) { Needs = g.Key.Needs })
            .OrderByDescending(g => g.Count).ThenByDescending(g => g.LastUtc).ToList();

    /// <summary>Codes of delayed loading: the library was not found, or it lacks the function.</summary>
    internal static bool LibraryMissing(string code) => Code(code) is "C06D007E" or "C06D007F";

    private static string Code(string code) => (code.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? code[2..] : code).ToUpperInvariant();

    /// <summary>
    /// What the crash says. The code comes before the module: a program that stops itself does so inside of a library of Windows, and
    /// "a module of Windows" then sends people after the wrong thing.
    /// </summary>
    internal static string KindOf(AppCrash c)
    {
        if (c.Start.Length > 0) return StartKind(c);
        if (LibraryMissing(c.Exception)) return "missing";
        // Without memory a program stops itself, and .NET cannot even write down its error any more.
        if (c.Short && c.Net.Length == 0 && Code(c.Exception) is "C0000409" or "E06D7363" or "E0434352" or "40000015" or "C0000017" or "C000012D") return "short";
        if (c.By.Length > 0) return "stranger";
        if (c.Net.Length > 0) return NetKind(c.Net);
        string module = KindOf(c.Module);
        if (module == "gpu") return module;
        return Code(c.Exception) switch
        {
            "E0434352" => "net",
            "C0000006" => "read",
            "C000001D" => "instruction",
            "C0000374" => "heap",
            "C00000FD" => "stack",
            "C0000409" or "80000003" or "40000015" or "E06D7363" or "80131623" => "itself",
            "C0000005" when c.Module.StartsWith("msvcp1", StringComparison.OrdinalIgnoreCase) || c.Module.StartsWith("vcruntime1", StringComparison.OrdinalIgnoreCase) => "runtime",
            _ => module,
        };
    }

    private static string NetKind(string error) => error[(error.LastIndexOf('.') + 1)..] switch
    {
        "FileNotFoundException" or "FileLoadException" or "DllNotFoundException" or "BadImageFormatException" or "DirectoryNotFoundException" => "net.missing",
        "ConfigurationErrorsException" => "net.settings",
        "UnauthorizedAccessException" => "net.access",
        "OutOfMemoryException" => "net.memory",
        _ => "net.other",
    };

    /// <summary>The first name of an error in the text of the event; the words around it are translated.</summary>
    internal static (string App, string Error) NetError(string text)
    {
        var app = System.Text.RegularExpressions.Regex.Match(text, @"[^\\/:\r\n]+\.exe", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var error = System.Text.RegularExpressions.Regex.Match(text, @"\b[A-Za-z_]\w*(?:\.\w+)+Exception\b");
        return (app.Value.Trim(), error.Value);
    }

    private static List<(DateTime TimeUtc, string App, string Error)> NetErrors(int days)
    {
        var list = new List<(DateTime, string, string)>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName, $"*[System[Provider[@Name='.NET Runtime'] and EventID=1026 and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
            while (reader.ReadEvent() is { } e)
                using (e)
                    if (e.TimeCreated is { } time && e.Properties.Count > 0 && NetError(e.Properties[0].Value?.ToString() ?? "") is { App.Length: > 0, Error.Length: > 0 } n) list.Add((time.ToUniversalTime(), n.App, n.Error));
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { /* then only the kind of the error is told */ }
        return list;
    }

    /// <summary>Libraries that programs put into others, mostly to draw over games.</summary>
    private static readonly (string Start, string Name)[] Guests =
    [
        ("RTSSHooks", "RivaTuner Statistics Server (MSI Afterburner)"), ("DiscordHook", "Discord"), ("GameOverlayRenderer", "Steam"), ("nvspcap", "NVIDIA App / GeForce Experience"), ("graphics-hook", "OBS Studio"),
        ("EOSOVH", "Epic Games"), ("igo64", "EA app"), ("igo32", "EA app"), ("NahimicOSD", "Nahimic"), ("bdcam", "Bandicam"), ("fraps", "Fraps"), ("SpecialK", "Special K"), ("aswhook", "Avast / AVG"), ("atcuf", "Bitdefender"),
    ];

    /// <summary>
    /// The program whose library crashed inside of another one, or "". Only folders under "Program Files" give a name: others may
    /// bear a private one.
    /// </summary>
    internal static string StrangerIn(string app, string module, string modulePath)
    {
        string? guest = Guests.Where(g => module.StartsWith(g.Start, StringComparison.OrdinalIgnoreCase)).Select(g => g.Name).FirstOrDefault();
        string from = Folder(modulePath), own = Folder(app);
        if (guest is not null) return from.Length > 0 && from.Equals(own, StringComparison.OrdinalIgnoreCase) ? "" : guest;
        // Without the path of the program nobody knows what is its own. Runtimes are shared by many and belong to none of them.
        string[] shared = ["Microsoft", "Windows", "dotnet", "Java", "Eclipse Adoptium", "Python"];
        return app.Length == 0 || from.Equals(own, StringComparison.OrdinalIgnoreCase) || shared.Any(s => from.StartsWith(s, StringComparison.OrdinalIgnoreCase)) ? "" : from;
    }

    private static string Folder(string path)
    {
        var p = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 4 || !p[1].StartsWith("Program Files", StringComparison.OrdinalIgnoreCase)) return "";
        // Games of one library are different programs, and a shared folder belongs to nobody.
        int common = Array.FindIndex(p, x => x.Equals("common", StringComparison.OrdinalIgnoreCase));
        if (common > 0 && common + 2 < p.Length && p[common - 1].Equals("steamapps", StringComparison.OrdinalIgnoreCase)) return p[common + 1];
        return p[2].Equals("Common Files", StringComparison.OrdinalIgnoreCase) ? p.Length > 4 ? p[3] : "" : p[2];
    }

    /// <summary>Folders in which programs lie while they are being written.</summary>
    internal static bool Built(string path) => path.Split('\\').SkipLast(1).Any(p => p.ToLowerInvariant() is "debug" or "release" or "relwithdebinfo" or "repos" or "node_modules" or "venv" or ".venv" or "site-packages");

    /// <summary>
    /// Programs that have nothing to do with each other and find their data damaged, each time somewhere else. That is how memory
    /// errors look; a fault in a program strikes in the same place again. So a program that repeats itself does not count, nor
    /// programs under development and those that only run others, and at least one must have crashed in two different places.
    /// </summary>
    public static IReadOnlyList<string> Unrelated(IEnumerable<AppCrash> crashes)
    {
        string[] hosts = ["python.exe", "pythonw.exe", "node.exe", "dotnet.exe", "java.exe", "javaw.exe", "testhost.exe"];
        var programs = crashes.Where(c => !c.OwnBuild && !hosts.Contains(c.App, StringComparer.OrdinalIgnoreCase) && KindOf(c) is "app" or "system" or "heap" or "instruction" && Code(c.Exception) is "C0000005" or "C0000374" or "C000001D" or "C0000096")
            .GroupBy(c => c.App, StringComparer.OrdinalIgnoreCase).Select(g => (Name: g.First().App, All: g.Count(), Places: g.Select(c => (c.Module.ToUpperInvariant(), c.Place)).Distinct().Count()))
            .Where(p => p.All == p.Places).ToList();
        return programs.Count >= 4 && programs.Any(p => p.Places >= 2) ? [.. programs.Select(p => p.Name)] : [];
    }

    /// <summary>
    /// "gpu" for user-mode graphics driver modules (AMD, NVIDIA, Intel), "system" for core Windows modules, "app" otherwise.
    /// A crash inside a graphics driver module points to the driver or to an unstable GPU overclock.
    /// </summary>
    public static string KindOf(string module)
    {
        string m = module.ToLowerInvariant();
        string[] gpu = ["atiumd", "amdxx", "amdxc", "atio6axx", "aticfx", "amdvlk", "nvwgf2um", "nvd3dum", "nvoglv", "nvlddmkm", "nvgpucomp", "nvcuda", "igd10", "igd12", "igxe", "ig9icd", "igc64", "dxgi.dll", "d3d11.dll", "d3d12.dll"];
        if (gpu.Any(m.StartsWith) || gpu.Any(g => m == g)) return "gpu";
        string[] system = ["kernelbase.dll", "ntdll.dll", "ucrtbase.dll", "msvcrt.dll", "kernel32.dll", "combase.dll"];
        return system.Contains(m) ? "system" : "app";
    }
}
