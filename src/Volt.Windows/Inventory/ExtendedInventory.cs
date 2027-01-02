using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using Microsoft.Win32;

namespace Volt.Windows.Inventory;

public sealed record CacheInfo(int Level, string Type, long SizeBytes, int Count, int Associativity, int LineSize);

public sealed class CpuDetails
{
    public string Name { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Identifier { get; set; } = "";
    public int Sockets { get; set; }
    public int Cores { get; set; }
    public int Threads { get; set; }
    public int BaseMhz { get; set; }
    public string Socket { get; set; } = "";
    public bool Virtualization { get; set; }
    public List<CacheInfo> Caches { get; set; } = [];
    /// <summary>Instruction set extensions that this process can actually use (checked through the runtime).</summary>
    public List<string> Features { get; set; } = [];

    /// <summary>Total size of one cache level and type across the processor, e.g. all L2 slices.</summary>
    public long CacheTotal(int level, string type = "Data") =>
        Caches.Where(c => c.Level == level && (c.Type == type || c.Type == "Unified")).Sum(c => c.SizeBytes * c.Count);

    /// <summary>Size of one instance of a cache level, e.g. the L1 data cache of one core.</summary>
    public long CacheInstance(int level, string type = "Data") =>
        Caches.Where(c => c.Level == level && (c.Type == type || c.Type == "Unified")).Select(c => c.SizeBytes).DefaultIfEmpty(0).Max();
}

public sealed class SecurityInfo
{
    public string FirmwareType { get; set; } = "";
    public bool? SecureBoot { get; set; }
    public bool? Vbs { get; set; }
    public bool? Hvci { get; set; }
    public bool? HypervisorPresent { get; set; }
    public bool Elevated { get; set; }
}

public sealed record DeviceRow(string Category, string Name, string Detail);

public sealed class OsDetails
{
    public string Name { get; set; } = "";
    public string DisplayVersion { get; set; } = "";
    public string Build { get; set; } = "";
    public string Edition { get; set; } = "";
    public string InstallDate { get; set; } = "";
    public string LastBoot { get; set; } = "";
    public TimeSpan Uptime { get; set; }
    public string Locale { get; set; } = "";
    public string DotNet { get; set; } = RuntimeInformation.FrameworkDescription;
    public long PageFileBytes { get; set; }
}

/// <summary>
/// Inventory beyond the configuration snapshot: processor caches and instruction sets, firmware and security
/// state, peripheral devices. Like the snapshot, it never reads serial numbers, MAC or IP addresses,
/// computer or user names.
/// </summary>
public static class ExtendedInventory
{
    // ---- CPU ----------------------------------------------------------------------------------------------------

    public static CpuDetails ReadCpu()
    {
        var cpu = new CpuDetails { Name = Sources.WindowsNativeSource.ReadCpuName(), Threads = Environment.ProcessorCount };
        Try(() =>
        {
            using var searcher = new ManagementObjectSearcher(@"\\.\root\cimv2",
                "SELECT Manufacturer, Caption, NumberOfCores, MaxClockSpeed, SocketDesignation, VirtualizationFirmwareEnabled FROM Win32_Processor");
            using var results = searcher.Get();
            foreach (ManagementBaseObject item in results)
            {
                using (item)
                {
                    cpu.Sockets++;
                    cpu.Vendor = item["Manufacturer"]?.ToString()?.Trim() ?? "";
                    cpu.Identifier = item["Caption"]?.ToString()?.Trim() ?? "";
                    cpu.Cores += Convert.ToInt32(item["NumberOfCores"] ?? 0, CultureInfo.InvariantCulture);
                    cpu.BaseMhz = Convert.ToInt32(item["MaxClockSpeed"] ?? 0, CultureInfo.InvariantCulture);
                    cpu.Socket = PcMaker.Told(item["SocketDesignation"]?.ToString() ?? "");
                    cpu.Virtualization |= item["VirtualizationFirmwareEnabled"] is true;
                }
            }
        });
        Try(() => cpu.Caches = ReadCaches());
        cpu.Features = ReadFeatures();
        return cpu;
    }

    private static List<string> ReadFeatures()
    {
        var f = new List<string>();
        void Add(bool supported, string name) { if (supported) f.Add(name); }
        Add(Sse.IsSupported, "SSE");
        Add(Sse2.IsSupported, "SSE2");
        Add(Sse3.IsSupported, "SSE3");
        Add(Ssse3.IsSupported, "SSSE3");
        Add(Sse41.IsSupported, "SSE4.1");
        Add(Sse42.IsSupported, "SSE4.2");
        Add(Popcnt.IsSupported, "POPCNT");
        Add(Aes.IsSupported, "AES-NI");
        Add(Pclmulqdq.IsSupported, "PCLMULQDQ");
        Add(Avx.IsSupported, "AVX");
        Add(Avx2.IsSupported, "AVX2");
        Add(Fma.IsSupported, "FMA3");
        Add(Bmi1.IsSupported, "BMI1");
        Add(Bmi2.IsSupported, "BMI2");
        Add(Lzcnt.IsSupported, "LZCNT");
        Add(AvxVnni.IsSupported, "AVX-VNNI");
        Add(Avx512F.IsSupported, "AVX-512F");
        Add(Avx512BW.IsSupported, "AVX-512BW");
        Add(Avx512CD.IsSupported, "AVX-512CD");
        Add(Avx512DQ.IsSupported, "AVX-512DQ");
        Add(Avx512Vbmi.IsSupported, "AVX-512VBMI");
        Add(Avx10v1.IsSupported, "AVX10.1");
        Add(X86Base.IsSupported && IsProcessorFeaturePresent(PF_RDRAND_INSTRUCTION_AVAILABLE), "RDRAND");
        Add(IsProcessorFeaturePresent(PF_VIRT_FIRMWARE_ENABLED), "VT-x/AMD-V enabled");
        Add(IsProcessorFeaturePresent(PF_SECOND_LEVEL_ADDRESS_TRANSLATION), "SLAT");
        Add(IsProcessorFeaturePresent(PF_NX_ENABLED), "NX");
        return f;
    }

    private const uint PF_NX_ENABLED = 12;
    private const uint PF_SECOND_LEVEL_ADDRESS_TRANSLATION = 20;
    private const uint PF_VIRT_FIRMWARE_ENABLED = 21;
    private const uint PF_RDRAND_INSTRUCTION_AVAILABLE = 28;

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessorFeaturePresent(uint feature);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);

    private const int RelationCache = 2;

    private static unsafe List<CacheInfo> ReadCaches()
    {
        uint length = 0;
        GetLogicalProcessorInformationEx(RelationCache, IntPtr.Zero, ref length);
        if (length == 0) return [];
        IntPtr buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformationEx(RelationCache, buffer, ref length)) return [];
            var found = new Dictionary<(int, string, long, int, int), int>();
            for (uint offset = 0; offset < length;)
            {
                byte* entry = (byte*)buffer + offset;
                int relationship = *(int*)entry;
                uint size = *(uint*)(entry + 4);
                if (size == 0) break;
                if (relationship == RelationCache)
                {
                    // CACHE_RELATIONSHIP: Level(1) Associativity(1) LineSize(2) CacheSize(4) Type(4)
                    byte* cache = entry + 8;
                    int level = cache[0];
                    int associativity = cache[1];
                    int line = *(ushort*)(cache + 2);
                    long bytes = *(uint*)(cache + 4);
                    string type = *(int*)(cache + 8) switch { 0 => "Unified", 1 => "Instruction", 2 => "Data", 3 => "Trace", _ => "Unknown" };
                    var key = (level, type, bytes, associativity, line);
                    found[key] = found.TryGetValue(key, out int n) ? n + 1 : 1;
                }
                offset += size;
            }
            return found.Select(p => new CacheInfo(p.Key.Item1, p.Key.Item2, p.Key.Item3, p.Value, p.Key.Item4, p.Key.Item5))
                .OrderBy(c => c.Level).ThenBy(c => c.Type).ToList();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    // ---- OS and security ----------------------------------------------------------------------------------------

    public static OsDetails ReadOs()
    {
        var os = new OsDetails();
        Try(() =>
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string build = key?.GetValue("CurrentBuild") as string ?? "";
            os.Name = key?.GetValue("ProductName") as string ?? "Windows";
            if (int.TryParse(build, out int b) && b >= 22000) os.Name = os.Name.Replace("Windows 10", "Windows 11");
            os.DisplayVersion = key?.GetValue("DisplayVersion") as string ?? "";
            os.Build = $"{build}.{key?.GetValue("UBR") ?? 0}";
            os.Edition = key?.GetValue("EditionID") as string ?? "";
            if (key?.GetValue("InstallDate") is int seconds)
                os.InstallDate = DateTimeOffset.FromUnixTimeSeconds((uint)seconds).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        });
        os.Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        os.LastBoot = (DateTime.Now - os.Uptime).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        os.Locale = CultureInfo.InstalledUICulture.Name;
        Try(() =>
        {
            using var searcher = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT AllocatedBaseSize FROM Win32_PageFileUsage");
            using var results = searcher.Get();
            foreach (ManagementBaseObject item in results)
                using (item) os.PageFileBytes += Convert.ToInt64(item["AllocatedBaseSize"] ?? 0, CultureInfo.InvariantCulture) << 20;
        });
        return os;
    }

    public static SecurityInfo ReadSecurity()
    {
        var s = new SecurityInfo { Elevated = Interop.ProcessInfo.IsElevated() };
        Try(() =>
        {
            s.FirmwareType = GetFirmwareType(out int type) ? type switch { 1 => "BIOS (Legacy)", 2 => "UEFI", _ => "Unknown" } : "";
        });
        Try(() =>
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            if (key?.GetValue("UEFISecureBootEnabled") is int v) s.SecureBoot = v == 1;
        });
        Try(() =>
        {
            using var searcher = new ManagementObjectSearcher(@"\\.\root\Microsoft\Windows\DeviceGuard",
                "SELECT VirtualizationBasedSecurityStatus, SecurityServicesRunning FROM Win32_DeviceGuard");
            using var results = searcher.Get();
            foreach (ManagementBaseObject item in results)
            {
                using (item)
                {
                    s.Vbs = Convert.ToInt32(item["VirtualizationBasedSecurityStatus"] ?? 0, CultureInfo.InvariantCulture) == 2;
                    s.Hvci = item["SecurityServicesRunning"] is uint[] running && running.Contains(2u);
                }
            }
        });
        Try(() =>
        {
            using var searcher = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT HypervisorPresent FROM Win32_ComputerSystem");
            using var results = searcher.Get();
            foreach (ManagementBaseObject item in results)
                using (item) s.HypervisorPresent = item["HypervisorPresent"] is bool b ? b : null;
        });
        return s;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFirmwareType(out int firmwareType);

    // ---- battery ----

    public sealed record BatteryInfo(string Name, long DesignedMWh, long FullChargeMWh, int? Cycles, int? ChargePercent)
    {
        /// <summary>The numbers are in a unit of its own (an uninterruptible power supply), not in mWh. Their ratio is right all the same.</summary>
        public bool Relative { get; init; }
        /// <summary>
        /// Lost capacity compared with the design capacity, 0..100; NaN when the battery does not tell it. A new one may hold some more than
        /// planned, but not half as much again. And after a hundred charges none holds exactly what was planned: it only repeats the plan.
        /// </summary>
        public double WearPercent => DesignedMWh <= 0 || FullChargeMWh <= 0 || FullChargeMWh > DesignedMWh * 1.5 || Cycles >= 100 && FullChargeMWh == DesignedMWh ? double.NaN
            : Math.Max(0, 100.0 * (1 - (double)FullChargeMWh / DesignedMWh));
    }

    /// <param name="Watts">What flows into the battery; negative when it drains.</param>
    public sealed record BatteryFlow(bool Plugged, double Watts)
    {
        /// <summary>Some watts back and forth are normal near the end of charging.</summary>
        public bool WeakCharger => Plugged && Watts <= -5;
        /// <summary>What is in it now; null when the battery does not tell.</summary>
        public long? RemainingMWh { get; init; }
        /// <summary>When everything goes on as at this moment.</summary>
        public double? HoursLeft => Watts <= -1 && RemainingMWh is > 0 and var left ? left / 1000.0 / -Watts : null;
    }

    public static bool HasBattery() => InventoryService.HasBattery();

    private static readonly Lazy<bool> Laptop = new(() => IsLaptop(Cases(), HasBattery()));
    /// <summary>A PC that is carried around. The case does not change while Windows runs, so it is asked once.</summary>
    public static bool IsLaptop() => Laptop.Value;

    /// <summary>
    /// The kind of case the maker has written into the BIOS comes first: an uninterruptible power supply looks like a battery, and a desktop was
    /// taken for a laptop. Not reliable where the maker left "other" or "unknown" (then the battery decides), where a laptop calls itself a
    /// desktop, and in small PCs built from laptop boards that call themselves a notebook.
    /// </summary>
    internal static bool IsLaptop(IReadOnlyCollection<int> cases, bool battery) =>
        cases.Any(c => c is 8 or 9 or 10 or 14 or 30 or 31 or 32) || battery && !cases.Any(c => c is 3 or 4 or 5 or 6 or 7 or 13 or 15 or 16 or 17 or 23 or 24 or 35 or 36);

    private static int[] Cases()
    {
        try
        {
            using var search = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT ChassisTypes FROM Win32_SystemEnclosure");
            using var all = search.Get();
            return [.. all.Cast<ManagementBaseObject>().SelectMany(o => o["ChassisTypes"] as ushort[] ?? []).Select(c => c & 0x7F)];
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// Plugged in and neither charging nor full: the maker's program or Windows stops there to spare the battery. People take it for a
    /// fault (superuser.com/questions/276578). Null when it is not so; with two batteries one always waits for the other.
    /// </summary>
    public static int? HeldAt(IReadOnlyList<BatteryInfo> batteries, BatteryFlow? flow) =>
        flow is { Plugged: true, Watts: > -1 and < 1 } && batteries is [{ ChargePercent: >= 50 and <= 90 and var charge }] ? charge : null;

    /// <summary>A fast laptop takes some seconds from its battery at every peak of work. Weak is only a charger that is still too weak a little later.</summary>
    public static BatteryFlow? ReadSteadyFlow()
    {
        var flow = ReadFlow();
        if (flow is not { WeakCharger: true }) return flow;
        Thread.Sleep(8000);
        return ReadFlow() ?? flow;
    }

    /// <summary>All batteries together at this moment; null when there is none or it does not tell.</summary>
    public static BatteryFlow? ReadFlow()
    {
        BatteryFlow? flow = null;
        Try(() =>
        {
            using var s = new ManagementObjectSearcher(@"\\.\root\wmi", "SELECT PowerOnline, ChargeRate, DischargeRate, RemainingCapacity FROM BatteryStatus WHERE Active=TRUE");
            using var c = s.Get();
            var all = new List<(bool, long, long)>();
            long left = 0;
            foreach (ManagementBaseObject o in c)
                using (o) { left += Convert.ToInt64(o["RemainingCapacity"] ?? 0L, CultureInfo.InvariantCulture); all.Add((o["PowerOnline"] is true, Convert.ToInt64(o["ChargeRate"] ?? 0L, CultureInfo.InvariantCulture), Convert.ToInt64(o["DischargeRate"] ?? 0L, CultureInfo.InvariantCulture))); }
            flow = FlowOf(all) is { } f ? f with { RemainingMWh = left is > 0 and < 1_000_000 ? left : null } : null;
        });
        return flow;
    }

    /// <summary>In milliwatts. What a battery does not know it reports as 0x80000000.</summary>
    internal static BatteryFlow? FlowOf(IReadOnlyList<(bool Plugged, long In, long Out)> all)
    {
        static bool Known(long rate) => rate is >= 0 and < 1_000_000;
        return all.Count == 0 || all.Any(b => !Known(b.In) || !Known(b.Out)) ? null : new(all.Any(b => b.Plugged), all.Sum(b => b.In - b.Out) / 1000.0);
    }

    /// <summary>What one battery tells of itself. The instance is only used to put the answers together and goes nowhere else.</summary>
    internal sealed record BatteryRaw(string Instance, string Name, long Designed, long Capabilities);

    public static List<BatteryInfo> ReadBatteries()
    {
        var list = new List<BatteryInfo>();
        Try(() =>
        {
            static List<T> Ask<T>(string scope, string query, Func<ManagementBaseObject, T> read)
            {
                var all = new List<T>();
                try
                {
                    using var s = new ManagementObjectSearcher(scope, query);
                    using var c = s.Get();
                    foreach (ManagementBaseObject o in c) using (o) all.Add(read(o));
                }
                catch (ManagementException) { /* not every battery answers every question */ }
                return all;
            }
            const string wmi = @"\\.\root\wmi";
            static long Number(object? v) => v is null ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
            Dictionary<string, long> By(string query, string field)
            {
                var d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                foreach (var (id, v) in Ask(wmi, query, o => (o["InstanceName"]?.ToString() ?? "", Number(o[field])))) d[id] = v;
                return d;
            }
            list = BatteriesOf(Ask(wmi, "SELECT InstanceName, DeviceName, DesignedCapacity, Capabilities FROM BatteryStaticData", o => new BatteryRaw(o["InstanceName"]?.ToString() ?? "", (o["DeviceName"]?.ToString() ?? "").Trim(), Number(o["DesignedCapacity"]), Number(o["Capabilities"]))),
                By("SELECT InstanceName, FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity"), By("SELECT InstanceName, CycleCount FROM BatteryCycleCount", "CycleCount"), By("SELECT InstanceName, RemainingCapacity FROM BatteryStatus", "RemainingCapacity"),
                Ask(@"\\.\root\cimv2", "SELECT Name, EstimatedChargeRemaining FROM Win32_Battery", o => ((o["Name"]?.ToString() ?? "").Trim(), o["EstimatedChargeRemaining"] is { } p ? Convert.ToInt32(p, CultureInfo.InvariantCulture) : (int?)null)));
        });
        return list;
    }

    /// <summary>
    /// Puts the answers together by the battery they belong to. They came by their order before, and when one of two batteries did not know
    /// its cycles or capacity, it got those of the other.
    /// </summary>
    internal static List<BatteryInfo> BatteriesOf(IReadOnlyList<BatteryRaw> told, IReadOnlyDictionary<string, long> full, IReadOnlyDictionary<string, long> cycles, IReadOnlyDictionary<string, long> left, IReadOnlyList<(string Name, int? Charge)> windows)
    {
        // "Not known" is 0xFFFFFFFF; as a number it made every battery 100 % worn. No laptop may hold more than 1000 Wh.
        static long Known(long mWh) => mWh is > 0 and < 1_000_000 ? mWh : 0;
        if (told.Count == 0) return [.. windows.Select(w => new BatteryInfo(w.Name.Length > 0 ? w.Name : "Battery", 0, 0, null, w.Charge))];
        return [.. told.Select(b =>
        {
            long now = Known(full.GetValueOrDefault(b.Instance)), rest = Known(left.GetValueOrDefault(b.Instance));
            int? charge = told.Count == 1 && windows.Count == 1 ? windows[0].Charge : now > 0 && rest > 0 && rest <= now * 1.1 ? (int)Math.Min(100, Math.Round(100.0 * rest / now)) : null;
            string name = b.Name.Length > 0 ? b.Name : told.Count == 1 && windows.Count == 1 && windows[0].Name.Length > 0 ? windows[0].Name : "Battery";
            return new BatteryInfo(name, Known(b.Designed), now, cycles.GetValueOrDefault(b.Instance) is > 0 and < 20_000 and var n ? (int)n : null, charge) { Relative = (b.Capabilities & 0x40000000) != 0 };
        })];
    }

    // ---- devices ------------------------------------------------------------------------------------------------

    /// <summary>Peripheral devices by category, names only.</summary>
    public static List<DeviceRow> ReadDevices()
    {
        var rows = new List<DeviceRow>();
        Query(rows, "Display", "SELECT Name, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController", item =>
        {
            var w = item["CurrentHorizontalResolution"];
            return w is null ? "" : $"{w}×{item["CurrentVerticalResolution"]} @ {item["CurrentRefreshRate"]} Hz";
        });
        Query(rows, "Monitor", "SELECT Name FROM Win32_DesktopMonitor", _ => "");
        Query(rows, "Audio", "SELECT Name, Manufacturer FROM Win32_SoundDevice", item => item["Manufacturer"]?.ToString() ?? "");
        // Network adapters: physical adapters by name only. MAC and IP addresses are never read.
        Query(rows, "Network", "SELECT Name, Speed, NetConnectionStatus FROM Win32_NetworkAdapter WHERE PhysicalAdapter = TRUE", item =>
        {
            string status = Convert.ToInt32(item["NetConnectionStatus"] ?? -1, CultureInfo.InvariantCulture) switch { 2 => "connected", 7 => "disconnected", 0 => "disconnected", _ => "" };
            long speed = item["Speed"] is null ? 0 : Convert.ToInt64(item["Speed"], CultureInfo.InvariantCulture);
            return speed > 0 && speed < long.MaxValue / 2 ? $"{speed / 1_000_000} Mbit/s, {status}".TrimEnd(',', ' ') : status;
        });
        Query(rows, "USB controller", "SELECT Name FROM Win32_USBController", _ => "");
        Query(rows, "Storage controller", "SELECT Name FROM Win32_SCSIController", _ => "");
        Query(rows, "Storage controller", "SELECT Name FROM Win32_IDEController", _ => "");
        Query(rows, "Keyboard", "SELECT Description FROM Win32_Keyboard", _ => "", nameProperty: "Description");
        Query(rows, "Pointing device", "SELECT Name, Manufacturer FROM Win32_PointingDevice", item => item["Manufacturer"]?.ToString() ?? "");
        Query(rows, "Printer", "SELECT Name, Local FROM Win32_Printer", item => item["Local"] is true ? "local" : "network");
        Query(rows, "Battery", "SELECT Name, EstimatedChargeRemaining, DesignVoltage FROM Win32_Battery", item => item["EstimatedChargeRemaining"] is null ? "" : $"{item["EstimatedChargeRemaining"]} %");
        return rows.Where(r => r.Name.Length > 0).Distinct().ToList();
    }

    private static void Query(List<DeviceRow> rows, string category, string wql, Func<ManagementBaseObject, string> detail, string nameProperty = "Name")
    {
        Try(() =>
        {
            using var searcher = new ManagementObjectSearcher(@"\\.\root\cimv2", wql);
            using var results = searcher.Get();
            foreach (ManagementBaseObject item in results)
            {
                using (item)
                {
                    string name = (item[nameProperty]?.ToString() ?? "").Trim();
                    string extra = "";
                    try { extra = detail(item).Trim(); } catch (Exception) { /* optional detail */ }
                    rows.Add(new DeviceRow(category, name, extra));
                }
            }
        });
    }

    // ---- recent Windows events ----------------------------------------------------------------------------------

    /// <summary>Hardware-related System log events of the last days, grouped by kind.</summary>
    public static List<(string RuleId, int Count, DateTime LastUtc)> RecentHardwareEvents(int days = 14)
    {
        var to = DateTime.UtcNow;
        var from = to.AddDays(-days);
        long fromMs = new DateTimeOffset(from).ToUnixTimeMilliseconds(), toMs = new DateTimeOffset(to).ToUnixTimeMilliseconds();
        var events = SystemEventCollector.Collect([fromMs, toMs], [0, toMs - fromMs], maxEvents: 2000);
        return events.GroupBy(e => e.RuleId)
            .Select(g => (g.Key, g.Count(), DateTimeOffset.FromUnixTimeMilliseconds(fromMs + g.Max(e => e.StartMs)).UtcDateTime))
            .OrderByDescending(x => x.Item3).ToList();
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception) { /* a missing section stays empty; nothing here is required */ }
    }
}
