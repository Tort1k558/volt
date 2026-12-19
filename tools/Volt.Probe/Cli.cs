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
                "cpu" => BenchCategory.Cpu, "mem" or "memory" => BenchCategory.Memory, "cache" => BenchCategory.Cache, "disk" => BenchCategory.Disk,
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
