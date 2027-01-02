using System.Diagnostics;
using System.Runtime.InteropServices;
using Volt.Core.Model;

namespace Volt.Bench;

public enum BenchCategory { Cpu = 0, Memory = 1, Cache = 2, Disk = 3, CpuExtended = 4, Gpu = 5 }

/// <summary>
/// Cache sizes in bytes, per instance: L1/L2 of one core, L3 of one slice shared by a group of cores.
/// Some processors have several L3 instances (for example one per AMD CCX); a thread only sees its own.
/// </summary>
public sealed record CacheSizes(long L1Data, long L2, long L3, int L3Instances = 1)
{
    public static readonly CacheSizes Fallback = new(32 * 1024, 512 * 1024, 8 * 1024 * 1024);
}

public sealed class BenchContext
{
    public int Threads { get; init; } = Environment.ProcessorCount;
    /// <summary>Target length of one measured run.</summary>
    public double RunSeconds { get; init; } = 1.0;
    public CacheSizes Caches { get; init; } = CacheSizes.Fallback;
    public string DiskDirectory { get; init; } = Path.GetTempPath();
    public long DiskFileBytes { get; init; } = 1L << 30;
    public CancellationToken Cancellation { get; init; }

    internal DiskTestFile? DiskFile { get; set; }
}

/// <summary>One benchmark. <see cref="Measure"/> performs one timed run and returns the value in <see cref="Unit"/>.</summary>
public abstract class BenchTest
{
    public abstract string Id { get; }
    public abstract BenchCategory Category { get; }
    public abstract string Unit { get; }
    public virtual bool HigherIsBetter => true;
    /// <summary>Measured runs after one warm-up run.</summary>
    public virtual int Runs => 5;
    /// <summary>Multi-threaded tests use every logical processor of the context.</summary>
    public virtual bool MultiThreaded => false;

    public virtual void Prepare(BenchContext context) { }
    public abstract double Measure(BenchContext context);
    public virtual void Cleanup() { }

    /// <summary>Prevents the JIT from removing work whose result is otherwise unused.</summary>
    protected static long Sink;

    protected static void Consume(long value) => Interlocked.Add(ref Sink, value);
}

public sealed class BenchResult
{
    public string Id { get; set; } = "";
    public BenchCategory Category { get; set; }
    public string Unit { get; set; } = "";
    public bool HigherIsBetter { get; set; } = true;
    public int Threads { get; set; }
    public double Median { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }
    /// <summary>(max − min) / median, as a share.</summary>
    public double Spread { get; set; }
    public double[] Samples { get; set; } = [];
    public string? Error { get; set; }

    public bool Ok => Error is null && Samples.Length > 0;
}

public sealed class BenchScores
{
    public int FormulaVersion { get; set; } = BenchScore.FormulaVersion;
    public double? Overall { get; set; }
    public double? Cpu { get; set; }
    public double? Memory { get; set; }
    public double? Cache { get; set; }
    public double? Disk { get; set; }
    public double? CpuExtended { get; set; }
    public double? Gpu { get; set; }
}

public sealed class BenchReport
{
    public const int SchemaVersion = 1;
    public string Format { get; set; } = "volt-benchmark";
    public int Schema { get; set; } = SchemaVersion;
    public int MethodVersion { get; set; } = BenchRunner.MethodVersion;
    public long Id { get; set; }
    public DateTime StartedUtc { get; set; }
    public double DurationSeconds { get; set; }
    public string AppVersion { get; set; } = "";
    public string Runtime { get; set; } = RuntimeInformation.FrameworkDescription;
    public int LogicalProcessors { get; set; } = Environment.ProcessorCount;
    public int VectorBits { get; set; } = System.Numerics.Vector<byte>.Count * 8;
    public string DiskDirectoryRoot { get; set; } = "";
    public bool Cancelled { get; set; }
    public List<BenchResult> Results { get; set; } = [];
    public BenchScores Scores { get; set; } = new();
    public ConfigSnapshot? Snapshot { get; set; }
    /// <summary>Null in runs of versions that did not look yet.</summary>
    public BenchCircumstances? Circumstances { get; set; }
    /// <summary>Parts were slower than usual and measured once more, see <see cref="BenchCompare.TakeBetter"/>.</summary>
    public bool Repeated { get; set; }
}

public readonly record struct BenchProgress(int Index, int Count, string TestId, int Run, int Runs);

public static class BenchRunner
{
    /// <summary>Bumped whenever a kernel, a buffer size or the timing changes. Results of different versions are not comparable.</summary>
    public const int MethodVersion = 1;

    public static List<BenchTest> CreateSuite(IEnumerable<BenchCategory> categories)
    {
        var set = categories.ToHashSet();
        var tests = new List<BenchTest>();
        if (set.Contains(BenchCategory.Cpu))
        {
            tests.Add(new CpuIntegerTest(multi: false));
            tests.Add(new CpuIntegerTest(multi: true));
            tests.Add(new CpuFloatTest(multi: false));
            tests.Add(new CpuFloatTest(multi: true));
            tests.Add(new CpuSimdTest());
        }
        if (set.Contains(BenchCategory.CpuExtended))
        {
            tests.Add(new CompressionTest(decompress: false));
            tests.Add(new CompressionTest(decompress: true));
            tests.Add(new AesTest());
            tests.Add(new Sha256Test());
            tests.Add(new SortTest());
            tests.Add(new RayTraceTest());
        }
        if (set.Contains(BenchCategory.Memory))
        {
            tests.Add(new MemoryBandwidthTest(MemoryOp.Read));
            tests.Add(new MemoryBandwidthTest(MemoryOp.Write));
            tests.Add(new MemoryBandwidthTest(MemoryOp.Copy));
            tests.Add(new LatencyTest(CacheLevel.Memory));
        }
        if (set.Contains(BenchCategory.Cache))
        {
            foreach (var level in new[] { CacheLevel.L1, CacheLevel.L2, CacheLevel.L3 })
            {
                tests.Add(new CacheReadTest(level));
                tests.Add(new LatencyTest(level));
            }
        }
        if (set.Contains(BenchCategory.Disk))
        {
            tests.Add(new DiskTest(DiskOp.SequentialWrite));
            tests.Add(new DiskTest(DiskOp.SequentialRead));
            tests.Add(new DiskTest(DiskOp.Random4KRead));
            tests.Add(new DiskTest(DiskOp.Random4KReadT8));
            tests.Add(new DiskTest(DiskOp.Random4KWrite));
        }
        return tests;
    }

    public static BenchReport Run(IReadOnlyList<BenchTest> tests, BenchContext context, IProgress<BenchProgress>? progress = null)
    {
        var report = new BenchReport { StartedUtc = DateTime.UtcNow };
        if (tests.Any(t => t.Category == BenchCategory.Disk))
            report.DiskDirectoryRoot = Path.GetPathRoot(Path.GetFullPath(context.DiskDirectory)) ?? "";
        var clock = Stopwatch.StartNew();
        var previousPriority = Thread.CurrentThread.Priority;
        try
        {
            for (int i = 0; i < tests.Count; i++)
            {
                if (context.Cancellation.IsCancellationRequested) { report.Cancelled = true; break; }
                var test = tests[i];
                var result = new BenchResult
                {
                    Id = test.Id, Category = test.Category, Unit = test.Unit, HigherIsBetter = test.HigherIsBetter,
                    Threads = test.MultiThreaded ? context.Threads : 1,
                };
                var samples = new List<double>();
                try
                {
                    progress?.Report(new BenchProgress(i, tests.Count, test.Id, 0, test.Runs));
                    test.Prepare(context);
                    test.Measure(context); // warm-up: JIT, caches, turbo ramp
                    for (int run = 1; run <= test.Runs; run++)
                    {
                        if (context.Cancellation.IsCancellationRequested) break;
                        progress?.Report(new BenchProgress(i, tests.Count, test.Id, run, test.Runs));
                        double value = test.Measure(context);
                        if (double.IsFinite(value) && value > 0) samples.Add(value);
                    }
                }
                catch (OperationCanceledException)
                {
                    report.Cancelled = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException or InvalidOperationException)
                {
                    result.Error = ex.GetType().Name + ": " + ex.Message;
                }
                finally
                {
                    try { test.Cleanup(); } catch (Exception) { /* best effort */ }
                }

                if (context.Cancellation.IsCancellationRequested) report.Cancelled = true;
                if (samples.Count > 0 && !(report.Cancelled && samples.Count < test.Runs))
                {
                    var sorted = samples.Order().ToArray();
                    result.Samples = samples.ToArray();
                    result.Median = Median(sorted);
                    result.Min = sorted[0];
                    result.Max = sorted[^1];
                    result.Spread = result.Median > 0 ? (result.Max - result.Min) / result.Median : 0;
                }
                else if (result.Error is null && !report.Cancelled)
                {
                    result.Error = "No valid measurement";
                }
                if (result.Ok || result.Error is not null) report.Results.Add(result);
                if (report.Cancelled) break;
            }
        }
        finally
        {
            context.DiskFile?.Dispose();
            context.DiskFile = null;
            Thread.CurrentThread.Priority = previousPriority;
        }
        report.DurationSeconds = clock.Elapsed.TotalSeconds;
        report.Scores = BenchScore.Compute(report.Results);
        return report;
    }

    public static double Median(double[] sorted) =>
        sorted.Length == 0 ? double.NaN : sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2;

    /// <summary>
    /// Runs <paramref name="chunk"/> on <paramref name="threads"/> dedicated threads until <paramref name="seconds"/>
    /// have passed and returns the total rate in units per second (sum of per-thread rates).
    /// </summary>
    internal static double Rate(int threads, double seconds, Func<int, long> chunk, CancellationToken cancellation)
    {
        threads = Math.Max(1, threads);
        var rates = new double[threads];
        Exception? failure = null;
        using var start = new Barrier(threads);
        var workers = new Thread[threads];
        for (int t = 0; t < threads; t++)
        {
            int index = t;
            workers[t] = new Thread(() =>
            {
                try
                {
                    start.SignalAndWait();
                    long units = 0;
                    long begin = Stopwatch.GetTimestamp();
                    long limit = begin + (long)(seconds * Stopwatch.Frequency);
                    long now;
                    do
                    {
                        units += chunk(index);
                        now = Stopwatch.GetTimestamp();
                    } while (now < limit && !cancellation.IsCancellationRequested);
                    rates[index] = units / ((now - begin) / (double)Stopwatch.Frequency);
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            }, 1 << 20) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Volt.Bench" };
            workers[t].Start();
        }
        foreach (var w in workers) w.Join();
        if (failure is not null) throw new InvalidOperationException("A benchmark thread failed.", failure);
        cancellation.ThrowIfCancellationRequested();
        return rates.Sum();
    }
}

/// <summary>
/// Volt Score: 1000 × geometric mean of (result / reference) over the tests of a category; for lower-is-better
/// tests the ratio is inverted. The reference is the published reference machine (docs/BENCHMARKS.md).
/// A score is given only when every test of its category produced a result.
/// </summary>
public static class BenchScore
{
    public const int FormulaVersion = 1;

    /// <summary>Medians of the reference machine for <see cref="BenchRunner.MethodVersion"/> 1.</summary>
    public static readonly IReadOnlyDictionary<string, double> Reference = new Dictionary<string, double>
    {
        // Reference machine (docs/BENCHMARKS.md): AMD Ryzen 5 3600, 2×DDR4-3200 (16 + 8 GB), NVMe PCIe 3.0 SSD,
        // Windows 11 24H2, .NET 10.0.2. On that machine every category scores about 1000.
        ["cpu.int.1t"] = 444,
        ["cpu.int.mt"] = 3000,
        ["cpu.fp.1t"] = 412,
        ["cpu.fp.mt"] = 4600,
        ["cpu.simd.mt"] = 435,
        ["mem.read"] = 38.0,
        ["mem.write"] = 17.5,
        ["mem.copy"] = 18.8,
        ["mem.latency"] = 102.7,
        ["cache.l1.read"] = 945,
        ["cache.l1.latency"] = 0.96,
        ["cache.l2.read"] = 745,
        ["cache.l2.latency"] = 2.85,
        ["cache.l3.read"] = 580,
        ["cache.l3.latency"] = 10.75,
        ["disk.seq.write"] = 2020,
        ["disk.seq.read"] = 2100,
        ["disk.4k.read"] = 35,
        ["disk.4k.read.t8"] = 250,
        ["disk.4k.write"] = 60,
        // Extended CPU and GPU tests (added in 0.2; the GPU reference is an AMD Radeon RX 6700 XT, PCIe 3.0 x16).
        ["cpux.zip.mt"] = 264,
        ["cpux.unzip.mt"] = 9450,
        ["cpux.aes.mt"] = 22.1,
        ["cpux.sha256.mt"] = 19.2,
        ["cpux.sort.1t"] = 15.4,
        ["cpux.raytrace.mt"] = 71,
        ["gpu.fp32"] = 9140,
        ["gpu.vram.bw"] = 305,
        ["gpu.fill"] = 55,
        ["gpu.tris"] = 1.68,
        ["gpu.d3d12.fp32"] = 9320,
        ["gpu.upload"] = 13.8,
        ["gpu.download"] = 13.0,
    };
    public static BenchScores Compute(IReadOnlyList<BenchResult> results)
    {
        double? Category(params BenchCategory[] categories)
        {
            var ids = Reference.Keys.Where(id => categories.Contains(CategoryOf(id))).ToList();
            var ratios = new List<double>();
            foreach (string id in ids)
            {
                var r = results.FirstOrDefault(x => x.Id == id && x.Ok);
                if (r is null) return null;
                double ratio = r.HigherIsBetter ? r.Median / Reference[id] : Reference[id] / r.Median;
                ratios.Add(ratio);
            }
            if (ratios.Count == 0) return null;
            return Math.Round(1000 * Math.Exp(ratios.Average(Math.Log)));
        }

        var scores = new BenchScores
        {
            Cpu = Category(BenchCategory.Cpu),
            Memory = Category(BenchCategory.Memory),
            Cache = Category(BenchCategory.Cache),
            Disk = Category(BenchCategory.Disk),
            CpuExtended = Category(BenchCategory.CpuExtended),
            Gpu = Category(BenchCategory.Gpu),
        };
        // The overall score leaves the disk out: it depends on which drive the user picked.
        scores.Overall = Category(BenchCategory.Cpu, BenchCategory.Memory, BenchCategory.Cache);
        return scores;
    }

    public static BenchCategory CategoryOf(string id) => id.Split('.')[0] switch
    {
        "cpu" => BenchCategory.Cpu,
        "cpux" => BenchCategory.CpuExtended,
        "gpu" => BenchCategory.Gpu,
        "mem" => BenchCategory.Memory,
        "cache" => BenchCategory.Cache,
        _ => BenchCategory.Disk,
    };
}
