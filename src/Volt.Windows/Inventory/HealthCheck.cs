using System.Globalization;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Volt.Core.Model;

namespace Volt.Windows.Inventory;

public enum HealthLevel { Ok = 0, Info = 1, Warning = 2, Problem = 3, NotChecked = 4 }

/// <summary>One finding. Texts are produced by the UI from <see cref="Key"/> ("health.&lt;key&gt;.*") and <see cref="Args"/>.</summary>
public sealed record HealthItem(string Area, string Key, HealthLevel Level, params string[] Args);

/// <summary>
/// Configuration checks that need no load: memory speed versus the module rating, channel population, GPU PCIe
/// link width, hardware-accelerated GPU scheduling, Game Mode, power plan, free space, page file, device problems,
/// disk health and uptime. Only facts that Windows reports are used; nothing is changed.
/// </summary>
public static class HealthCheck
{
    public static List<HealthItem> Run(ConfigSnapshot snapshot, IReadOnlyList<DriverEntry>? drivers = null, IReadOnlyList<(string Disk, int Health)>? diskHealth = null)
    {
        var items = new List<HealthItem>();
        void Try(Action a) { try { a(); } catch (Exception) { /* a check that cannot run is simply not shown */ } }
        Try(() => Memory(snapshot, items));
        Try(() => GpuLink(items));
        Try(() => Graphics(items));
        Try(() => Power(snapshot, items));
        Try(() => Storage(items, diskHealth));
        Try(() => PageFile(items));
        Try(() => Devices(items, drivers));
        Try(() => Uptime(items));
        Try(() => PendingReboot(items, RebootReasons()));
        Try(() => Boot(items, BootPerformance.Read()));
        // Checks from other assemblies (for example graphics features that need Direct3D 12).
        foreach (var extra in ExtraChecks) Try(() => items.AddRange(extra()));
        Try(() => GpuDriverAge(snapshot, items));
        Try(() => DisplayRefresh(Displays.Read(), items));
        return items;
    }

    private static readonly Regex SpeedInPart = new(@"(?<!\d)(2133|2400|2666|2667|2800|2933|3000|3200|3333|3466|3600|3733|3800|4000|4133|4266|4400|4600|4800|5200|5600|6000|6200|6400|6600|6800|7000|7200|7600|8000|8200|8400)", RegexOptions.Compiled);

    /// <summary>Rated speed written in common part numbers (F4-3600C16, CMK16GX4M2B3200C16, AX4U320016G16A, KF436C17...).</summary>
    public static int? RatedSpeedFromPart(string part)
    {
        if (string.IsNullOrWhiteSpace(part)) return null;
        var m = SpeedInPart.Match(part);
        if (m.Success) return int.Parse(m.Value, CultureInfo.InvariantCulture);
        // Kingston FURY style: KF436C17 = DDR4-3600, KF548C38 = DDR5-4800, KF560C36 = DDR5-6000
        var k = Regex.Match(part, @"^KF(\d)(\d{2})C", RegexOptions.IgnoreCase);
        if (k.Success) return int.Parse(k.Groups[2].Value, CultureInfo.InvariantCulture) * 100;
        return null;
    }

    internal static void Memory(ConfigSnapshot s, List<HealthItem> items)
    {
        var modules = s.RamModules;
        if (modules.Count == 0) { items.Add(new("memory", "ram.unknown", HealthLevel.NotChecked)); return; }
        int configured = modules.Where(m => m.ConfiguredSpeed > 0).Select(m => m.ConfiguredSpeed).DefaultIfEmpty(0).Min();
        var rated = modules.Select(m => RatedSpeedFromPart(m.PartNumber)).Where(r => r is not null).Select(r => r!.Value).ToList();
        if (configured > 0 && rated.Count > 0)
        {
            int ratedMin = rated.Min();
            if (configured < ratedMin * 0.95)
                items.Add(new("memory", "ram.slow", HealthLevel.Warning, configured.ToString(CultureInfo.InvariantCulture), ratedMin.ToString(CultureInfo.InvariantCulture)));
            else
                items.Add(new("memory", "ram.speed", HealthLevel.Ok, configured.ToString(CultureInfo.InvariantCulture)));
        }
        else if (configured > 0)
        {
            items.Add(new("memory", "ram.speedUnknownRating", HealthLevel.Info, configured.ToString(CultureInfo.InvariantCulture)));
        }

        // Channel letters from slot names like DIMM_A1 / ChannelB-DIMM0 / "Controller0-ChannelA".
        var channels = modules.Select(m => Regex.Match(m.Slot, @"(?:DIMM[_ ]?|Channel[ ]?|CH)([A-H])", RegexOptions.IgnoreCase))
            .Where(x => x.Success).Select(x => x.Groups[1].Value.ToUpperInvariant()).Distinct().ToList();
        if (modules.Count == 1)
            items.Add(new("memory", "ram.single", HealthLevel.Warning));
        else if (channels.Count == 1 && modules.Count >= 2)
            items.Add(new("memory", "ram.sameChannel", HealthLevel.Warning, channels[0]));
        else if (channels.Count >= 2)
            items.Add(new("memory", "ram.dual", HealthLevel.Ok, channels.Count.ToString(CultureInfo.InvariantCulture)));

        if (modules.Select(m => m.CapacityBytes).Distinct().Count() > 1 || modules.Select(m => m.PartNumber).Distinct().Count() > 1)
            items.Add(new("memory", "ram.mixed", HealthLevel.Info, string.Join(" + ", modules.Select(m => $"{m.CapacityBytes >> 30} GB"))));
    }

    private static void GpuLink(List<HealthItem> items)
    {
        using var searcher = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT Name, PNPDeviceID FROM Win32_VideoController");
        using var results = searcher.Get();
        foreach (ManagementBaseObject item in results)
        {
            using (item)
            {
                string name = item["Name"]?.ToString() ?? "";
                var link = PciLink.Read(item["PNPDeviceID"]?.ToString() ?? "");
                if (link is null) continue;
                string current = $"{PciLinkInfo.Generation(link.CurrentSpeed)} x{link.CurrentWidth}";
                string max = $"{PciLinkInfo.Generation(link.MaxSpeed)} x{link.MaxWidth}";
                if (link.BehindInternalSwitch)
                    items.Add(new("graphics", "pcie.internal", HealthLevel.Info, name, current));
                else if (link.CurrentWidth < link.MaxWidth)
                    items.Add(new("graphics", "pcie.narrow", HealthLevel.Warning, name, current, max));
                else if (link.CurrentSpeed < link.MaxSpeed)
                    // GPUs lower the link speed at idle to save power; only the width is a reliable sign of a problem.
                    items.Add(new("graphics", "pcie.idle", HealthLevel.Info, name, current, max));
                else
                    items.Add(new("graphics", "pcie.ok", HealthLevel.Ok, name, current));
            }
        }
    }

    private static void Graphics(List<HealthItem> items)
    {
        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers"))
        {
            if (key?.GetValue("HwSchMode") is int hags)
                items.Add(new("graphics", hags == 2 ? "hags.on" : "hags.off", HealthLevel.Info));
        }
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar"))
        {
            bool on = key?.GetValue("AutoGameModeEnabled") is not int v || v != 0;
            items.Add(new("graphics", on ? "gamemode.on" : "gamemode.off", on ? HealthLevel.Ok : HealthLevel.Info));
        }
    }

    private static void Power(ConfigSnapshot s, List<HealthItem> items)
    {
        string plan = s.Conditions.PowerPlan;
        if (plan.Length == 0) return;
        bool saver = plan.Contains("a1841308-3541-4fab-bc81-f71556f20b4a", StringComparison.OrdinalIgnoreCase)
                     || plan.Contains("saver", StringComparison.OrdinalIgnoreCase) || plan.Contains("Экономия", StringComparison.OrdinalIgnoreCase)
                     || plan.Contains("power saving overlay", StringComparison.OrdinalIgnoreCase);
        if (saver && s.Conditions.OnAcPower != false)
            items.Add(new("power", "power.saver", HealthLevel.Warning, plan));
        else
            items.Add(new("power", "power.plan", HealthLevel.Ok, plan));
        if (s.Conditions.OnAcPower == false) items.Add(new("power", "power.battery", HealthLevel.Info));
    }

    private static void Storage(List<HealthItem> items, IReadOnlyList<(string Disk, int Health)>? diskHealth)
    {
        string system = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var drive = new DriveInfo(system);
        double freeShare = (double)drive.AvailableFreeSpace / drive.TotalSize;
        string free = $"{drive.AvailableFreeSpace / (1024.0 * 1024 * 1024):0.#} GB";
        items.Add(freeShare < 0.10
            ? new("storage", "disk.lowSpace", HealthLevel.Warning, system.TrimEnd('\\'), free, $"{freeShare * 100:0}")
            : new("storage", "disk.space", HealthLevel.Ok, system.TrimEnd('\\'), free));
        if (diskHealth is null) return;
        foreach (var (disk, health) in diskHealth)
        {
            if (health == 1) items.Add(new("storage", "disk.warning", HealthLevel.Warning, disk));
            else if (health == 2) items.Add(new("storage", "disk.unhealthy", HealthLevel.Problem, disk));
        }
        if (diskHealth.Count > 0 && diskHealth.All(d => d.Health == 0))
            items.Add(new("storage", "disk.healthy", HealthLevel.Ok, diskHealth.Count.ToString(CultureInfo.InvariantCulture)));
    }

    private static void PageFile(List<HealthItem> items)
    {
        using var searcher = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem");
        using var results = searcher.Get();
        bool automatic = results.Cast<ManagementBaseObject>().Any(o => o["AutomaticManagedPagefile"] is true);
        using var files = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT Name FROM Win32_PageFileUsage");
        using var fileResults = files.Get();
        int count = fileResults.Count;
        // InitialSize = MaximumSize = 0 means "system managed size" on that drive.
        using var settings = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT InitialSize, MaximumSize FROM Win32_PageFileSetting");
        using var settingResults = settings.Get();
        bool systemSized = settingResults.Cast<ManagementBaseObject>().All(o => Convert.ToUInt32(o["InitialSize"] ?? 0u) == 0 && Convert.ToUInt32(o["MaximumSize"] ?? 0u) == 0);
        if (count == 0 && !automatic) items.Add(new("memory", "pagefile.off", HealthLevel.Warning));
        else items.Add(new("memory", automatic || systemSized ? "pagefile.auto" : "pagefile.manual", HealthLevel.Ok));
    }

    private static void Devices(List<HealthItem> items, IReadOnlyList<DriverEntry>? drivers)
    {
        if (drivers is null) return;
        int problems = drivers.Count(d => d.HasProblem && d.ProblemCode != 22);
        int disabled = drivers.Count(d => d.ProblemCode == 22);
        if (problems > 0) items.Add(new("devices", "devices.problems", HealthLevel.Warning, problems.ToString(CultureInfo.InvariantCulture)));
        else items.Add(new("devices", "devices.ok", HealthLevel.Ok));
        if (disabled > 0) items.Add(new("devices", "devices.disabled", HealthLevel.Info, disabled.ToString(CultureInfo.InvariantCulture)));
        int unsigned = drivers.Count(d => !d.Signed);
        if (unsigned > 0) items.Add(new("devices", "devices.unsigned", HealthLevel.Info, unsigned.ToString(CultureInfo.InvariantCulture)));
    }

    private static void Uptime(List<HealthItem> items)
    {
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (up.TotalDays >= 14) items.Add(new("system", "uptime.long", HealthLevel.Info, ((int)up.TotalDays).ToString(CultureInfo.InvariantCulture)));
    }

    internal static void DisplayRefresh(IEnumerable<DisplayInfo> displays, List<HealthItem> items)
    {
        foreach (var d in displays)
        {
            string current = d.Current.RefreshHz.ToString(CultureInfo.InvariantCulture), max = d.MaxRefreshAtCurrent.ToString(CultureInfo.InvariantCulture);
            if (d.BelowMaxRefresh)
                items.Add(new("graphics", "display.lowRefresh", HealthLevel.Warning, d.Name, current, max));
            else
                items.Add(new("graphics", "display.ok", HealthLevel.Ok, d.Name, $"{d.Current.Width}×{d.Current.Height}", current));
        }
    }

    /// <summary>
    /// Reliable "restart needed" flags only: Windows Update and component servicing. PendingFileRenameOperations is
    /// deliberately ignored — many programs leave entries there permanently.
    /// </summary>
    public static List<Func<IEnumerable<HealthItem>>> ExtraChecks { get; } = [];

    /// <summary>Median of the last five boots; the programs Windows blamed most often for slowing them.</summary>
    internal static void Boot(List<HealthItem> items, (List<BootRecord> Boots, List<BootDegrader> Degraders)? data)
    {
        if (data is not { } d) { items.Add(new("system", "boot.needsAdmin", HealthLevel.NotChecked)); return; }
        var recent = d.Boots.Where(b => double.IsFinite(b.MainPathSeconds)).Take(5).ToList();
        if (recent.Count == 0) return;
        static double Median(IEnumerable<double> v) { var s = v.Order().ToArray(); return s[s.Length / 2]; }
        double main = Median(recent.Select(b => b.MainPathSeconds)), post = Median(recent.Select(b => double.IsFinite(b.PostBootSeconds) ? b.PostBootSeconds : 0));
        string culprits = string.Join(", ", d.Degraders.Take(3).Select(x => $"{x.Name} ×{x.Boots}, ≤ {x.WorstSeconds.ToString("0", CultureInfo.InvariantCulture)}"));
        bool slow = main > BootPerformance.SlowMainPath || post > BootPerformance.SlowPostBoot;
        items.Add(new("system", slow ? "boot.slow" : "boot.ok", slow ? HealthLevel.Warning : HealthLevel.Ok,
            main.ToString("0", CultureInfo.InvariantCulture), post.ToString("0", CultureInfo.InvariantCulture), culprits.Length > 0 ? culprits : "—"));
    }

    public static List<string> RebootReasons()
    {
        var reasons = new List<string>();
        using var hklm = Microsoft.Win32.Registry.LocalMachine;
        if (hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired") is { } wu) { wu.Dispose(); reasons.Add("update"); }
        if (hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending") is { } cbs) { cbs.Dispose(); reasons.Add("servicing"); }
        return reasons;
    }

    internal static void PendingReboot(List<HealthItem> items, List<string> reasons)
    {
        if (reasons.Count > 0) items.Add(new("system", "reboot.pending", HealthLevel.Warning, string.Join(", ", reasons)));
        else items.Add(new("system", "reboot.none", HealthLevel.Ok));
    }

    private static void GpuDriverAge(ConfigSnapshot s, List<HealthItem> items)
    {
        foreach (var g in s.Gpus)
        {
            if (!DateTime.TryParse(g.DriverDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)) continue;
            int days = (int)(DateTime.UtcNow - date).TotalDays;
            if (days > 365) items.Add(new("graphics", "gpudriver.old", HealthLevel.Info, g.Name, g.DriverDate, (days / 30).ToString(CultureInfo.InvariantCulture)));
            else items.Add(new("graphics", "gpudriver.recent", HealthLevel.Ok, g.Name, g.DriverVersion, g.DriverDate));
        }
    }
}
