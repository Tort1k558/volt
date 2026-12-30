using System.Globalization;
using System.Text.Json;
using Volt.Bench;
using Volt.Windows.Inventory;

internal static class Cli
{
    public static int Bench(string[] args)
    {
        var categories = args.Length > 0
            ? args[0].Split(',').Select(c => c.Trim().ToLowerInvariant() switch
            {
                "cpu" => BenchCategory.Cpu, "cpux" or "ext" => BenchCategory.CpuExtended, "gpu" => BenchCategory.Gpu, "mem" or "memory" => BenchCategory.Memory, "cache" => BenchCategory.Cache, "disk" => BenchCategory.Disk,
                _ => throw new ArgumentException($"Unknown category '{c}'."),
            }).ToArray()
            : [BenchCategory.Cpu, BenchCategory.Memory, BenchCategory.Cache];
        var cpu = ExtendedInventory.ReadCpu();
        var caches = new CacheSizes(
            cpu.CacheInstance(1) is > 0 and var l1 ? l1 : CacheSizes.Fallback.L1Data,
            cpu.CacheInstance(2) is > 0 and var l2 ? l2 : CacheSizes.Fallback.L2,
            cpu.CacheInstance(3) is > 0 and var l3 ? l3 : CacheSizes.Fallback.L3,
            Math.Max(1, cpu.Caches.Where(c => c.Level == 3).Sum(c => c.Count)));
        Console.WriteLine($"CPU: {cpu.Name}; caches L1d {caches.L1Data / 1024} KB, L2 {caches.L2 / 1024} KB, L3 {caches.L3 >> 20} MB x{caches.L3Instances}; features: {string.Join(' ', cpu.Features)}");

        var context = new BenchContext { Caches = caches, DiskDirectory = args.Length > 1 ? args[1] : Path.GetTempPath() };
        var tests = BenchRunner.CreateSuite(categories);
        if (categories.Contains(BenchCategory.Gpu))
        {
            var adapter = Volt.Gpu.GpuDevice.Enumerate().FirstOrDefault();
            Console.WriteLine(adapter is null ? "GPU: none" : $"GPU: {adapter.Name}, {adapter.DedicatedBytes >> 20} MB");
            if (adapter is not null) tests.AddRange(Volt.Gpu.GpuBench.CreateSuite(adapter));
        }
        var report = BenchRunner.Run(tests, context, new Progress<BenchProgress>(p =>
        {
            if (p.Run == 0) Console.Error.WriteLine($"[{p.Index + 1}/{p.Count}] {p.TestId}");
        }));
        var inv = CultureInfo.InvariantCulture;
        Console.WriteLine($"{"Test",-20} {"Median",12} {"Min",12} {"Max",12} {"Spread",8}  Unit");
        foreach (var r in report.Results)
        {
            if (!r.Ok) { Console.WriteLine($"{r.Id,-20} ERROR {r.Error}"); continue; }
            Console.WriteLine($"{r.Id,-20} {r.Median.ToString("0.###", inv),12} {r.Min.ToString("0.###", inv),12} {r.Max.ToString("0.###", inv),12} {(r.Spread * 100).ToString("0.0", inv),7}%  {r.Unit}");
        }
        Console.WriteLine($"Scores (formula v{report.Scores.FormulaVersion}): overall {report.Scores.Overall}, CPU {report.Scores.Cpu}, memory {report.Scores.Memory}, cache {report.Scores.Cache}, disk {report.Scores.Disk}");
        Console.WriteLine($"Duration {report.DurationSeconds:0} s");
        File.WriteAllText("bench-result.json", JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    /// <summary>Looks into all driver calls of 20 µs and more, to check on a healthy PC what otherwise happens only on a sick one.</summary>
    private static int Inside(string[] args)
    {
        using var watch = new Volt.Windows.Latency.InsideWatch(20);
        Thread.Sleep(15_000);
        var all = watch.Finish();
        var lines = new List<string> { $"looks={watch.Looks}" };
        foreach (var (routine, by) in all.OrderByDescending(a => a.Value.Values.Sum()))
            lines.Add($"{routine,-20} {string.Join(", ", by.OrderByDescending(b => b.Value).Select(b => $"{b.Key} {b.Value}"))}   behind: {Volt.Core.Analysis.DriverDelays.Behind(routine, by)}");
        if (args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) is { } file) File.WriteAllLines(file, lines); else lines.ForEach(Console.WriteLine);
        return 0;
    }

    public static int Dpc(string[] args)
    {
        if (args.Contains("--inside")) return Inside(args);
        // "--low": 40 µs count as long, so that a healthy PC goes the whole way of a sick one; two moments are pointed out.
        bool low = args.Contains("--low");
        var begun = DateTime.UtcNow;
        var r = low ? Volt.Windows.Latency.DpcMonitor.Measure(TimeSpan.FromSeconds(20), said: () => [begun.AddSeconds(6), begun.AddSeconds(14)], longUs: 40) : Volt.Windows.Latency.DpcMonitor.Measure(TimeSpan.FromSeconds(10));
        var lines = new List<string> { $"error={r.Error} seconds={r.Seconds:0.0} dpc={r.TotalDpc} isr={r.TotalIsr} maxDpc={r.MaxDpcUs:0} maxIsr={r.MaxIsrUs:0}" };
        foreach (var d in r.Drivers.Take(15))
            lines.Add($"{d.Driver,-24} dpc {d.DpcCount,7} max {d.DpcMaxUs,7:0.0} us  isr {d.IsrCount,7} max {d.IsrMaxUs,7:0.0} us  cpu {d.CpuShare(r.Seconds) * 100:0.000}%");
        if (low)
        {
            lines.Add($"long delays {r.Delays.Count}, pointed out at {string.Join(" and ", r.SaidMs.Select(ms => $"{ms:0} ms"))} of the trace, matched {Volt.Core.Analysis.DriverDelays.Match(r.SaidMs, r.Delays, r.Seconds)}");
            foreach (var (routine, by) in r.Inside) lines.Add($"inside {routine}: {string.Join(", ", by.OrderByDescending(b => b.Value).Take(4).Select(b => $"{b.Key} {b.Value}"))}, behind it {Volt.Core.Analysis.DriverDelays.Behind(routine, by)}");
        }
        foreach (var l in lines) Console.WriteLine(l);
        if (args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) is { } file) File.WriteAllLines(file, lines);
        return 0;
    }

    public static int Frames()
    {
        using var capture = new Volt.Windows.Frames.PresentMonCapture();
        Console.WriteLine($"PresentMon: {Volt.Windows.Frames.PresentMonCapture.Locate() ?? "not found"}");
        int count = 0;
        capture.FrameReceived += _ => Interlocked.Increment(ref count);
        Console.WriteLine($"start: {capture.Start()} {capture.LastError}");
        var source = new Volt.Windows.Frames.FrameSource(capture);
        using var hub = new Volt.Core.Sampling.SensorHub([source]);
        hub.Open();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 6; i++)
        {
            Thread.Sleep(1000);
            var frame = hub.PollOnce(sw.ElapsedMilliseconds, DateTime.UtcNow);
            Console.WriteLine($"running {capture.Running} frames {count} target {source.CurrentTargetName} readings {string.Join(" ", frame.Readings.Select(r => $"{r.MetricIndex}={r.Value:0.0}/{r.Status}"))} statuses {string.Join(",", hub.SourceStatuses.Select(s => s.Health))}");
        }
        return 0;
    }

    public static int Latency()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var p in LatencyProbe.MeasureCurve(LatencyProbe.CurveSizes()))
            Console.WriteLine($"{(p.Bytes >= 1 << 20 ? $"{p.Bytes >> 20} MB" : $"{p.Bytes >> 10} KB"),10} {p.Nanoseconds,8:0.00} ns");
        Console.WriteLine($"curve {sw.Elapsed.TotalSeconds:0} s");
        sw.Restart();
        int n = Environment.ProcessorCount;
        var m = LatencyProbe.MeasureCoreToCore(n);
        Console.Write("     ");
        for (int j = 0; j < n; j++) Console.Write($"{j,5}");
        Console.WriteLine();
        for (int i = 0; i < n; i++)
        {
            Console.Write($"{i,5}");
            for (int j = 0; j < n; j++) Console.Write(double.IsNaN(m[i, j]) ? "    -" : $"{m[i, j],5:0}");
            Console.WriteLine();
        }
        Console.WriteLine($"core-to-core {sw.Elapsed.TotalSeconds:0} s");
        return 0;
    }

    public static int GpuStress(string[] args)
    {
        int seconds = args.Length > 0 && int.TryParse(args[0], out int s) ? s : 20;
        var adapter = Volt.Gpu.GpuDevice.Enumerate().First();
        using var test = new Volt.Gpu.GpuStressTest(adapter, new Volt.Gpu.GpuStressOptions { Duration = TimeSpan.FromSeconds(seconds), VramShare = 0.5 });
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        test.Start();
        while (!done.Wait(2000))
        {
            var st = test.Status();
            Console.WriteLine($"{st.Elapsed:mm\\:ss} compute passes {st.ComputePasses} err {st.ComputeErrors}; vram {st.VramBytes >> 20} MB passes {st.VramPasses} err {st.VramErrors}");
        }
        var f = test.Status();
        Console.WriteLine($"Stopped: {f.StopReason} {f.Detail}; compute {f.ComputePasses}/{f.ComputeErrors}; vram {f.VramPasses}/{f.VramErrors}");
        return 0;
    }

    public static int Stress(string[] args)
    {
        int seconds = args.Length > 0 && int.TryParse(args[0], out int s) ? s : 20;
        var mem = GC.GetGCMemoryInfo();
        long available = mem.TotalAvailableMemoryBytes - mem.MemoryLoadBytes;
        using var test = new StressTest(new StressOptions { Duration = TimeSpan.FromSeconds(seconds), MemoryShare = 0.3 });
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        test.Start(available);
        while (!done.Wait(2000))
        {
            var st = test.Status();
            Console.WriteLine($"{st.Elapsed:mm\\:ss} cpu chunks {st.CpuChunks}, ram {st.MemoryBytesAllocated >> 20} MB, tested {st.MemoryBytesTested >> 30} GB, errors {st.Errors}");
        }
        var final = test.Status();
        Console.WriteLine($"Stopped: {final.StopReason}; errors {final.Errors}; cpu chunks {final.CpuChunks}; memory passes {final.MemoryPasses}");
        return final.Errors == 0 ? 0 : 2;
    }
}
