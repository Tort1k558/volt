using Volt.Bench;

namespace Volt.Tests;

public class MemoryTestTests
{
    [Fact]
    public void Small_run_completes_all_algorithms_without_errors()
    {
        using var t = new MemoryTest(new MemoryTestOptions { Passes = 1, Threads = 2 });
        string? reason = null;
        using var done = new ManualResetEventSlim();
        t.Stopped += r => { reason = r; done.Set(); };
        t.Start(64L << 20); // tests ~51 MB
        Assert.True(done.Wait(TimeSpan.FromMinutes(4)));
        var s = t.Status();
        Assert.Equal("done", reason);
        Assert.Equal(0, s.Errors);
        Assert.True(s.TestedBytes >= t.AllocatedBytes * MemoryTest.Tests.Length);
    }

    [Fact]
    public void Flipped_bits_are_the_xor() => Assert.Equal(0b1010UL, new MemoryError(1, "random", 0, 0b1100, 0b0110).Flipped);

    /// <summary>
    /// A test that never finds anything would pass every PC. Here another thread flips two bits again and again, whatever they
    /// hold (a bit stuck at the value that is written there anyway cannot be noticed by anyone); every algorithm has to notice it, and the place and the bit have to be right.
    /// </summary>
    [Theory]
    [InlineData("address")]
    [InlineData("walking")]
    [InlineData("inversions")]
    [InlineData("random")]
    [InlineData("blockmove")]
    [InlineData("checkerboard")]
    public unsafe void Every_algorithm_notices_a_bad_cell(string algorithm)
    {
        using var t = new MemoryTest(new MemoryTestOptions { Passes = 0, Threads = 1 });
        using var stop = new CancellationTokenSource();
        t.Start(64L << 20);
        var (ptr, bytes) = t.Blocks[0];
        long word = bytes / 8 / 4 * 3 + 5;
        var cell = (long*)ptr + word;
        var damage = new Thread(() => { while (!stop.IsCancellationRequested) { long now = Volatile.Read(ref *cell); Interlocked.CompareExchange(ref *cell, now ^ (1L << 37 | 1L << 12), now); Thread.SpinWait(50); } }) { IsBackground = true };
        damage.Start();
        var found = new List<MemoryError>();
        var limit = System.Diagnostics.Stopwatch.StartNew();
        while (limit.Elapsed < TimeSpan.FromMinutes(2) && found.Count == 0) { found = t.Status().Recent.Where(e => e.Test == algorithm).ToList(); Thread.Sleep(5); }
        stop.Cancel();
        damage.Join();
        t.Stop();
        Assert.NotEmpty(found);
        // The copy test may see the damage in the source half as well; both places are known.
        Assert.All(found, e => Assert.Contains(e.Offset, new[] { word * 8, (word - bytes / 16) * 8, (word + bytes / 16) * 8 }));
        Assert.All(found, e => Assert.Equal(0UL, e.Flipped & ~(1UL << 37 | 1UL << 12)));
    }

    [Fact]
    public void Progress_only_moves_forward_and_ends_at_the_end()
    {
        using var t = new MemoryTest(new MemoryTestOptions { Passes = 1, Threads = 2 });
        using var done = new ManualResetEventSlim();
        t.Stopped += _ => done.Set();
        t.Start(64L << 20);
        double last = 0;
        while (!done.IsSet) { double p = t.Status().Progress; Assert.True(p >= last - 1e-9, $"{p} after {last}"); last = p; }
        Assert.Equal(1, t.Status().Progress, 6);
    }
}
