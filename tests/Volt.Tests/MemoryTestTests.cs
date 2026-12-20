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
        Assert.True(done.Wait(TimeSpan.FromMinutes(1)));
        var s = t.Status();
        Assert.Equal("done", reason);
        Assert.Equal(0, s.Errors);
        Assert.True(s.TestedBytes >= t.AllocatedBytes * MemoryTest.Tests.Length);
    }

    [Fact]
    public void Flipped_bits_are_the_xor() => Assert.Equal(0b1010UL, new MemoryError(1, "random", 0, 0b1100, 0b0110).Flipped);
}
