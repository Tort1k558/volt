using System.Globalization;
using System.Management;
using Microsoft.Win32;
using Volt.Core.Localization;
using Volt.Core.Model;

namespace Volt.Windows.Inventory;

public enum HealthLevel { Ok = 0, Info = 1, Warning = 2, Problem = 3, NotChecked = 4 }

/// <summary>One finding. Texts are produced by the UI from <see cref="Key"/> ("health.&lt;key&gt;.*") and <see cref="Args"/>.</summary>
public sealed record HealthItem(string Area, string Key, HealthLevel Level, params string[] Args)
{
    /// <summary>Why a drive is judged this way.</summary>
    public IReadOnlyList<DiskReason> Reasons { get; init; } = [];
    /// <summary>Which of several equal parts is meant: "disk:0", "display:1"; "" when the texts tell enough.</summary>
    public string Subject { get; init; } = "";
    /// <summary>Other findings that may have the same cause.</summary>
    public IReadOnlyList<HealthItem> Related { get; init; } = [];
}

/// <summary>
/// Configuration checks that need no load: memory speed versus the module rating, channel population, GPU PCIe
/// link width, hardware-accelerated GPU scheduling, Game Mode, power plan, free space, page file, device problems,
/// disk health and uptime. Only facts that Windows reports are used; nothing is changed.
/// </summary>
public static partial class HealthCheck
{
    /// <param name="Name">What is looked at, as in "health.check.&lt;name&gt;": told when it could not be.</param>
    internal sealed record Step(string Name, string Area, Action<List<HealthItem>> Ask);

    /// <summary>How long each check of the last run took, for trials.</summary>
    public static IReadOnlyList<(string Name, double Seconds)> LastTimes { get; private set; } = [];

    /// <summary>Names of checks as an argument; the window puts them into words.</summary>
    public static string Named(params string[] checks) => "check:" + string.Join(',', checks);
    public static string[] NamesIn(string argument) => argument.StartsWith("check:", StringComparison.Ordinal) ? argument[6..].Split(',') : [];

    public static List<HealthItem> Run(ConfigSnapshot snapshot, IReadOnlyList<DriverEntry>? drivers = null, IReadOnlyList<DiskDetail>? disks = null, IEnumerable<HealthItem>? extra = null) =>
        HealthOrder.Finish(Ask(snapshot, drivers, disks).Items.Concat(extra ?? []), Interop.ProcessInfo.IsElevated());

    /// <summary>The answers as they come, for somebody who adds more before <see cref="HealthOrder"/> makes one list of them.</summary>
    public static HealthRound Ask(ConfigSnapshot snapshot, IReadOnlyList<DriverEntry>? drivers = null, IReadOnlyList<DiskDetail>? disks = null)
    {
        // Two dozen questions that have nothing to do with each other: they are asked together and answered in the order written here.
        var steps = new List<Step>();
        // A check that cannot run is said so: "no problems found" must not mean "not looked at".
        void Try(string name, string area, Action<List<HealthItem>> a) => steps.Add(new(name, area, a));
        Try("memory", "memory", items => Memory(snapshot, items, BlueScreens(), ExtendedInventory.IsLaptop()));
        Try("cards", "graphics", items => items.AddRange(CardLinks(snapshot.Gpus, PciLink.Read)));
        Try("graphics", "graphics", items => Graphics(items));
        Try("power", "power", items => Power(snapshot, items));
        steps.AddRange(DriveSteps(() => disks ?? DiskDetails.Read()));
        Try("readonly", "storage", items => Protected(items, WriteProtection.Read()));
        Try("usb", "devices", items => Restless(items, UsbWatch.Current?.Flapping() ?? [], UsbWatch.Current?.SinceUtc ?? DateTime.UtcNow, UsbWatch.Latest()));
        Try("usb", "storage", items => SlowUsb(items, UsbLink.SlowDrives().Select(d => d.Model)));
        Try("pagefile", "memory", items => PageFile(items));
        Try("shortage", "memory", items => { Crashes.CrashAnalyzer.MustRead("System"); Shortage(items, Crashes.MemoryShortages.Report(Crashes.MemoryShortages.Read(Crashes.MemoryShortages.RecentDays), DateTime.UtcNow, Crashes.MemoryShortages.LimitNow())); });
        Try("kernel", "memory", items => Hoard(items, KernelMemory.Find()));
        Try("devices", "devices", items => Devices(items, drivers ?? DriverInventory.Read()));
        Try("print", "devices", items => Printing(items, PrintCheck.Read()));
        Try("crash", "crashes", items =>
        {
            if (!Logged(items, () => Crashes.CrashAnalyzer.MustRead("System"))) return;
            Stopped(items,
            // Off by the button or while shutting down has a reason of its own; these two have none.
            Crashes.StopHistory.Read(7).Stops.Count(s => s.Kind is "restart" or "power" or "hung" or "heat"),
            Crashes.CrashAnalyzer.Read(30).Count,
            Crashes.AppCrashes.Read(30).Count(c => Crashes.AppCrashes.KindOf(c.Module) == "gpu"), Crashes.CrashAnalyzer.LogBegins());
            Crashes.CrashAnalyzer.MustRead("Application"); // last: what was found before an error stays
        });
        Try("crash", "crashes", items => Repeated(items, Crashes.AppCrashes.Read(RepeatedDays)));
        Try("wake", "power", items => Woken(items, WakeUps.Judge(WakeUps.Read())));
        Try("battery", "power", items => Battery(items, ExtendedInventory.ReadBatteries(), ExtendedInventory.ReadSteadyFlow(), ExtendedInventory.HasBattery() ? BatteryReport.Read() : null));
        Try("awake", "power", items => Awake(items, StayAwake.Now()));
        Try("uptime", "system", items => Uptime(items));
        Try("restart", "system", items => PendingReboot(items, RebootReasons()));
        Try("update", "system", items => Updates(items, UpdateFailures.Judge(UpdateFailures.Read(), DateTime.UtcNow)));
        Try("boot", "system", items => Firmware(items, BootPerformance.FirmwareSeconds()));
        Try("boot", "system", items => Boot(items, BootPerformance.Read()));
        Try("shutdown", "system", items => Shutdown(items, ShutdownPerformance.Read(), ShutdownPerformance.WipesPageFile()));
        // Checks from other assemblies (for example graphics features that need Direct3D 12).
        foreach (var more in ExtraChecks) Try("features", "graphics", items => items.AddRange(more()));
        Try("cards", "graphics", items => GpuDriverAge(snapshot, items));
        Try("display", "graphics", items => DisplayRefresh(Displays.Read(), items, snapshot.Conditions.OnAcPower == false));
        var all = AskRound(steps);
        // Alone, because the others would slow it down. From the battery a laptop may save as much as it likes.
        if (snapshot.Conditions.OnAcPower != false) all.With(AskRound([new("pace", "power", items => Pace(items, ProcessorPace.MeasureGHz(), ProcessorPace.RatedGHz()))], LastTimes));
        return all;
    }

    /// <summary>
    /// Three checks instead of one: free space and what Windows has written down need no answer of the drives, and were missing together
    /// with everything else when one of them hung.
    /// </summary>
    /// <param name="read">Asks the drives themselves.</param>
    internal static List<Step> DriveSteps(Func<IReadOnlyList<DiskDetail>> read, TimeSpan? wait = null)
    {
        var listed = new TaskCompletionSource<IReadOnlyList<DiskDetail>?>();
        return
        [
            new("space", "storage", items =>
            {
                string system = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
                var drive = new DriveInfo(system);
                Space(items, system.TrimEnd('\\'), drive.AvailableFreeSpace, drive.TotalSize);
            }),
            new("drives", "storage", items =>
            {
                IReadOnlyList<DiskDetail>? disks = null;
                try { disks = read(); } finally { listed.TrySetResult(disks); }
                Storage(items, disks);
                Links(items, disks);
                RoundSize(items, disks);
            }),
            new("disklog", "storage", items =>
            {
                var retries = DiskErrors.ReadRetries(30, strict: true);
                var errors = DiskErrors.Read(DiskErrorDays, strict: true);
                if (retries.Count < DiskErrors.ManyRetries && errors.Count == 0) return;
                // The drives themselves know their letters. When they do not answer, the notes of Windows have to do.
                var disks = !Hangs("drives") && listed.Task.Wait(wait ?? TimeSpan.FromSeconds(10)) ? listed.Task.Result : null;
                var seen = DiskErrors.Seen();
                var connected = disks is null ? DiskErrors.Connected(seen, DiskErrors.Present()) : DiskErrors.Now(disks);
                if (retries.Count >= DiskErrors.ManyRetries) Retried(items, DiskErrors.Retried(retries, seen, connected), disks);
                Logged(items, DiskErrors.OfConnected(errors, seen, connected), disks);
                // Silence would look like "no errors". A drive that was pulled out logs them as well, so it is no warning either.
                if (DiskErrors.Unassigned(errors, seen) is >= 2 and var unknown) items.Add(new("storage", "disk.logged.unknown", HealthLevel.NotChecked, unknown.ToString(CultureInfo.InvariantCulture)));
            }),
        ];
    }

    /// <summary>
    /// A check that ends with an error has still found what it found before that, and its earlier warnings are not taken back by an
    /// error: a dying drive may just as well throw as hang.
    /// </summary>
    private static List<HealthItem> Answer(Step step, (System.Reflection.MethodInfo, int) key)
    {
        var found = new List<HealthItem>();
        try { step.Ask(found); return Known[key] = found; }
        catch (Exception)
        {
            found = [.. Warned(key).Where(k => !found.Exists(f => SameMatter(f, k))), .. found];
            Known[key] = found;
            return [.. found, new(step.Area, "failed", HealthLevel.NotChecked, Named(step.Name))];
        }
    }

    private static IEnumerable<HealthItem> Warned((System.Reflection.MethodInfo, int) key) => Known.TryGetValue(key, out var known) ? known.Where(k => k.Level is HealthLevel.Warning or HealthLevel.Problem) : [];
    /// <summary>The same number and, for drives, the same model: a warning that was kept may be about the one that had this number before.</summary>
    internal static bool SamePart(HealthItem a, HealthItem b) => a.Subject == b.Subject && (!a.Subject.StartsWith("disk:", StringComparison.Ordinal) || a.Args.Length == 0 || b.Args.Length == 0 || ModelIn(a.Args[0]).Equals(ModelIn(b.Args[0]), StringComparison.OrdinalIgnoreCase));
    /// <summary>Without the letters or the number that <see cref="NameOf(DiskDetail, IReadOnlyList{DiskDetail})"/> puts behind equal models.</summary>
    private static string ModelIn(string name) => Apart().Replace(name, "").Trim();
    [System.Text.RegularExpressions.GeneratedRegex(@" \((#-?\d+|[A-Z]:( [A-Z]:)*)\)$")] private static partial System.Text.RegularExpressions.Regex Apart();

    /// <summary>"Errors" that have become "may fail" are one matter; the health of a drive and its connection are two.</summary>
    private static bool SameMatter(HealthItem a, HealthItem b) => a.Subject.Length > 0 && b.Subject.Length > 0 ? SamePart(a, b) && a.Key.Split('.')[0] == b.Key.Split('.')[0]
        : a.Key == b.Key && a.Args.FirstOrDefault() == b.Args.FirstOrDefault();

    /// <summary>A hard disk that sleeps may need fifteen seconds, and Windows soon after a start nearly thirty. Whoever takes longer hangs, or comes later.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(35);
    /// <summary>Checks that have not come back. They are not asked once more, or every look would leave another thread behind.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(System.Reflection.MethodInfo, int), (string Name, Task<List<HealthItem>> Work)> Hanging = new();
    private static bool Hangs(string name) => Hanging.Values.Any(h => h.Name == name && !h.Work.IsCompleted);

    /// <summary>
    /// What each check has answered last. A drive that fails is the very one that stops answering, and its finding must not disappear
    /// from Home at that moment.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(System.Reflection.MethodInfo, int), List<HealthItem>> Known = new();

    internal static List<HealthItem> AskAll(IReadOnlyList<Step> steps, IReadOnlyList<(string Name, double Seconds)>? before = null, TimeSpan? patience = null) => AskRound(steps, before, patience).Items;

    /// <summary>Six at a time. One that hangs, on a drive or a driver that does not answer, is left out and said so; its answer is taken when it comes.</summary>
    internal static HealthRound AskRound(IReadOnlyList<Step> steps, IReadOnlyList<(string Name, double Seconds)>? before = null, TimeSpan? patience = null)
    {
        using var places = new SemaphoreSlim(6);
        var times = new double[steps.Count];
        var round = new HealthRound(steps.Count);
        async Task One(int i)
        {
            var step = steps[i];
            var key = (step.Ask.Method, i);
            void Later(Task<List<HealthItem>> work)
            {
                round.Set(i, [.. Warned(key), new(step.Area, "late", HealthLevel.NotChecked, Named(step.Name))]);
                _ = work.ContinueWith(w => round.Arrive(i, w.Result), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            }
            await places.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Hanging.TryGetValue(key, out var old) && !old.Work.IsCompleted) { Later(old.Work); return; }
                Hanging.TryRemove(key, out _);
                long begin = System.Diagnostics.Stopwatch.GetTimestamp();
                // A thread of its own: a hanging one must not take one away from the rest of Volt.
                var work = Task.Factory.StartNew(() => Answer(step, key), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                bool answered = await Task.WhenAny(work, Task.Delay(patience ?? Patience)).ConfigureAwait(false) == work;
                times[i] = System.Diagnostics.Stopwatch.GetElapsedTime(begin).TotalSeconds;
                if (answered) { round.Set(i, await work.ConfigureAwait(false)); return; }
                Hanging[key] = (step.Name, work);
                Later(work);
            }
            finally { places.Release(); }
        }
        Task.WhenAll(Enumerable.Range(0, steps.Count).Select(One)).GetAwaiter().GetResult();
        LastTimes = [.. before ?? [], .. steps.Select((s, i) => (s.Name, times[i]))];
        return round;
    }

    /// <summary>Only what is about a single part, for the page that shows the parts: is it all right, and as fast as it can be?</summary>
    public static List<HealthItem> OfParts(ConfigSnapshot snapshot, IReadOnlyList<DisplayInfo> displays) => AskAll([
        new("memory", "memory", items => Memory(snapshot, items, BlueScreens(), ExtendedInventory.IsLaptop())),
        new("cards", "graphics", items => items.AddRange(CardLinks(snapshot.Gpus, PciLink.Read))),
        new("cards", "graphics", items => items.AddRange(snapshot.Gpus.Zip(CardNames(snapshot.Gpus)).Where(g => g.First.BasicDriver).Select(g => new HealthItem("graphics", "gpudriver.none", HealthLevel.Problem, g.Second)))),
        new("display", "graphics", items => DisplayRefresh(displays, items, snapshot.Conditions.OnAcPower == false)),
        new("power", "power", items => Power(snapshot, items)),
        new("battery", "power", items => Battery(items, ExtendedInventory.ReadBatteries(), ExtendedInventory.ReadSteadyFlow(), ExtendedInventory.HasBattery() ? BatteryReport.Read() : null)),
    ]);

    /// <summary>The same for the drives, apart from the others: a hard disk that sleeps takes ten seconds and more to answer.</summary>
    public static List<HealthItem> OfDrives(IReadOnlyList<DiskDetail> disks) => AskAll([
        new("drives", "storage", items => { items.AddRange(disks.Select(d => OfDrive(d) with { Args = [NameOf(d, disks)] })); Links(items, disks); }),
        new("usb", "storage", items => items.AddRange(UsbLink.SlowDrives().Select(d => new HealthItem("storage", "usb.slow", HealthLevel.Warning, d.Model) { Subject = $"disk:{d.Number}" }))),
    ]);

    private static string WordFor(DiskVerdict v) => v.Settled ? "disk.settled" : v.Act switch { "growing" => "disk.grown", "cable" => "disk.cable", _ => "disk.errors" };

    /// <summary>The health of one drive. "Good" needs the drive's own counters; the word of Windows alone is not enough.</summary>
    internal static HealthItem OfDrive(DiskDetail d)
    {
        var verdict = DiskVerdict.Of(d);
        string key = verdict.Level switch
        {
            HealthLevel.Problem => "disk.failing", HealthLevel.Warning => WordFor(verdict), HealthLevel.Ok => d.CountersRead && d.ToldAt is null ? "disk.good" : "disk.noCounters", _ => verdict.Unsure ? "disk.unsure" : "disk.unknown",
        };
        return new("storage", key, key == "disk.noCounters" ? HealthLevel.NotChecked : verdict.Settled ? HealthLevel.Info : verdict.Level, d.Model) { Reasons = verdict.Reasons, Subject = $"disk:{d.DiskNumber}" };
    }

    /// <summary>
    /// A fast drive in an old slot is often all the board has, so that is worth knowing and no reason to worry. Only a drive that has lost
    /// three quarters of its connection is a warning: it is in the wrong slot, or has bad contact.
    /// </summary>
    internal static void Links(List<HealthItem> items, IReadOnlyList<DiskDetail> disks)
    {
        foreach (var d in disks)
            if (d.Link is { } l)
                items.Add(new("storage", l.State switch { LinkState.Full => "link.full", LinkState.Resting => "link.rest", _ => l.Sata ? "link.sata" : "link.slow" },
                    l.State switch { LinkState.Full => HealthLevel.Ok, LinkState.MuchSlower => HealthLevel.Warning, _ => HealthLevel.Info }, d.Model, l.Now, l.Can) { Subject = $"disk:{d.DiskNumber}" });
    }

    internal static bool InVirtualMachine(BoardInfo b) => b.Product is "Virtual Machine" or "VirtualBox" or "440BX Desktop Reference Platform" || b.Manufacturer.Equals("QEMU", StringComparison.OrdinalIgnoreCase)
        || b.Product.StartsWith("Standard PC (", StringComparison.Ordinal);

    private static int BlueScreens()
    {
        try { return Crashes.CrashAnalyzer.Read(CrashDays).Count; } catch (Exception) { return 0; /* the memory is judged without them */ }
    }

    public static int? RatedSpeedFromPart(string part) => MemoryModules.RatedSpeed(part).Mts;

    private const int CrashDays = 90;

    /// <param name="blueScreens">In the last 90 days. A module beyond its rating is a detail on a PC that runs well, but a lead on one that crashes.</param>
    /// <param name="laptop">Its BIOS has no profiles to switch on, apart from a few made for games.</param>
    internal static void Memory(ConfigSnapshot s, List<HealthItem> items, int blueScreens = 0, bool laptop = false)
    {
        // "Modules differ: 1 GB + 15 GB", "channels not known": a virtual machine has no modules, the host makes them up.
        if (InVirtualMachine(s.Board)) return;
        var modules = s.RamModules;
        if (modules.Count == 0) { items.Add(new("memory", "ram.unknown", HealthLevel.NotChecked)); return; }
        int configured = modules.Where(m => m.ConfiguredSpeed > 0).Select(m => m.ConfiguredSpeed).DefaultIfEmpty(0).Min();
        var ratings = modules.Select(m => (Module: m, Rated: RatedSpeedFromPart(m.PartNumber))).ToList();
        var above = ratings.FirstOrDefault(x => x.Rated.HasValue && x.Module.ConfiguredSpeed > x.Rated + 50);
        if (above.Module != null)
        {
            string slot = above.Module.Slot, set = above.Module.ConfiguredSpeed.ToString(CultureInfo.InvariantCulture), rated = above.Rated!.Value.ToString(CultureInfo.InvariantCulture);
            items.Add(blueScreens >= 2
                ? new("memory", "ram.aboveCrashes", HealthLevel.Warning, slot, set, rated, blueScreens.ToString(CultureInfo.InvariantCulture))
                : new("memory", "ram.above", HealthLevel.Info, slot, set, rated));
        }
        else if (configured > 0 && ratings.All(x => x.Rated.HasValue && x.Module.ConfiguredSpeed > 0))
        {
            int ratedMin = ratings.Min(x => x.Rated!.Value);
            // "Enable XMP" helps nobody whose modules have no such profile: there the processor and the board set the speed, and nothing is wrong.
            if (configured < ratedMin * 0.95 && (laptop || modules.All(m => MemoryModules.Plain(m.PartNumber))))
                items.Add(new("memory", "ram.limited", HealthLevel.Info, configured.ToString(CultureInfo.InvariantCulture), ratedMin.ToString(CultureInfo.InvariantCulture)));
            else if (configured < ratedMin * 0.95)
                items.Add(new("memory", "ram.slow", HealthLevel.Warning, configured.ToString(CultureInfo.InvariantCulture), ratedMin.ToString(CultureInfo.InvariantCulture)));
            else
                items.Add(new("memory", "ram.speed", HealthLevel.Ok, configured.ToString(CultureInfo.InvariantCulture)));
        }
        else if (configured > 0)
        {
            items.Add(new("memory", "ram.speedUnknownRating", HealthLevel.Info, configured.ToString(CultureInfo.InvariantCulture)));
        }

        var told = modules.Select(m => MemoryModules.Channel(m.Slot, m.Bank)).ToList();
        var channels = told.OfType<string>().Distinct().ToList();
        if (modules.Count == 1)
            items.Add(new("memory", "ram.single", HealthLevel.Info)); // half of all laptops are sold like this, and nothing is broken
        else if (channels.Count == 1 && !told.Contains(null))
            items.Add(new("memory", "ram.sameChannel", HealthLevel.Warning, channels[0].Split('/')[^1]));
        else if (channels.Count >= 2)
            items.Add(new("memory", "ram.dual", HealthLevel.Ok, channels.Count.ToString(CultureInfo.InvariantCulture)));
        else
            items.Add(new("memory", "ram.channels", HealthLevel.NotChecked));

        if (modules.Select(m => m.CapacityBytes).Distinct().Count() > 1 || modules.Select(m => m.PartNumber).Distinct().Count() > 1)
            items.Add(new("memory", "ram.mixed", HealthLevel.Info, string.Join(" + ", modules.Select(m => ArgText.Size((long)m.CapacityBytes)))));
    }

    /// <summary>The names of the cards; equal ones are numbered, because each sits in a slot of its own.</summary>
    public static IReadOnlyList<string> CardNames(IReadOnlyList<GpuInfo> cards) =>
        [.. cards.Select((g, i) => cards.Count(x => x.Name == g.Name) > 1 ? $"{g.Name} ({cards.Take(i + 1).Count(x => x.Name == g.Name)})" : g.Name)];

    internal static IEnumerable<HealthItem> CardLinks(IReadOnlyList<GpuInfo> cards, Func<string, PciLinkInfo?> read) =>
        cards.Zip(CardNames(cards)).Select(c => read(c.First.DeviceId) is { } link ? OfCard(c.Second, link) : null).OfType<HealthItem>();

    internal static HealthItem OfCard(string name, PciLinkInfo link)
    {
        string current = $"{PciLinkInfo.Generation(link.CurrentSpeed)} x{link.CurrentWidth}";
        string max = $"{PciLinkInfo.Generation(link.MaxSpeed)} x{link.MaxWidth}";
        if (link.BehindInternalSwitch) return new("graphics", "pcie.internal", HealthLevel.Info, name, current);
        // Laptops and boards that share lanes give a card eight on purpose, and games hardly notice.
        if (link.CurrentWidth < link.MaxWidth) return link.CurrentWidth >= 8 ? new("graphics", "pcie.eight", HealthLevel.Info, name, current, max) : new("graphics", "pcie.narrow", HealthLevel.Warning, name, current, max);
        // GPUs lower the link speed at idle to save power; only the width is a reliable sign of a problem.
        return link.CurrentSpeed < link.MaxSpeed ? new("graphics", "pcie.idle", HealthLevel.Ok, name, current, max) : new("graphics", "pcie.ok", HealthLevel.Ok, name, current);
    }

    private static void Graphics(List<HealthItem> items)
    {
        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers"))
        {
            if (key?.GetValue("HwSchMode") is int hags && hags != 2) items.Add(new("graphics", "hags.off", HealthLevel.Info));
        }
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar"))
        {
            if (key?.GetValue("AutoGameModeEnabled") is 0) items.Add(new("graphics", "gamemode.off", HealthLevel.Info));
        }
    }

    internal static void Power(ConfigSnapshot s, List<HealthItem> items)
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

    /// <summary>
    /// Windows needs room for updates and temporary files, about 20 GB; a share alone would call 180 free GB of a large
    /// drive too little.
    /// </summary>
    public static bool LowSpace(long free, long total) => free < 8L << 30 || free < 25L << 30 && free < total * 0.1;

    /// <summary>One measure for all pages: 2 = too little, 1 = getting there, 0 = enough.</summary>
    public static int SpaceLevel(long free, long total) => LowSpace(free, total) ? 2 : free < 50L << 30 && free < total * 0.2 ? 1 : 0;

    private const int DiskErrorDays = 90;

    /// <summary>What Windows wrote down when a drive reported an error of its hardware. The drive's own counters may look fine all the same.</summary>
    internal static void Logged(List<HealthItem> items, IEnumerable<DiskFault> errors, IReadOnlyList<DiskDetail>? disks = null)
    {
        // Once may have been a loss of power or a cable.
        foreach (var e in errors.Where(e => e.Count >= 2))
            items.Add(new("storage", e.Unsure ? "disk.logged.alike" : "disk.logged", HealthLevel.Warning, NameOf(e, disks), e.Count.ToString(CultureInfo.InvariantCulture), ArgText.Day(e.LastUtc), PlacesOf(e, disks)) { Subject = SubjectOf(e.Number) });
    }

    /// <summary>Equal drives are told apart by their letters, or by their number when they have none.</summary>
    internal static string NameOf(DiskDetail d, IReadOnlyList<DiskDetail> all) => string.IsNullOrWhiteSpace(d.Model) ? ArgText.Word("noname.drive") + (d.Volumes.Count > 0 ? $" ({string.Join(' ', d.Volumes)})" : d.DiskNumber >= 0 ? $" (#{d.DiskNumber})" : "")
        : all.Count(o => o.Model.Equals(d.Model, StringComparison.OrdinalIgnoreCase)) < 2 ? d.Model
        : $"{d.Model} ({(d.Volumes.Count > 0 ? string.Join(' ', d.Volumes) : $"#{d.DiskNumber}")})";
    private static string SubjectOf(int disk) => disk < 0 ? "" : $"disk:{disk}";
    /// <summary>All the equal drives it may be, each with what people know it by: "C: (1 TB), D: E: (1 TB)". "" when one of them is certain or nobody can be asked.</summary>
    private static string PlacesOf(DiskFault f, IReadOnlyList<DiskDetail>? disks) => !f.Unsure || disks is null ? "" : string.Join(", ", Suspects(f, disks).Select(d => $"{(d.Volumes.Count > 0 ? string.Join(' ', d.Volumes) : "#" + d.DiskNumber.ToString(CultureInfo.InvariantCulture))} ({ArgText.Size(d.SizeBytes)})"));
    private static List<DiskDetail> Suspects(DiskFault f, IReadOnlyList<DiskDetail> disks)
    {
        var all = disks.Where(d => d.Model.Trim().Equals(f.Model, StringComparison.OrdinalIgnoreCase)).ToList();
        return f.Size > 0 && all.Where(d => d.SizeBytes == f.Size).ToList() is { Count: > 0 } equal ? equal : all;
    }
    private static string NameOf(DiskFault f, IReadOnlyList<DiskDetail>? disks) => disks is null && f is { Unsure: false, Alike: > 1, Model.Length: > 0 } ? $"{f.Model} (#{f.Number})" : f.Unsure || disks?.FirstOrDefault(d => d.DiskNumber == f.Number) is not { } own ? f.Model : NameOf(own, disks);

    internal static void Space(List<HealthItem> items, string system, long freeBytes, long totalBytes)
    {
        string free = ArgText.Size(freeBytes);
        items.Add(LowSpace(freeBytes, totalBytes)
            ? new("storage", "disk.lowSpace", HealthLevel.Warning, system, free, $"{100.0 * freeBytes / totalBytes:0}")
            : new("storage", "disk.space", SpaceLevel(freeBytes, totalBytes) == 1 ? HealthLevel.Info : HealthLevel.Ok, system, free));
    }

    internal static void Storage(List<HealthItem> items, IReadOnlyList<DiskDetail> disks)
    {
        int fine = 0;
        foreach (var d in disks)
        {
            var verdict = DiskVerdict.Of(d);
            if (verdict.Level == HealthLevel.Ok) fine += d.ToldAt is null ? 1 : 0;
            else if (verdict.Level != HealthLevel.NotChecked) items.Add(new("storage", verdict.Level == HealthLevel.Problem ? "disk.failing" : WordFor(verdict), verdict.Settled ? HealthLevel.Info : verdict.Level, NameOf(d, disks)) { Reasons = verdict.Reasons, Subject = SubjectOf(d.DiskNumber) });
            else if (verdict.Unsure) items.Add(new("storage", "disk.unsure", HealthLevel.NotChecked, NameOf(d, disks)) { Reasons = verdict.Reasons, Subject = SubjectOf(d.DiskNumber) });
            // It has told its counters before. An error while reading them is no "nothing found".
            if (d.ToldAt is { } at) items.Add(new("storage", "disk.silent", HealthLevel.NotChecked, NameOf(d, disks), ArgText.Moment(at)));
        }
        // What could not be judged is named; leaving it out would look like "fine".
        if (disks.Count == 0) items.Add(new("storage", "disk.none", HealthLevel.NotChecked));
        var unknown = disks.Where(d => DiskVerdict.Of(d) is { Level: HealthLevel.NotChecked, Unsure: false }).ToList();
        if (unknown.Count > 0) items.Add(new("storage", "disk.unknown", HealthLevel.NotChecked, string.Join(", ", unknown.Select(d => string.IsNullOrWhiteSpace(d.Model) ? NameOf(d, disks) : d.Model))));
        var mute = disks.Except(unknown).Where(d => !d.CountersRead).ToList();
        if (mute.Count > 0) items.Add(new("storage", "disk.noCounters", HealthLevel.NotChecked, string.Join(", ", mute.Select(d => string.IsNullOrWhiteSpace(d.Model) ? NameOf(d, disks) : d.Model))));
        if (fine > 0 && fine == disks.Count) items.Add(new("storage", "disk.healthy", HealthLevel.Ok, fine.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Once may have been an experiment; twice in a month is a habit.</summary>
    internal static void Shortage(List<HealthItem> items, Crashes.ShortageReport? s)
    {
        if (s is not { RecentCount: >= 2 } || s.Advice == "grown") return;
        static string Gb(long b) => (b / (double)(1L << 30)).ToString("0", CultureInfo.InvariantCulture);
        items.Add(new("memory", s.Advice == "small" ? "memory.shortSmall" : "memory.short", HealthLevel.Warning, s.RecentCount.ToString(CultureInfo.InvariantCulture),
            s.Programs.Count > 0 ? s.Programs[0].Name : "", s.Programs.Count > 0 ? Gb(s.Programs[0].MostBytes) : "", Gb(s.LimitBytes), Gb(s.RamBytes)));
    }

    internal static void Hoard(List<HealthItem> items, KernelHoard? h)
    {
        if (h is null) return;
        string gb = ArgText.Number(h.Bytes / (double)(1L << 30));
        items.Add(new("memory", h.Drivers.Count > 0 ? "kernel.driver" : h.Tag.Length > 0 ? "kernel.tag" : "kernel.high", HealthLevel.Warning, gb, h.Tag.Trim(), string.Join(", ", h.Drivers)));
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
        items.Add(PageFileItem(automatic, count, systemSized));
    }

    internal static HealthItem PageFileItem(bool automatic, int files, bool systemSized) => files == 0 && !automatic
        ? new("memory", "pagefile.off", HealthLevel.Warning) : new("memory", automatic || systemSized ? "pagefile.auto" : "pagefile.manual", HealthLevel.Ok);

    /// <summary>A nameless device that some program once made and whose driver does not run: a leftover, nothing is missing.</summary>
    public static bool IsLeftover(DriverEntry d) => OfVirtualMachine(d) || d.Device.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) && d.ProblemCode is (1 or 18 or 19 or 28 or 32 or 39 or 45);

    /// <summary>
    /// Every virtual machine of Hyper-V and Azure has them: a channel of the host this Windows has no use for, and the service for machines
    /// inside the machine. A fresh and healthy one got a warning on Home for them.
    /// </summary>
    private static bool OfVirtualMachine(DriverEntry d) => d.InstanceId.StartsWith(@"VMBUS\", StringComparison.OrdinalIgnoreCase) && d.ProblemCode == 28
        || d.InstanceId.StartsWith(@"ROOT\VMBUS\", StringComparison.OrdinalIgnoreCase) && d.ProblemCode == 37;

    private static string Names(IEnumerable<DriverEntry> devices)
    {
        // "Intel: Tiger Lake-LP Serial IO" says more than a code, and more than "unknown device".
        var names = devices.Select(d => d.Device.Contains('\\') && d.Identity.Name.Length > 0 ? d.Identity.Name : d.Device).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return string.Join(", ", names.Take(3)) + (names.Count > 3 ? ", …" : "");
    }

    internal static void Devices(List<HealthItem> items, IReadOnlyList<DriverEntry>? drivers)
    {
        if (drivers is null) { items.Add(new("devices", "failed", HealthLevel.NotChecked, Named("devices"))); return; }
        // Leftovers, devices somebody has switched off and unsigned drivers stand in the list of drivers. Here they only asked for attention.
        var faulty = drivers.Where(d => d.HasProblem && !IsLeftover(d)).ToList();
        int problems = faulty.Count;
        if (problems > 0) items.Add(new("devices", "devices.problems", HealthLevel.Warning, problems.ToString(CultureInfo.InvariantCulture), Names(faulty)));
        else items.Add(new("devices", "devices.ok", HealthLevel.Ok));
    }

    /// <param name="stops">Went off without a reason in the last 7 days.</param>
    /// <param name="blueScreens">In the last 30 days.</param>
    /// <param name="since">The log of Windows does not reach back further: after it was cleared yesterday "lately" would promise too much.</param>
    /// <param name="graphics">Programs that crashed inside the graphics driver, last 30 days.</param>
    internal static void Stopped(List<HealthItem> items, int stops, int blueScreens, int graphics, DateTime? since = null)
    {
        static string N(int n) => n.ToString(CultureInfo.InvariantCulture);
        // Once in a month may have been the mains or a driver that is replaced by now. Twice is a fault.
        if (stops > 0) items.Add(new("crashes", "crash.stops", stops > 1 ? HealthLevel.Problem : HealthLevel.Warning, N(stops)));
        if (blueScreens > 0) items.Add(new("crashes", "crash.blue", blueScreens > 1 ? HealthLevel.Problem : HealthLevel.Warning, N(blueScreens)));
        if (graphics > 0) items.Add(new("crashes", "crash.gpu", graphics > 1 ? HealthLevel.Warning : HealthLevel.Info, N(graphics)));
        if (stops + blueScreens + graphics == 0)
            items.Add(since is { } begins && begins > DateTime.UtcNow.AddDays(-30) ? new("crashes", "crash.noneSince", HealthLevel.Ok, ArgText.Day(begins)) : new("crashes", "crash.none", HealthLevel.Ok));
    }

    /// <summary>
    /// With the service off or the log locked every reader of it finds nothing, and "no blue screens" stood in the list while the page
    /// Crashes said that nobody knows. One finding says what all depends on that log.
    /// </summary>
    internal static bool Logged(List<HealthItem> items, Action read)
    {
        try { read(); return true; }
        catch (Exception ex) when (ex is System.Diagnostics.Eventing.Reader.EventLogException or UnauthorizedAccessException)
        {
            items.Add(new("system", "log.unread", HealthLevel.NotChecked, Named(OfLog)));
            return false;
        }
    }
    /// <summary>The checks that live on the log of the system.</summary>
    internal static readonly string[] OfLog = ["crash", "shortage", "disklog", "update", "wake", "boot"];

    private const int RepeatedDays = 3;

    /// <summary>
    /// A program that crashes again and again, often in the background where nobody sees it. It also fills the log of Windows, which
    /// then forgets everything else. Only the name of the file is told: reports contain this list.
    /// </summary>
    internal static void Repeated(List<HealthItem> items, IReadOnlyList<Crashes.AppCrash> crashes)
    {
        foreach (var g in crashes.Where(c => c.App.Length > 0).GroupBy(c => c.App, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() >= 10).OrderByDescending(g => g.Count()).Take(2))
            items.Add(new("crashes", "crash.program", HealthLevel.Warning, g.First().App, g.Count().ToString(CultureInfo.InvariantCulture)));
    }

    internal static void Woken(List<HealthItem> items, Waker? w)
    {
        if (w is not null) items.Add(new("power", "wake." + w.Kind, HealthLevel.Warning, w.Name, w.Times.ToString(CultureInfo.InvariantCulture), ArgText.Moment(w.LastUtc)));
    }

    internal static void Awake(List<HealthItem> items, List<string>? names)
    {
        if (names is null) items.Add(new("power", "awake.needsAdmin", HealthLevel.NotChecked));
        else if (names.Count > 0) items.Add(new("power", "awake.kept", HealthLevel.Info, string.Join(", ", names.Take(4))));
    }

    internal static void Retried(List<HealthItem> items, IEnumerable<DiskFault> drives, IReadOnlyList<DiskDetail>? disks = null)
    {
        foreach (var d in drives) items.Add(new("storage", d.Unsure ? "disk.retried.alike" : "disk.retried", HealthLevel.Warning, NameOf(d, disks), d.Count.ToString(CultureInfo.InvariantCulture), ArgText.Day(d.LastUtc), PlacesOf(d, disks)) { Subject = SubjectOf(d.Number) });
    }

    /// <summary>
    /// A "1 TB" drive with exactly 2 to the power of 40 bytes: the number was typed into its chip. Real ones are counted in powers of
    /// ten and lose a little to spare blocks. Small ones are left alone; there the real chips have such sizes as well.
    /// </summary>
    internal static bool Typed(long bytes) => bytes >= 128L << 30 && System.Numerics.BitOperations.IsPow2(bytes);

    internal static void RoundSize(List<HealthItem> items, IEnumerable<DiskDetail> disks)
    {
        foreach (var d in disks.Where(d => d.Interface == "USB" && Typed(d.SizeBytes)))
            items.Add(new("storage", "usb.size", HealthLevel.Warning, d.Model.Replace(" USB Device", "", StringComparison.Ordinal).Trim(), ArgText.Size(d.SizeBytes)));
    }

    internal static void SlowUsb(List<HealthItem> items, IEnumerable<string> models)
    {
        foreach (string model in models) items.Add(new("storage", "usb.slow", HealthLevel.Warning, model));
    }

    private const double Worn = 40;

    internal static void Battery(List<HealthItem> items, IReadOnlyList<ExtendedInventory.BatteryInfo> batteries, ExtendedInventory.BatteryFlow? flow, BatteryReport? report = null)
    {
        if (batteries.Count == 0) return;
        if (ExtendedInventory.HeldAt(batteries, flow) is { } held) items.Add(new("power", "battery.held", HealthLevel.Info, held.ToString(CultureInfo.InvariantCulture)));
        if (report is { DrainsInSleep: true, UsualLossPerHour: { } lost })
            items.Add(new("power", "battery.sleep", HealthLevel.Warning, Math.Min(100, lost * 8).ToString("0", CultureInfo.InvariantCulture), ArgText.Number(lost)));
        if (flow is { WeakCharger: true }) items.Add(new("power", "battery.weak", HealthLevel.Warning, (-flow.Watts).ToString("0", CultureInfo.InvariantCulture)));
        double wear = batteries.Select(b => b.WearPercent).Where(double.IsFinite).DefaultIfEmpty(0).Max();
        if (wear >= Worn) items.Add(new("power", "battery.worn", HealthLevel.Warning, wear.ToString("0", CultureInfo.InvariantCulture)));
    }

    internal static void Pace(List<HealthItem> items, double measured, double rated)
    {
        if (ProcessorPace.Stuck(measured, rated)) items.Add(new("power", "cpu.slow", HealthLevel.Problem, ArgText.Number(measured, 2), ArgText.Number(rated, 2)));
    }

    internal static void Restless(List<HealthItem> items, IReadOnlyList<FlappingDevice> flapping, DateTime since, (string Name, DateTime TimeUtc)? last)
    {
        foreach (var d in flapping.Take(4)) items.Add(new("devices", "usb.flapping", HealthLevel.Warning, d.Name, d.Times.ToString(CultureInfo.InvariantCulture), ArgText.Clock(d.LastUtc), ArgText.Clock(since)));
        if (flapping.Count == 0 && last is { } l) items.Add(new("devices", "usb.last", HealthLevel.Info, l.Name, ArgText.Clock(l.TimeUtc)));
    }

    internal static void Protected(List<HealthItem> items, IReadOnlyList<ProtectedDrive> drives)
    {
        // Several partitions of one stick are one stick.
        foreach (var g in drives.GroupBy(d => d.Kind == "volume" ? (d.Kind, d.Letter) : (d.Kind, d.Disk.ToString(CultureInfo.InvariantCulture))))
            items.Add(new("storage", "readonly." + g.Key.Kind, g.Key.Kind == "none" ? HealthLevel.Ok : HealthLevel.Warning, string.Join(", ", g.Select(d => d.Letter)), g.Key.Item2.TrimEnd(':')));
    }

    /// <summary>Without administrator rights the check of the start already says that the log cannot be read.</summary>
    internal static void Shutdown(List<HealthItem> items, ShutdownReport? r, bool wipes)
    {
        if (r is { Slow: true } && !wipes)
            items.Add(new("system", r.Culprits.Count > 0 ? "shutdown.slow" : "shutdown.unknown", HealthLevel.Warning, r.Seconds.ToString("0", CultureInfo.InvariantCulture), string.Join(", ", r.Culprits)));
        if (wipes) items.Add(new("system", "shutdown.pagefile", r is { Slow: true } ? HealthLevel.Warning : HealthLevel.Info));
    }

    private static void Uptime(List<HealthItem> items)
    {
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (up.TotalDays >= 30) items.Add(new("system", "uptime.long", HealthLevel.Info, ((int)up.TotalDays).ToString(CultureInfo.InvariantCulture)));
    }

    /// <param name="battery">The PC runs on its battery: many laptops lower the rate then, on purpose.</param>
    internal static void DisplayRefresh(IEnumerable<DisplayInfo> displays, List<HealthItem> items, bool battery = false)
    {
        int place = -1;
        foreach (var d in displays)
        {
            string subject = $"display:{++place}";
            // At 4:2:2 people mostly gave up some color for HDR on purpose.
            if (d.ReducedColor) items.Add(new("graphics", "display.chroma", d.Color == "YCbCr 4:2:0" ? HealthLevel.Warning : HealthLevel.Info, d.Name, d.Color) { Subject = subject });
            string current = d.Current.RefreshHz.ToString(CultureInfo.InvariantCulture), max = d.MaxRefreshAtCurrent.ToString(CultureInfo.InvariantCulture);
            if (d.BelowMaxRefresh)
                items.Add(new("graphics", battery ? "display.saving" : "display.lowRefresh", battery ? HealthLevel.Info : HealthLevel.Warning, d.Name, current, max) { Subject = subject });
            else
                items.Add(new("graphics", "display.ok", HealthLevel.Ok, d.Name, $"{d.Current.Width}×{d.Current.Height}", current) { Subject = subject });
        }
    }

    /// <summary>
    /// Reliable "restart needed" flags only: Windows Update and component servicing. PendingFileRenameOperations is
    /// deliberately ignored — many programs leave entries there permanently.
    /// </summary>
    public static List<Func<IEnumerable<HealthItem>>> ExtraChecks { get; } = [];

    /// <summary>The first start of a fresh Windows, or one after a big update, takes minutes. Fewer than so many say nothing about the usual one.</summary>
    private const int UsualStarts = 3;

    /// <summary>Median of the last five boots; the programs Windows blamed most often for slowing them.</summary>
    internal static void Boot(List<HealthItem> items, (List<BootRecord> Boots, List<BootDegrader> Degraders)? data)
    {
        if (data is not { } d) { items.Add(new("system", "boot.needsAdmin", HealthLevel.NotChecked)); return; }
        var recent = d.Boots.Where(b => double.IsFinite(b.MainPathSeconds)).Take(5).ToList();
        if (recent.Count == 0) return;
        static double Median(IEnumerable<double> v) { var s = v.Order().ToArray(); return s[s.Length / 2]; }
        double main = Median(recent.Select(b => b.MainPathSeconds)), post = Median(recent.Select(b => double.IsFinite(b.PostBootSeconds) ? b.PostBootSeconds : 0));
        string culprits = string.Join(", ", d.Degraders.Where(x => !StartCause.OnlyWaits(x)).Take(3).Select(x => $"{x.Name} ×{x.Boots}, ≤ {x.WorstSeconds.ToString("0", CultureInfo.InvariantCulture)}"));
        bool slow = main > BootPerformance.SlowMainPath || post > BootPerformance.SlowPostBoot;
        items.Add(new("system", slow ? "boot.slow" : "boot.ok", !slow ? HealthLevel.Ok : recent.Count < UsualStarts ? HealthLevel.Info : HealthLevel.Warning,
            main.ToString("0", CultureInfo.InvariantCulture), post.ToString("0", CultureInfo.InvariantCulture), culprits));
    }

    internal static void Printing(List<HealthItem> items, PrintState s)
    {
        // Switched off is what some want; stopped although it should run is what nobody wants.
        if (s.Service.Length > 0) items.Add(new("devices", "print." + s.Service, s.Service == "disabled" ? HealthLevel.Info : HealthLevel.Warning));
        foreach (var t in s.Troubles.Take(3))
            items.Add(new("devices", "print." + t.Kind, HealthLevel.Warning, t.Printer, t.Jobs.ToString(CultureInfo.InvariantCulture), ArgText.Moment(t.SinceUtc), t.Host));
    }

    internal static void Updates(List<HealthItem> items, FailingUpdate? f)
    {
        if (f is not null) items.Add(new("system", "update." + f.Kind, f.Kind == "newer" ? HealthLevel.Info : HealthLevel.Warning, f.Title, f.Times.ToString(CultureInfo.InvariantCulture),
            "0x" + f.Code.ToString("X8", CultureInfo.InvariantCulture), ArgText.Day(f.LastUtc)));
    }

    internal static void Firmware(List<HealthItem> items, double? seconds)
    {
        if (seconds is { } s && s >= BootPerformance.SlowFirmware) items.Add(new("system", "boot.firmware", HealthLevel.Warning, s.ToString("0", CultureInfo.InvariantCulture)));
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
        if (reasons.Count > 0) items.Add(new("system", "reboot.pending", HealthLevel.Info, string.Join(", ", reasons)));
        else items.Add(new("system", "reboot.none", HealthLevel.Ok));
    }

    internal static void GpuDriverAge(ConfigSnapshot s, List<HealthItem> items)
    {
        foreach (var g in s.Gpus)
        {
            if (g.BasicDriver) { items.Add(new("graphics", "gpudriver.none", HealthLevel.Problem, g.Name)); continue; }
            if (DriverDates.OfWindows(g.DriverDate)) continue; // that of a virtual machine, for example: its date says nothing
            if (!DateTime.TryParse(g.DriverDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)) continue;
            int days = (int)(DateTime.UtcNow - date).TotalDays;
            if (days > 365) items.Add(new("graphics", "gpudriver.old", HealthLevel.Info, g.Name, ArgText.Day(date), (days / 30).ToString(CultureInfo.InvariantCulture)));
            else items.Add(new("graphics", "gpudriver.recent", HealthLevel.Ok, g.Name, g.DriverVersion, ArgText.Day(date)));
        }
    }
}
