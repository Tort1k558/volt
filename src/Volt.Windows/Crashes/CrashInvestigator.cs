using System.Management;
using Volt.Windows.Inventory;

namespace Volt.Windows.Crashes;

/// <summary>What is known about the PC besides the crashes themselves.</summary>
public sealed record CrashFacts
{
    public IReadOnlyList<MemoryModule> Memory { get; init; } = [];
    /// <summary>Running kernel drivers of monitoring, overclocking and RGB tools.</summary>
    public IReadOnlyList<string> ToolDrivers { get; init; } = [];
    public bool HibernationEnabled { get; init; }
    /// <summary>Minidumps on disk; null when the folder cannot be read without administrator rights.</summary>
    public int? Dumps { get; init; }
    /// <summary>Memory errors found by Volt's tests, and when one of them last passed.</summary>
    public long TestErrors { get; init; }
    /// <summary>Wrong results of processor cores.</summary>
    public long CpuTestErrors { get; init; }
    public DateTime? LastTestUtc { get; init; }
    public long GpuTestErrors { get; init; }
    /// <summary>Hardware errors that Windows logged for the drive it runs from; null when there were none or nobody could look.</summary>
    public DiskFault? SystemDriveErrors { get; init; }
    /// <summary>The graphics card stopped responding without a blue screen, and how often the PC went down with that.</summary>
    public IReadOnlyList<DateTime> GraphicsHangs { get; init; } = [];
    public int HangStops { get; init; }
    /// <summary>What hangs on a PCI Express connection of this PC.</summary>
    public Func<PciPlace, IReadOnlyList<string>> Behind { get; init; } = _ => [];
}

/// <summary>One observed fact. Key is a localisation suffix ("inv.ev.&lt;key&gt;").</summary>
public sealed record CrashEvidence(string Key, params object[] Args);

/// <param name="Id">Stable id; "inv.step.&lt;id&gt;" has the text. Also the key under which the user's mark is stored.</param>
/// <param name="Page">Page of Volt where the step is done ("nav.disks"), or "" for a step outside Volt.</param>
/// <param name="Change">True when the step changes something, so its effect on new crashes can be judged.</param>
public sealed record CrashStep(string Id, string Page, bool Change);

public sealed record CrashSuspect(string Id, int Score, IReadOnlyList<CrashEvidence> Evidence, IReadOnlyList<CrashStep> Steps)
{
    /// <summary>What a change has to stop; null = the blue screens.</summary>
    public IReadOnlyList<DateTime>? TimesUtc { get; init; }
    /// <summary>One crash whose code names nobody: a place to begin, and no accusation.</summary>
    public bool Weak { get; init; }
}

/// <param name="Kind">"waiting", "helped" or "failed".</param>
public sealed record StepOutcome(string Kind, int QuietDays, int NeededDays, int NewCrashes)
{
    /// <summary>Nobody knows on which days the PC ran, so all of them were counted.</summary>
    public bool EveryDay { get; init; }
}

/// <summary>
/// Turns the crash history and the PC's configuration into suspects with evidence and an ordered plan. The rules are
/// fixed and visible: every point comes from a stop code, a documented parameter or a fact about the PC. A suspect
/// without any crash pointing to it is never listed, however unusual the configuration is.
/// </summary>
public static class CrashInvestigator
{
    /// <summary>Memory contents or kernel structures were found damaged.</summary>
    private static readonly HashSet<uint> Corruption = [0x19, 0x1A, 0x4E, 0x50, 0xC5, 0x109, 0x12B, 0x139, 0x13A, 0x1C7];
    /// <summary>Windows found its own lists and blocks overwritten. Microsoft names drivers as the usual cause, faulty memory comes second.</summary>
    private static readonly HashSet<uint> Overwritten = [0x19, 0xC5, 0x139, 0x13A];
    /// <summary>The entry of a page table with exactly one wrong bit: a program or driver writes whole numbers, a faulty module loses bits.</summary>
    private static bool OneBit(CrashInfo c) => c.BugCheck == 0x1A && (c.Parameters is [0x41792, _, var low, var high, ..] && System.Numerics.BitOperations.PopCount(low) + System.Numerics.BitOperations.PopCount(high) == 1
        // Microsoft: "probably a hardware error, especially if parameters 3 and 4 differ by only one bit".
        || c.Parameters is [0x403, _, var one, var other, ..] && System.Numerics.BitOperations.PopCount(one ^ other) == 1);
    private static readonly HashSet<uint> DriverFaults = [0x01, 0x0A, 0x18, 0x1E, 0x44, 0xBE, 0xC1, 0xCE, 0xDE, 0xFC, 0x3B, 0x3D, 0x7E, 0x7F, 0xC2, 0xC4, 0xC9, 0xD1, 0x10D, 0x133, 0x1A8];
    /// <summary>The hardware itself reported the error, or a processor stopped; what ran at that moment is a bystander.</summary>
    private static readonly HashSet<uint> Hardware = [0x124, 0x101, 0x9C, 0x80];
    private static readonly HashSet<uint> GraphicsResets = [0x116, 0x117, 0x119, 0x141, 0xEA, 0x10E, 0x113];
    private static bool GraphicsDriver(string? driver) => driver is not null && Volt.Core.Analysis.DriverDelays.KindOf(driver) == "graphics";

    /// <summary>0xA0 parameters documented as a checksum mismatch in the hibernation data.</summary>
    private static bool HibernationCorruption(CrashInfo c) => c.BugCheck == 0xA0 && c.Parameters is [0x3 or 0x4 or 0x109 or 0x10E, ..];

    public static List<CrashSuspect> Build(IReadOnlyList<CrashInfo> crashes, CrashFacts facts)
    {
        int Count(params uint[] codes) => crashes.Count(c => codes.Contains(c.BugCheck));
        // "Hardware error" is no name for the processor: the record tells who had reported it.
        int Reported(params string[] kinds) => crashes.Count(c => c.Hardware is { } h && kinds.Contains(h.Kind));
        var suspects = new List<CrashSuspect>();
        void Add(string id, int score, List<CrashEvidence> evidence, List<CrashStep> steps, bool weak = false)
        {
            if (score > 0) suspects.Add(new(id, score, evidence, steps) { Weak = weak });
        }

        // Drivers named by dumps, without bystanders and without graphics drivers, which have their own suspect.
        var named = crashes.Where(c => c.ProbableDriver is not null && !Hardware.Contains(c.BugCheck) && !GraphicsResets.Contains(c.BugCheck) && !GraphicsDriver(c.ProbableDriver))
            .GroupBy(c => c.ProbableDriver!, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ToList();
        int namedCrashes = named.Sum(g => g.Count());
        // A faulty driver is named again and again. A different one every time means that their data gets damaged.
        bool scattered = named.Count >= 3 && named[0].Count() * 2 < namedCrashes;

        // Memory: damaged data in unrelated places.
        {
            var damaged = crashes.Where(c => Corruption.Contains(c.BugCheck) && !CrashAnalyzer.FromMonitorQuery(c)).ToList();
            int hibernation = crashes.Count(HibernationCorruption), store = Count(0x154);
            int oneBit = damaged.Count(OneBit);
            bool weak = damaged.Count + hibernation + store < 2 && oneBit + Reported("memory") == 0 && facts.TestErrors == 0 && !scattered;
            int score = damaged.Sum(c => Overwritten.Contains(c.BugCheck) || c.BugCheck == 0x50 ? 1 : 2) + oneBit * 2 + hibernation * 2 + store + Reported("memory") * 4 + (facts.TestErrors > 0 ? 6 : 0) + (scattered ? namedCrashes * 2 : 0);
            var evidence = new List<CrashEvidence>();
            if (damaged.Count > 0) evidence.Add(new("corruption", damaged.Count, string.Join(", ", damaged.Select(c => CrashAnalyzer.Name(c.BugCheck)).Distinct())));
            if (oneBit > 0) evidence.Add(new("oneBit", oneBit));
            if (Reported("memory") is > 0 and var reported) evidence.Add(new("wheaMemory", reported));
            if (scattered) evidence.Add(new("scattered", named.Count, string.Join(", ", named.Take(4).Select(g => g.Key))));
            if (hibernation > 0) evidence.Add(new("hiberChecksum", hibernation));
            if (store > 0) evidence.Add(new("store", store));
            if (facts.TestErrors > 0) evidence.Add(new("testErrors", facts.TestErrors));
            var steps = new List<CrashStep> { new("mem.test", "nav.memory", false) };
            if (score > 0)
            {
                var above = facts.Memory.Where(m => m.AboveRating).ToList();
                foreach (var m in above) evidence.Add(new("aboveRating", m.Slot, m.PartNumber, m.ConfiguredMts, m.RatedMts!.Value));
                score += above.Count > 0 ? 4 : 0;
                if (facts.Memory.Select(m => m.PartNumber).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1) { evidence.Add(new("mixedKits")); score += 2; }
                if (facts.TestErrors == 0 && facts.LastTestUtc is { } tested) evidence.Add(new("testPassed", tested));
                steps.Add(new(above.Count > 0 ? "mem.rated" : "mem.defaults", "", true));
                if (facts.Memory.Count > 1) steps.Add(new("mem.single", "", true));
            }
            Add("memory", score, evidence, steps, weak);
        }

        // Drivers named by minidumps, then faults without a dump.
        {
            var faults = crashes.Where(c => (DriverFaults.Contains(c.BugCheck) || c.BugCheck == 0x50) && c.ProbableDriver is null).ToList();
            var overwritten = crashes.Where(c => Overwritten.Contains(c.BugCheck) && c.ProbableDriver is null && !CrashAnalyzer.FromMonitorQuery(c)).ToList();
            var sameSpot = faults.Select(FaultAddress).Where(a => a != 0).GroupBy(a => a & 0xFFF).Where(g => g.Count() > 1).MaxBy(g => g.Count());
            int score = namedCrashes * (scattered ? 1 : 4) + faults.Count + overwritten.Count * 2 + (sameSpot is null ? 0 : 2);
            var evidence = named.Take(3).Select(g => new CrashEvidence("named", g.Key, g.Count())).ToList();
            if (faults.Count > 0) evidence.Add(new("faults", faults.Count));
            if (overwritten.Count > 0) evidence.Add(new("overwritten", overwritten.Count));
            if (sameSpot is not null) evidence.Add(new("sameSpot", sameSpot.Count(), $"{sameSpot.Key:X3}"));
            var steps = new List<CrashStep>();
            if (Count(0xC4, 0xC9) is > 0 and var verifier) { evidence.Add(new("verifier", verifier)); steps.Add(new("drv.verifier", "", true)); }
            if (score > 0 && facts.ToolDrivers.Count > 0)
            {
                evidence.Add(new("tools", string.Join(", ", facts.ToolDrivers)));
                score += 2;
            }
            // A driver with a name of its own is updated before anybody removes tools that no dump has named.
            bool other = named.Count > 0 && Volt.Core.Analysis.KnownDrivers.Of(named[0].Key)?.Kind != "tool" && ToolName(Path.GetFileNameWithoutExtension(named[0].Key)) is null;
            if (other) steps.Add(new("drv.update", "nav.drivers", true));
            if (score > 0 && facts.ToolDrivers.Count > 0) steps.Add(new("drv.tools", "", true));
            if (facts.Dumps == 0 && named.Count == 0) { evidence.Add(new("noDumps")); steps.Add(new("drv.dumps", "", false)); }
            if (!other) steps.Add(new("drv.update", "nav.drivers", true));
            Add("driver", score, evidence, steps, weak: namedCrashes == 0 && faults.Count + overwritten.Count < 2);
        }

        {
            int asked = crashes.Count(CrashAnalyzer.FromMonitorQuery);
            Add("monitor", asked * 4, [new("monitor", asked)], [new("mon.tools", "", true)]);
        }

        // Storage: data that came back wrong or not at all.
        {
            int page = Count(0x7A, 0x77), files = Count(0x24, 0x51), start = Count(0x7B), hibernation = crashes.Count(HibernationCorruption), ended = Count(0xEF, 0xF4), store = Count(0x154);
            // That a process of Windows has ended says nothing about the drive, unless something else speaks against it.
            bool drive = page + files + start + hibernation > 0 || facts.SystemDriveErrors is { Count: >= 2 };
            int process = drive ? ended : 0;
            if (!drive) Add("process", ended, [new("process", ended)], [new("disk.health", "nav.disks", false), new("win.repair", "", true), new("drv.update", "nav.drivers", true)]);
            var evidence = new List<CrashEvidence>();
            if (page > 0) evidence.Add(new("inpage", page));
            if (files > 0) evidence.Add(new("files", files));
            if (start > 0) evidence.Add(new("bootDevice", start));
            if (hibernation > 0) evidence.Add(new("hiberDisk", hibernation));
            if (store > 0) evidence.Add(new("store", store));
            if (process > 0) evidence.Add(new("process", process));
            var steps = new List<CrashStep> { new("disk.health", "nav.disks", false) };
            if (files > 0) steps.Add(new("disk.scan", "", true));
            if (start > 0) steps.Add(new("disk.mode", "", true));
            int logged = 0;
            // A hint, no more: it adds to blue screens that point to a drive and accuses nothing by itself.
            if (facts.SystemDriveErrors is { Count: >= 2 } d && page + files + start + hibernation + store + process > 0)
            {
                evidence.Add(new("driveErrors", d.Model, d.Count, d.LastUtc));
                steps.Insert(0, new("disk.copy", "", false));
                logged = 2;
            }
            if (hibernation > 0 && facts.HibernationEnabled) steps.Add(new("hiber.off", "nav.space", true));
            Add("storage", page * 4 + files * 2 + start * 4 + hibernation + store + process + logged, evidence, steps, weak: page + files + start + logged == 0 && hibernation + store < 2);
        }

        {
            int resets = crashes.Count(c => GraphicsResets.Contains(c.BugCheck));
            var drivers = crashes.Where(c => GraphicsDriver(c.ProbableDriver) && !GraphicsResets.Contains(c.BugCheck) && !Hardware.Contains(c.BugCheck)).ToList();
            var evidence = new List<CrashEvidence>();
            if (resets > 0) evidence.Add(new("gpu", resets));
            if (drivers.Count > 0) evidence.Add(new("named", drivers[0].ProbableDriver!, drivers.Count));
            // Once in three months happens on sound PCs too.
            bool hangs = facts.GraphicsHangs.Count >= 2 || facts.HangStops > 0;
            if (hangs) evidence.Add(new("gpuHang", facts.GraphicsHangs.Count));
            if (facts.HangStops > 0) evidence.Add(new("gpuHangStop", facts.HangStops));
            if (facts.GpuTestErrors > 0) evidence.Add(new("testErrors", facts.GpuTestErrors));
            Add("gpu", (resets + drivers.Count + facts.HangStops) * 4 + (hangs ? Math.Min(facts.GraphicsHangs.Count, 6) : 0) + (facts.GpuTestErrors > 0 ? 6 : 0), evidence, [new("gpu.reset", "nav.overclock", true), new("gpu.driver", "nav.drivers", true), new("gpu.test", "nav.stress", false)]);
        }
        {
            var broken = crashes.Where(c => c.Hardware is { Kind: "pcie" }).ToList();
            var names = broken.Select(c => c.Hardware!.Place).OfType<PciPlace>().Distinct().SelectMany(p => facts.Behind(p)).Distinct().Take(3).ToList();
            var evidence = new List<CrashEvidence> { new("pcie", broken.Count) };
            if (names.Count > 0) evidence.Add(new("pcieDevice", string.Join(", ", names)));
            Add("pcie", broken.Count * 4, evidence, [new("pcie.seat", "", true), new("pcie.speed", "", true), new("pcie.driver", "nav.drivers", true)]);
        }
        {
            // What nobody has reported by name starts with the processor too, but that is said.
            // An NMI (0x80) may come from any part; Microsoft calls its cause difficult to determine.
            int hardware = crashes.Count(c => Hardware.Contains(c.BugCheck) && c.BugCheck != 0x80 && c.Hardware is null or { Kind: "cpu" }), nameless = Reported("") + Count(0x80), inside = Reported("cache", "core"), way = Reported("bus");
            var evidence = new List<CrashEvidence>();
            if (inside > 0) evidence.Add(new("cpuInside", inside));
            if (way > 0) evidence.Add(new("cpuBus", way));
            if (hardware > 0) evidence.Add(new("cpu", hardware));
            if (nameless > 0) evidence.Add(new("wheaUnknown", nameless));
            hardware += inside + way + nameless;
            var steps = new List<CrashStep> { new("cpu.defaults", "", true), new("cpu.test", "nav.stress", false) };
            if (way > 0) steps.Insert(1, new("mem.defaults", "", true));
            if (facts.CpuTestErrors > 0) evidence.Add(new("testErrors", facts.CpuTestErrors));
            Add("cpu", hardware * 4 + (facts.CpuTestErrors > 0 ? 6 : 0), evidence, steps, weak: hardware == nameless && facts.CpuTestErrors == 0);
        }
        {
            int power = Count(0x9F, 0x14F) + crashes.Count(c => c.BugCheck == 0xA0 && !HibernationCorruption(c));
            Add("power", power * 4, [new("power", power)], [new("power.drivers", "nav.drivers", true), new("hiber.off", "nav.space", true)]);
        }
        {
            int usb = Count(0xFE, 0x144), system = Count(0xC000021A);
            Add("usb", usb * 4, [new("usb", usb)], [new("usb.unplug", "", true), new("power.drivers", "nav.drivers", true)]);
            Add("windows", system * 4, [new("windows", system)], [new("win.repair", "", true)]);
        }
        // A driver that a dump has named stood behind memory that no crash had accused, because the modules are of two kinds.
        return suspects.OrderBy(s => s.Weak || s.Id == "process").ThenByDescending(s => s.Score).Select(s => s.Id == "gpu" && facts.GraphicsHangs.Count > 0 ? s with { TimesUtc = [.. crashes.Select(c => c.TimeUtc), .. facts.GraphicsHangs] } : s).ToList();
    }

    /// <summary>
    /// Address of the faulting instruction for stop codes that document it. Windows loads drivers at a different base
    /// after every restart, but always page-aligned, so equal low 12 bits mean the same spot in the same driver.
    /// </summary>
    private static ulong FaultAddress(CrashInfo c)
    {
        int index = c.BugCheck switch { 0x3B or 0x7E or 0x1E => 1, 0x0A or 0xD1 => 3, _ => -1 };
        return index >= 0 && index < c.Parameters.Length && c.Parameters[index] >= 0xFFFF800000000000 ? c.Parameters[index] : 0;
    }

    /// <summary>
    /// Did a change help? Compares the days without a blue screen since the change with the usual gap between crash days
    /// before it. Three usual gaps (7 to 120 days) must pass before Volt says "helped"; a quiet week proves nothing.
    /// </summary>
    /// <param name="ran">Days since a moment on which the PC ran; null, or null as the answer, when nobody knows. Then every day counts.</param>
    public static StepOutcome Judge(IEnumerable<DateTime> crashTimesUtc, DateTime changedUtc, DateTime nowUtc, Func<DateTime, int?>? ran = null)
    {
        var times = crashTimesUtc.ToList();
        int after = times.Count(t => t > changedUtc);
        var days = times.Where(t => t <= changedUtc).Select(t => t.Date).Distinct().Order().ToList();
        double gap = days.Count > 1 ? (days[^1] - days[0]).TotalDays / (days.Count - 1) : 14;
        int needed = (int)Math.Clamp(Math.Ceiling(gap * 3), 7, 120);
        var from = after > 0 ? times.Max() : changedUtc;
        int quiet = Math.Max(0, (int)(nowUtc - from).TotalDays);
        int? used = ran?.Invoke(from);
        if (used is { } known) quiet = Math.Min(quiet, known);
        return new(after > 0 ? "failed" : quiet >= needed ? "helped" : "waiting", quiet, needed, after) { EveryDay = ran is not null && used is null };
    }

    private static readonly (string Prefix, string Name)[] Tools =
    [
        ("AMDRyzenMaster", "AMD Ryzen Master"), ("RTCore", "MSI Afterburner (RTCore64)"), ("WinRing0", "WinRing0"), ("PawnIO", "PawnIO"), ("cpuz", "CPU-Z"),
        ("HWiNFO", "HWiNFO"), ("ALSysIO", "Core Temp (ALSysIO)"), ("gdrv", "Gigabyte (gdrv)"), ("AsIO", "ASUS (AsIO)"), ("AsUpIO", "ASUS (AsUpIO)"),
        ("AsrDrv", "ASRock (AsrDrv)"), ("NTIOLib", "MSI (NTIOLib)"), ("MsIo", "MsIo"), ("ene", "ENE RGB"), ("inpout", "InpOut"), ("iqvw64e", "Intel (iqvw64e)"),
        ("XtuAcpi", "Intel XTU"), ("atillk64", "ATI (atillk64)"), ("GLCKIO", "GLCKIO RGB"), ("CorsairLLAccess", "Corsair iCUE"),
    ];

    public static List<string> RunningToolDrivers()
    {
        var found = new List<string>();
        try
        {
            using var search = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT Name FROM Win32_SystemDriver WHERE State='Running'");
            using var items = search.Get();
            foreach (ManagementBaseObject item in items)
                using (item)
                    if (ToolName(item["Name"]?.ToString() ?? "") is { } name && !found.Contains(name)) found.Add(name);
        }
        catch (ManagementException) { }
        return found;
    }

    internal static string? ToolName(string service) =>
        Tools.Where(t => t.Prefix == "ene"
                ? service.Equals("ene", StringComparison.OrdinalIgnoreCase) || service.StartsWith("EneIo", StringComparison.OrdinalIgnoreCase) || service.StartsWith("EneTech", StringComparison.OrdinalIgnoreCase)
                : service.StartsWith(t.Prefix, StringComparison.OrdinalIgnoreCase))
            .Select(t => t.Name).FirstOrDefault();

    /// <summary>Number of minidumps, or null without the right to look.</summary>
    public static int? DumpCount()
    {
        try { return Directory.Exists(CrashAnalyzer.MinidumpFolder) ? Directory.GetFiles(CrashAnalyzer.MinidumpFolder, "*.dmp").Length : 0; }
        catch (UnauthorizedAccessException) { return null; }
        catch (IOException) { return null; }
    }
}
