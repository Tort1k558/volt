using System.Diagnostics;
using System.Globalization;
using System.Text;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Windows.Interop;
using Volt.Windows.Inventory;
using Volt.Windows.Sources;

// Sensor coverage probe: prints which metrics this machine really delivers, as a Markdown report.
// The report contains model names and driver versions only: no serial numbers, addresses or account names.
//
//   Volt.Probe.exe [seconds] [output.md]

//   volt-cli record --seconds 60 --out run.csv|run.json      — record without the UI
//   volt-cli serve --port 9183                                — Prometheus exporter on 127.0.0.1
//   Volt.Probe.exe bench [cpu,mem,cache,disk] [disk-directory]   — runs the benchmark suite from the console
//   Volt.Probe.exe stress [seconds]                               — short CPU + RAM stability run

if (args.Length > 0 && args[0] is "help" or "--help" or "-h")
{
    Console.WriteLine("""
        volt-cli — Volt from the command line
          volt-cli [seconds] [report.md]          sensor coverage report (default 10 s, Markdown to stdout)
          volt-cli record --seconds 60 --out f    record sensors to CSV or JSON (with diagnostics)
          volt-cli serve [--port 9183]            Prometheus metrics at http://127.0.0.1:9183/metrics
          volt-cli bench [cpu,cpux,mem,cache,gpu,disk] [disk-dir]
          volt-cli latency                        memory/cache latency curve and core-to-core matrix
          volt-cli stress [seconds]               CPU + RAM stability with result verification
          volt-cli gpustress [seconds]            GPU compute + VRAM stability
          volt-cli dpc [out.txt]                  DPC/ISR latency per driver (administrator)
          volt-cli disks [out.txt]                SMART / NVMe health (administrator for details)
          volt-cli crash <folder>                 analyse minidumps in a folder
        """);
    return 0;
}
if (args.Length > 1 && args[0] == "tweaks-all")
{
    // Every setting is applied and undone. For servers only, see tools/dev/tweaks-check.ps1.
    if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") { Console.Error.WriteLine("Changes Windows; runs on the servers of GitHub only."); return 1; }
    var lines = new List<string>();
    foreach (var t in Volt.Windows.Optimization.TweakCatalog.Create())
    {
        string step = "read";
        try
        {
            string before = $"{t.Read()} {t.CurrentText()}";
            // Volt offers nobody what does not apply here or is there already.
            if (t.Read() != Volt.Windows.Optimization.TweakState.NotApplied) { lines.Add($"--   {t.Id}: {before}"); continue; }
            step = "capture"; string backup = t.Capture();
            step = "apply"; t.Apply();
            string applied = $"{t.Read()} {t.CurrentText()}";
            step = "restore"; t.Restore(backup);
            string after = $"{t.Read()} {t.CurrentText()}";
            lines.Add($"{(before != after || t.Read() == Volt.Windows.Optimization.TweakState.Applied || applied == before ? "BAD" : "ok"),-4} {t.Id}: {before} | {applied} | {after}");
        }
        catch (Volt.Windows.Optimization.TamperProtectionException) { lines.Add($"no   {t.Id}: Windows protects this itself, and Volt says so"); }
        catch (Exception ex) { lines.Add($"BAD  {t.Id}: {step}: {ex.GetType().Name} {ex.Message.ReplaceLineEndings(" ")}"); }
    }
    File.WriteAllLines(args[1], lines);
    return 0;
}
if (args.Length > 1 && args[0] == "opt-selftest-admin")
{
    var lines = new List<string>();
    foreach (string id in args.Length > 2 ? args[2].Split(",") : new[] { "svc.retaildemo", "telemetry" })
    {
        var t = Volt.Windows.Optimization.TweakCatalog.Create().First(x => x.Id == id);
        lines.Add($"{id} before: {t.Read()} {t.CurrentText()}");
        string backup = t.Capture();
        t.Apply();
        lines.Add($"{id} applied: {t.Read()} {t.CurrentText()}");
        t.Restore(backup);
        lines.Add($"{id} restored: {t.Read()} {t.CurrentText()}");
    }
    File.WriteAllLines(args[1], lines);
    return 0;
}
if (args.Length > 1 && args[0] == "selftest")
{
    var lines = new List<string>();
    void Log(string s) { lines.Add($"{DateTime.Now:HH:mm:ss} {s}"); File.WriteAllLines(args[1], lines); }
    var disks = Volt.Windows.Inventory.DiskDetails.Read();
    bool start = args.Length > 2 && args[2] == "start";
    foreach (var d in disks)
    {
        try { Log($"{d.DiskNumber} {d.Model} {d.Interface}: {Volt.Windows.Inventory.DriveSelfTest.Read(d)}"); }
        catch (Exception ex) { Log($"{d.DiskNumber} {d.Model}: read error {ex.Message}"); }
        if (!start) continue;
        try { Volt.Windows.Inventory.DriveSelfTest.Start(d, Volt.Windows.Inventory.SelfTestKind.Short); Log($"  started short test"); }
        catch (Exception ex) { Log($"  start error {ex.Message}"); }
    }
    if (start)
        for (int i = 0; i < 18; i++)
        {
            Thread.Sleep(10_000);
            foreach (var d in disks)
                try { Log($"{d.DiskNumber} {d.Interface}: {Volt.Windows.Inventory.DriveSelfTest.Read(d)}"); } catch (Exception ex) { Log($"{d.DiskNumber}: {ex.Message}"); }
        }
    return 0;
}
if (args.Length > 0 && args[0] == "inv-time")
{
    var loc = new Volt.Core.Localization.Localizer("ru");
    void Time(string name, Action a) { var sw = System.Diagnostics.Stopwatch.StartNew(); try { a(); } catch (Exception ex) { Console.WriteLine($"{name}: error {ex.GetType().Name}"); } Console.WriteLine($"{name,-28} {sw.ElapsedMilliseconds,6} ms"); }
    Time("InventoryService.Capture", () => Volt.Windows.Inventory.InventoryService.Capture(false));
    Time("ExtendedInventory.ReadCpu", () => Volt.Windows.Inventory.ExtendedInventory.ReadCpu());
    Time("ExtendedInventory.ReadOs", () => Volt.Windows.Inventory.ExtendedInventory.ReadOs());
    Time("ExtendedInventory.ReadSecurity", () => Volt.Windows.Inventory.ExtendedInventory.ReadSecurity());
    Time("ExtendedInventory.ReadDevices", () => Volt.Windows.Inventory.ExtendedInventory.ReadDevices());
    Time("RecentHardwareEvents", () => Volt.Windows.Inventory.ExtendedInventory.RecentHardwareEvents());
    Time("Displays.Read", () => Volt.Windows.Inventory.Displays.Read());
    Time("HardwareDetails.Read", () => Volt.Windows.Inventory.HardwareDetails.Read(loc));
    Time("SoftwareInventory.Read", () => Volt.Windows.Inventory.SoftwareInventory.Read(loc));
    return 0;
}
if (args.Length > 0 && args[0] == "amd-tuning")
{
    using var amd = Volt.Gpu.AmdTuning.Open();
    Console.WriteLine(amd is null ? "ADLX not available" : amd.Read().ToString());
    if (amd is not null && args.Length > 1)
    {
        var lines = new List<string> { "before: " + amd.Read() };
        try { amd.SetPowerLimit(amd.Read().PowerLimit ?? 0); lines.Add("set same power limit: ok"); } catch (Exception ex) { lines.Add("set: " + ex.Message); }
        try { amd.ResetToFactory(); lines.Add("reset: ok"); } catch (Exception ex) { lines.Add("reset: " + ex.Message); }
        lines.Add("after: " + amd.Read());
        File.WriteAllLines(args[1], lines);
    }
    return 0;
}
if (args.Length > 1 && args[0] == "memtest")
{
    int passes = args.Length > 2 ? int.Parse(args[2]) : 1;
    double share = args.Length > 3 ? double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) : 0.8;
    var lines = new List<string>();
    void Log(string s) { lines.Add($"{DateTime.Now:HH:mm:ss} {s}"); File.WriteAllLines(args[1], lines); }
    long avail; using (var q = new System.Management.ManagementObjectSearcher("SELECT FreePhysicalMemory FROM Win32_OperatingSystem")) avail = q.Get().Cast<System.Management.ManagementBaseObject>().Select(o => Convert.ToInt64(o["FreePhysicalMemory"]) * 1024).First();
    using var mt = new Volt.Bench.MemoryTest(new Volt.Bench.MemoryTestOptions { Passes = passes, Share = share });
    using var done = new ManualResetEventSlim();
    mt.Stopped += _ => done.Set();
    mt.Start(avail);
    Log($"available {avail >> 20} MB, allocated {mt.AllocatedBytes >> 20} MB, locked {mt.Status().LockedBytes >> 20} MB");
    while (!done.Wait(15000)) { var ms = mt.Status(); Log($"pass {ms.Pass} {ms.Test} {ms.Progress:P0} tested {ms.TestedBytes >> 30} GB errors {ms.Errors}"); }
    var f = mt.Status();
    Log($"finished: {f.StopReason} in {f.Elapsed:mm\\:ss}, tested {f.TestedBytes >> 30} GB, errors {f.Errors}, bits {string.Join(",", f.BitCounts.Select(kv => $"{kv.Key}:{kv.Value}"))}");
    foreach (var e in f.Recent.Take(10)) Log($"  {e.Test} pass {e.Pass} @0x{e.Offset:X} expected {e.Expected:X16} got {e.Actual:X16}");
    return 0;
}
if (args.Length > 1 && args[0] == "drivers-search")
{
    var lines = new List<string> { $"blocked: {Volt.Windows.Drivers.DriverUpdater.BlockedByPolicy()}" };
    var sw = System.Diagnostics.Stopwatch.StartNew();
    try { foreach (var d in Volt.Windows.Drivers.DriverUpdater.Search(liftBlock: true)) lines.Add($"{d.Title} | {d.Manufacturer} | {d.DriverClass} | {d.Date:yyyy-MM-dd} | {d.SizeBytes >> 20} MB"); }
    catch (Exception ex) { lines.Add("error " + ex.Message); }
    lines.Add($"took {sw.Elapsed.TotalSeconds:0} s; blocked after: {Volt.Windows.Drivers.DriverUpdater.BlockedByPolicy()}");
    File.WriteAllLines(args[1], lines);
    return 0;
}
if (args.Length > 0 && args[0] == "perf-big")
{
    int perfSeconds = args.Length > 1 ? int.Parse(args[1]) : 4 * 3600;
    string dir = Path.Combine(Path.GetTempPath(), "volt-perf-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    void Lap(string what) { Console.WriteLine($"{what,-28} {sw.ElapsedMilliseconds,7} ms   {GC.GetTotalMemory(false) >> 20} MB managed"); sw.Restart(); }
    var data = Volt.Core.Testing.DemoData.Create(hot: true, durationSeconds: perfSeconds);
    Lap($"generate {data.Series.Count} series x {perfSeconds}");
    using (var db = Volt.Storage.VoltDatabase.Open(dir))
    {
        long id = db.ImportSession(data);
        Lap("import");
        var frames = Volt.Core.Testing.DemoFrames.Create(hot: true, durationSeconds: perfSeconds);
        db.AppendPresentFrames(id, frames.OffsetsMs.Select((o, i) => new Volt.Storage.VoltDatabase.PresentRow(o, frames.FrameMs[i], frames.FrameMs[i], frames.FrameMs[i])).ToList());
        Lap($"append {frames.FrameMs.Count:N0} frames");
        var loaded = db.LoadSession(id)!;
        Lap("load session");
        var (events, checks) = Volt.Core.Diagnostics.RuleEngine.Run(loaded);
        Lap($"rules ({events.Count} events)");
        var pf = db.LoadPresentFrames(id);
        Lap($"load {pf.Count:N0} frames");
        var stats = Volt.Core.Analysis.FrameStats.Compute(pf.Select(p => p.FrameMs).ToList());
        Lap($"frame stats ({stats.AverageFps:0} fps)");
        var cached1 = db.FrameStatsCached(id);
        Lap($"frame stats first (cache fill)");
        var cached2 = db.FrameStatsCached(id);
        Lap($"frame stats cached ({cached2?.AverageFps:0} fps, same={cached1 == cached2})");
        string html = Volt.Storage.Export.HtmlReport.Build(loaded, new Volt.Core.Localization.Localizer("en"), new Volt.Storage.Export.ExportOptions());
        Lap($"html report ({html.Length >> 10} KB)");
        db.QuickCheck(); Lap("quick_check");
        Console.WriteLine($"db size {new FileInfo(db.FilePath).Length >> 20} MB");
    }
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    Directory.Delete(dir, true);
    return 0;
}
if (args.Length > 0 && args[0] == "displays")
{
    foreach (var d in Volt.Windows.Inventory.Displays.Read())
        Console.WriteLine($"{d.Name} | {d.Adapter} | primary={d.Primary} | {d.Current} | max@cur={d.MaxRefreshAtCurrent} | rates={string.Join(",", d.RefreshRates)} | maxRes={d.MaxResolution} | below={d.BelowMaxRefresh}");
    return 0;
}
if (args.Length > 0 && args[0] == "gpustop2")
{
    var cpu = new Volt.Bench.StressTest(new Volt.Bench.StressOptions { Cpu = true, Memory = true, MemoryShare = 0.6, Duration = TimeSpan.FromMinutes(5) }, () => null);
    cpu.Start(10L << 30);
    var adapter = Volt.Gpu.GpuDevice.Enumerate().First();
    using var test = new Volt.Gpu.GpuStressTest(adapter, new Volt.Gpu.GpuStressOptions { Duration = TimeSpan.FromMinutes(5), VramShare = 0.7 });
    using var done = new ManualResetEventSlim();
    test.Stopped += r => done.Set();
    test.Start();
    for (int i = 0; i < 5; i++) { Thread.Sleep(3000); var st2 = test.Status(); Console.WriteLine($"{st2.Elapsed:mm\\:ss} vram {st2.VramBytes >> 20} MB passes {st2.VramPasses} compute {st2.ComputePasses}"); }
    cpu.Stop();
    var sw = System.Diagnostics.Stopwatch.StartNew();
    test.Stop();
    Console.WriteLine($"gpu signalled {done.Wait(60000)} after {sw.ElapsedMilliseconds} ms");
    return 0;
}
if (args.Length > 0 && args[0] == "gpustop")
{
    var adapter = Volt.Gpu.GpuDevice.Enumerate().First();
    using var test = new Volt.Gpu.GpuStressTest(adapter, new Volt.Gpu.GpuStressOptions { Duration = TimeSpan.FromMinutes(5), VramShare = 0.7 });
    using var done = new ManualResetEventSlim();
    test.Stopped += r => { Console.WriteLine($"stopped: {r}"); done.Set(); };
    test.Start();
    Thread.Sleep(8000);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    test.Stop();
    Console.WriteLine($"signalled in {done.Wait(30000)} after {sw.ElapsedMilliseconds} ms; status {test.Status().StopReason}");
    return 0;
}
if (args.Length > 0 && args[0] == "opt-selftest")
{
    // Applies and immediately undoes one harmless per-user setting, then reads everything else.
    var tweak = Volt.Windows.Optimization.TweakCatalog.Create().First(t => t.Id == "windowedopt");
    Console.WriteLine($"before: {tweak.Read()}");
    string backup = tweak.Capture();
    tweak.Apply();
    Console.WriteLine($"applied: {tweak.Read()}");
    tweak.Restore(backup);
    Console.WriteLine($"restored: {tweak.Read()}");
    foreach (var t in Volt.Windows.Optimization.TweakCatalog.Create()) Console.WriteLine($"  {t.Id,-22} {t.Read(),-14} {t.CurrentText()}");
    var pf = Volt.Windows.Optimization.PageFile.Read();
    Console.WriteLine($"pagefile auto={pf.AutomaticAllDrives} settings={string.Join(",", pf.Settings)} ram={pf.RamMB} rec={Volt.Windows.Optimization.PageFile.Recommend(pf.RamMB, double.NaN)}");
    foreach (var item in Volt.Windows.Optimization.StartupManager.Read()) Console.WriteLine($"  startup {item.Enabled,-5} {item.Name} [{item.Location}] {item.Publisher}");
    return 0;
}
if (args.Length > 0 && args[0] == "record") return Serve.Record(args);
if (args.Length > 0 && args[0] == "serve") return Serve.Prometheus(args);
if (args.Length > 0 && args[0] == "reopen")
{
    // What Volt does when sensors stay silent after sleep: are they all there again? Only reads.
    using var source = new Volt.Windows.Sources.LhmSource();
    using var sensors = new Volt.Core.Sampling.SensorHub([source]);
    sensors.Open();
    int Good() => sensors.PollOnce(Environment.TickCount64, DateTime.UtcNow).Readings.Count(r => r.IsOk);
    for (int i = 0; i < 3; i++) { Good(); Thread.Sleep(1000); }
    Console.WriteLine($"sensors {source.Metrics.Count}, with values {Good()}, driver {source.DriverAvailable}");
    for (int i = 0; i < 3; i++)
    {
        var watchOpen = System.Diagnostics.Stopwatch.StartNew();
        var (found, all) = source.OpenAnew();
        double ms = watchOpen.Elapsed.TotalMilliseconds;
        Thread.Sleep(1000); Good(); Thread.Sleep(1000);
        Console.WriteLine($"opened anew in {ms:0} ms: processor and board {found} of {all}, all sensors with values {Good()}, memory {Environment.WorkingSet >> 20} MB");
    }
    return 0;
}
if (args.Length > 0 && args[0] == "crash")
{
    foreach (string f in Directory.GetFiles(args[1], "*.dmp"))
    {
        var c = Volt.Windows.Crashes.CrashAnalyzer.ParseDump(f);
        Console.WriteLine($"{Path.GetFileName(f)}: {c?.Code} {Volt.Windows.Crashes.CrashAnalyzer.Name(c?.BugCheck ?? 0)} driver={c?.ProbableDriver} stack=[{string.Join(", ", c?.StackDrivers ?? [])}]");
    }
    foreach (var c in Volt.Windows.Crashes.CrashAnalyzer.Read()) Console.WriteLine($"log {c.TimeUtc:u} {c.Code} {c.Source} {c.ProbableDriver}");
    return 0;
}
if (args.Length > 0 && args[0] == "disks")
{
    for (int n = 0; n < 8; n++) if (Volt.Windows.Inventory.ControllerDriver.Of(n) is { } c) Console.WriteLine($"disk {n}: controller driver {c.Name}, from Microsoft {c.Microsoft}");
    var lines = new List<string>();
    foreach (var d in Volt.Windows.Inventory.DiskDetails.Read())
    {
        lines.Add($"{d.Model} {d.Interface} {d.MediaType} {d.Health} fw={d.Firmware} t={d.Temperature} wear={d.WearPercent} poh={d.PowerOnHours} rel={d.ReliabilityAvailable} predict={d.PredictFailure} vols={string.Join(",", d.Volumes)} smart={d.Smart.Count}");
        if (d.Nvme is { } n) lines.Add($"   NVMe: {n}");
        foreach (var a in d.Smart.Take(40)) lines.Add($"   {a.Id,3} {a.Name,-32} {a.Value,3} {a.Worst,3} {a.Threshold,3} raw={a.Raw} {(a.Failing ? "FAIL" : "")}{(a.Concerning ? "!" : "")}");
    }
    foreach (var l in lines) Console.WriteLine(l);
    if (args.Length > 1) File.WriteAllLines(args[1], lines);
    return 0;
}
if (args.Length > 0 && args[0] == "bench") return Cli.Bench(args.Skip(1).ToArray());
if (args.Length > 0 && args[0] == "stress") return Cli.Stress(args.Skip(1).ToArray());
if (args.Length > 0 && args[0] == "latency") return Cli.Latency();
if (args.Length > 0 && args[0] == "frames") return Cli.Frames();
if (args.Length > 0 && args[0] == "dpc") return Cli.Dpc(args.Skip(1).ToArray());
if (args.Length > 0 && args[0] == "blackbox") return BlackBoxCli.Run(args.Skip(1).ToArray());
if (args.Length > 0 && args[0] == "space") return SpaceCli.Run(args.Skip(1).ToArray());
if (args.Length > 0 && args[0] == "recover") return RecoverCli.Run(args.Skip(1).ToArray());
if (args.Length > 0 && args[0] == "diskspeed") return DiskSpeedCli.Run(args.Skip(1).ToArray());
if (args.Length > 0 && args[0] == "gpustress") return Cli.GpuStress(args.Skip(1).ToArray());

int seconds = args.Length > 0 && int.TryParse(args[0], out int s) ? Math.Clamp(s, 3, 600) : 10;
string? output = args.Length > 1 ? args[1] : null;
Console.OutputEncoding = Encoding.UTF8;

var lhm = new LhmSource();
using var hub = new SensorHub([new WindowsNativeSource(), lhm, new StorageHealthSource()]);
var openTimer = Stopwatch.StartNew();
hub.Open();
openTimer.Stop();

int count = hub.Metrics.Count;
var ok = new int[count];
var seen = new int[count];
var min = Enumerable.Repeat(double.NaN, count).ToArray();
var max = Enumerable.Repeat(double.NaN, count).ToArray();
var last = new SampleStatus[count];
var reported = new bool[count];
var pollMs = new List<double>();

var clock = Stopwatch.StartNew();
for (int tick = 0; tick <= seconds; tick++)
{
    var before = clock.Elapsed;
    var frame = hub.PollOnce(clock.ElapsedMilliseconds, DateTime.UtcNow);
    if (tick > 0) pollMs.Add((clock.Elapsed - before).TotalMilliseconds);
    foreach (var r in frame.Readings)
    {
        reported[r.MetricIndex] = true;
        last[r.MetricIndex] = r.Status;
        // The first poll only primes rate counters; rarely refreshed metrics are counted from the start.
        if (tick == 0 && hub.Metrics[r.MetricIndex].IntervalSeconds == 0) continue;
        seen[r.MetricIndex]++;
        if (!r.IsOk) continue;
        ok[r.MetricIndex]++;
        min[r.MetricIndex] = double.IsNaN(min[r.MetricIndex]) ? r.Value : Math.Min(min[r.MetricIndex], r.Value);
        max[r.MetricIndex] = double.IsNaN(max[r.MetricIndex]) ? r.Value : Math.Max(max[r.MetricIndex], r.Value);
    }
    long wait = (tick + 1) * 1000L - clock.ElapsedMilliseconds;
    if (tick < seconds && wait > 0) Thread.Sleep((int)wait);
}

var snapshot = InventoryService.Capture(lhm.DriverAvailable);
var inv = CultureInfo.InvariantCulture;
var md = new StringBuilder();
md.AppendLine("# Volt sensor coverage report");
md.AppendLine();
md.AppendLine($"- Windows: {snapshot.Os.Name} {snapshot.Os.DisplayVersion}, build {snapshot.Os.Build}");
md.AppendLine($"- CPU: {snapshot.Cpu.Name} ({snapshot.Cpu.Cores} cores / {snapshot.Cpu.Threads} threads)");
md.AppendLine($"- Board: {snapshot.Board.Manufacturer} {snapshot.Board.Product}, BIOS {snapshot.Board.BiosVersion} ({snapshot.Board.BiosDate})");
foreach (var gpu in snapshot.Gpus) md.AppendLine($"- GPU: {gpu.Name}, driver {gpu.DriverVersion} ({gpu.DriverDate})");
foreach (var disk in snapshot.Disks) md.AppendLine($"- Disk: {disk.Model} ({disk.Interface} {disk.MediaType})");
md.AppendLine($"- Elevated: {(ProcessInfo.IsElevated() ? "yes" : "no")}; PawnIO driver installed: {(LhmSource.IsDriverInstalled() ? "yes" : "no")}");
md.AppendLine($"- Sources opened in {openTimer.ElapsedMilliseconds} ms; poll time avg {pollMs.DefaultIfEmpty(0).Average().ToString("0.0", inv)} ms, max {pollMs.DefaultIfEmpty(0).Max().ToString("0.0", inv)} ms over {pollMs.Count} polls");
md.AppendLine();
md.AppendLine("## Sources");
md.AppendLine();
foreach (var status in hub.SourceStatuses) md.AppendLine($"- {status.Name}: {status.Health}{(status.DetailKey is null ? "" : $" ({status.DetailKey})")}");
md.AppendLine();
md.AppendLine("## Metrics");

foreach (var device in hub.Devices)
{
    md.AppendLine();
    md.AppendLine($"### {device.Name} ({device.Kind}, `{device.Key}`)");
    md.AppendLine();
    md.AppendLine("| Metric | Unit | Source | State | Valid polls | Min | Max |");
    md.AppendLine("|---|---|---|---|---|---|---|");
    for (int i = 0; i < count; i++)
    {
        var m = hub.Metrics[i];
        if (m.DeviceKey != device.Key) continue;
        string state = !reported[i] ? "not reported" : ok[i] > 0 ? "OK" : last[i].ToString();
        string range(double v) => double.IsNaN(v) ? "" : v.ToString(m.Kind == MetricKind.Voltage ? "0.000" : "0.#", inv);
        md.AppendLine($"| {m.Name} | {m.Unit} | {m.Source} | {state} | {ok[i]}/{(m.IntervalSeconds > 0 ? Math.Max(seen[i], ok[i]) : seconds)} | {range(min[i])} | {range(max[i])} |");
    }
}

md.AppendLine();
md.AppendLine("## Checks that cannot run on this machine");
md.AppendLine();
void Requires(string rule, params MetricRole[] roles)
{
    var missing = roles.Where(role => !Enumerable.Range(0, count).Any(i => hub.Metrics[i].Role == role && ok[i] > 0)).ToList();
    md.AppendLine(missing.Count == 0 ? $"- `{rule}`: can run" : $"- `{rule}`: NOT CHECKED, no valid data for {string.Join(", ", missing)}");
}
Requires("thermal-throttle", MetricRole.ThermalThrottleFlag);
Requires("commit-high", MetricRole.CommitUsed, MetricRole.CommitLimit);
Requires("disk-health", MetricRole.DiskHealth);
md.AppendLine("- `data-gap`: can run");

string text = md.ToString();
if (output is null) Console.Write(text);
else
{
    File.WriteAllText(output, text, new UTF8Encoding(false));
    Console.WriteLine($"Saved to {Path.GetFullPath(output)}");
}
return 0;
