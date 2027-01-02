using Volt.Bench;

namespace Volt.Tests;

public class BenchTests
{
    [Fact]
    public void Kernels_are_deterministic()
    {
        Assert.Equal(Kernels.Integer(42, 10_000), Kernels.Integer(42, 10_000));
        Assert.NotEqual(Kernels.Integer(42, 10_000), Kernels.Integer(43, 10_000));
        Assert.Equal(Kernels.Mandelbrot(3), Kernels.Mandelbrot(3));
        Assert.True(Kernels.Mandelbrot(3).Iterations > Kernels.FloatSide * Kernels.FloatSide);
    }

    [Fact]
    public unsafe void Pointer_chain_visits_every_line_exactly_once_per_cycle()
    {
        using var buffer = new NativeBuffer(64 * 1024);
        Kernels.BuildChain(buffer.Pointer, buffer.Length, 1);
        long lines = buffer.Length / 64;
        var seen = new HashSet<long>();
        byte* p = buffer.Pointer;
        for (long i = 0; i < lines; i++)
        {
            Assert.True(seen.Add(p - buffer.Pointer));
            p = *(byte**)p;
        }
        Assert.Equal(buffer.Pointer - buffer.Pointer, p - buffer.Pointer);
    }

    [Fact]
    public void Score_is_geometric_mean_against_reference_and_inverts_latency()
    {
        var results = BenchScore.Reference.Select(p => new BenchResult
        {
            Id = p.Key, Category = BenchScore.CategoryOf(p.Key), Median = p.Value, Samples = [p.Value],
            HigherIsBetter = !p.Key.EndsWith("latency", StringComparison.Ordinal),
        }).ToList();
        var scores = BenchScore.Compute(results);
        Assert.Equal(1000, scores.Overall);
        Assert.Equal(1000, scores.Cpu);
        Assert.Equal(1000, scores.Disk);

        // Twice the bandwidth and half the latency both mean "twice as good".
        foreach (var r in results.Where(r => r.Category == BenchCategory.Memory))
            r.Median = r.HigherIsBetter ? r.Median * 2 : r.Median / 2;
        Assert.Equal(2000, BenchScore.Compute(results).Memory);
    }

    [Fact]
    public void Score_is_withheld_when_a_test_of_the_category_is_missing_or_failed()
    {
        var results = BenchScore.Reference.Select(p => new BenchResult
        {
            Id = p.Key, Category = BenchScore.CategoryOf(p.Key), Median = p.Value, Samples = [p.Value],
            HigherIsBetter = !p.Key.EndsWith("latency", StringComparison.Ordinal),
        }).ToList();
        results.Single(r => r.Id == "cpu.fp.mt").Error = "failed";
        results.RemoveAll(r => r.Id == "disk.4k.write");
        var scores = BenchScore.Compute(results);
        Assert.Null(scores.Cpu);
        Assert.Null(scores.Overall);
        Assert.Null(scores.Disk);
        Assert.Equal(1000, scores.Memory);
    }

    [Fact]
    public void Runner_reports_median_and_spread_and_honours_cancellation()
    {
        var context = new BenchContext { RunSeconds = 0.05, Threads = 2 };
        var report = BenchRunner.Run([new CpuIntegerTest(multi: false), new CpuFloatTest(multi: true)], context);
        Assert.False(report.Cancelled);
        Assert.All(report.Results, r =>
        {
            Assert.True(r.Ok, r.Error);
            Assert.Equal(5, r.Samples.Length);
            Assert.InRange(r.Median, r.Min, r.Max);
        });
        Assert.Equal(2, report.Results.Single(r => r.Id == "cpu.fp.mt").Threads);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelled = BenchRunner.Run([new CpuIntegerTest(multi: false)], new BenchContext { RunSeconds = 0.05, Cancellation = cts.Token });
        Assert.True(cancelled.Cancelled);
        Assert.Empty(cancelled.Results);
    }

    [Fact]
    public void Median_of_even_and_odd_sets()
    {
        Assert.Equal(2, BenchRunner.Median([1, 2, 3]));
        Assert.Equal(2.5, BenchRunner.Median([1, 2, 3, 4]));
    }

    [Fact]
    public void Stress_test_runs_clean_and_stops_on_time_limit()
    {
        // On a busy server the threads may not get a turn within 1.5 seconds; then it runs for longer, and has to end by itself each time.
        StressStatus status = default!;
        foreach (double seconds in new[] { 1.5, 15, 60 })
        {
            using var test = new StressTest(new StressOptions { Threads = 2, Memory = true, MemoryShare = 0.1, MemoryReserveBytes = 0, Duration = TimeSpan.FromSeconds(seconds) });
            using var done = new ManualResetEventSlim();
            test.Stopped += _ => done.Set();
            test.Start(availableMemoryBytes: 1L << 30);
            Assert.True(done.Wait(TimeSpan.FromMinutes(4)));
            status = test.Status();
            Assert.Equal(StressStopReason.TimeLimit, status.StopReason);
            Assert.Equal(0, status.Errors);
            if (status.CpuChunks > 0 && status.MemoryPasses > 0) break;
        }
        Assert.True(status.CpuChunks > 0);
        Assert.True(status.MemoryPasses > 0);
    }

    [Fact]
    public void Stress_test_detects_a_wrong_result_and_stops()
    {
        using var test = new StressTest(new StressOptions { Threads = 1, Memory = false, Duration = TimeSpan.FromMinutes(15) });
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        test.Start(0);
        test.InjectReferenceFault();
        Assert.True(done.Wait(TimeSpan.FromMinutes(20)));
        var status = test.Status();
        Assert.Equal(StressStopReason.Error, status.StopReason);
        Assert.True(status.Errors >= 1);
        Assert.Contains(status.RecentErrors, e => e.Kind == "integer");
    }

    [Fact]
    public void Stress_test_stops_at_the_temperature_limit()
    {
        using var test = new StressTest(new StressOptions { Threads = 1, Memory = false, TemperatureLimit = 90, Duration = TimeSpan.FromMinutes(1) }, () => 91);
        using var done = new ManualResetEventSlim();
        test.Stopped += _ => done.Set();
        test.Start(0);
        Assert.True(done.Wait(TimeSpan.FromMinutes(4)));
        Assert.Equal(StressStopReason.Temperature, test.Status().StopReason);
    }
}
