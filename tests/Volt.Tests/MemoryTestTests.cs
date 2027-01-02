using Volt.Bench;

namespace Volt.Tests;

public class MemoryTestTests
{
    [Fact]
    public void Small_run_completes_all_algorithms_without_errors()
    {
        using var t = new MemoryTest(new MemoryTestOptions { Hold = TimeSpan.FromMilliseconds(20), Passes = 1, Threads = 2 });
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
    [InlineData("hold")]
    public unsafe void Every_algorithm_notices_a_bad_cell(string algorithm)
    {
        using var t = new MemoryTest(new MemoryTestOptions { Hold = TimeSpan.FromMilliseconds(20), Passes = 0, Threads = 1 });
        using var stop = new CancellationTokenSource();
        t.Start(64L << 20);
        var (ptr, bytes) = t.Blocks[0];
        long word = bytes / 8 / 4 * 3 + 5;
        var cell = (long*)ptr + word;
        var damage = new Thread(() => { while (!stop.IsCancellationRequested) { long now = Volatile.Read(ref *cell); Interlocked.CompareExchange(ref *cell, now ^ (1L << 37 | 1L << 12), now); Thread.SpinWait(50); } }) { IsBackground = true };
        damage.Start();
        var found = new List<MemoryError>();
        var limit = System.Diagnostics.Stopwatch.StartNew();
        while (limit.Elapsed < TimeSpan.FromMinutes(15) && found.Count == 0) { found = t.Status().Recent.Where(e => e.Test == algorithm).ToList(); Thread.Sleep(5); }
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
        using var t = new MemoryTest(new MemoryTestOptions { Hold = TimeSpan.FromMilliseconds(20), Passes = 1, Threads = 2 });
        using var done = new ManualResetEventSlim();
        t.Stopped += _ => done.Set();
        t.Start(64L << 20);
        double last = 0;
        while (!done.IsSet) { double p = t.Status().Progress; Assert.True(p >= last - 1e-9, $"{p} after {last}"); last = p; }
        Assert.Equal(1, t.Status().Progress, 6);
    }

    [Fact]
    public unsafe void Data_damaged_before_the_copy_is_noticed()
    {
        var data = new ulong[4096];
        var found = new List<(long At, ulong Flipped)>();
        fixed (ulong* p = data) { ulong* q = p; MemoryTest.MoveBlock(p, data.Length, 77, (w, expected, actual) => found.Add((w, expected ^ actual)), written: () => q[7] ^= 1UL << 20); }
        // Both halves are equal, and both are wrong.
        Assert.Equal([(2048 + 7, 1UL << 20), (7, 1UL << 20)], found);
    }

    /// <summary>Memory at its limit gives a wrong value once and the right one when asked again.</summary>
    [Fact]
    public unsafe void An_error_that_is_gone_at_the_second_look_is_still_reported()
    {
        var data = new ulong[64];
        var found = new List<long>();
        fixed (ulong* p = data)
        {
            ulong* q = p;
            (q[20], q[22]) = (1, 4);
            MemoryTest.Verify(p, data.Length, 0, 0, (w, expected, actual) => { (q[20], q[22]) = (0, 0); if (actual != expected) found.Add(w); });
        }
        Assert.Equal([20L, 22L], found);
    }

    private static readonly DateTime Start = new(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);
    private static MemoryTestStatus State(long errors) => new(true, 3, "random", 0.25, 61L << 30, 0, errors, [], new Dictionary<int, long>(), TimeSpan.FromMinutes(24), null);

    [Fact]
    public void A_test_the_pc_did_not_survive_is_remembered_once()
    {
        using var dir = new TempDir();
        var note = new Volt.Desktop.Services.MemoryNote(dir.Path);
        note.Write(Start, State(0), 10, 1);
        var cut = note.Take(bootUtc: DateTime.UtcNow.AddMinutes(1))!.Value;
        Assert.Equal((true, 3, 10, 0L), (cut.PcWentDown, cut.Entry.Pass, cut.Entry.Passes, cut.Entry.Errors));
        Assert.Null(note.Take(DateTime.UtcNow.AddMinutes(1)));
        note.Write(Start, State(0), 10, 1);
        Assert.NotNull(note.Take(DateTime.UtcNow.AddMinutes(1), keep: true));
        Assert.NotNull(note.Take(DateTime.UtcNow.AddMinutes(1), keep: true)); // until it has been filed
        note.Clear();
        Assert.Null(note.Take(DateTime.UtcNow.AddMinutes(1)));
    }

    [Fact]
    public void Closing_volt_alone_proves_nothing_but_errors_count()
    {
        using var dir = new TempDir();
        var note = new Volt.Desktop.Services.MemoryNote(dir.Path);
        note.Write(Start, State(0), 10, 1);
        Assert.Null(note.Take(DateTime.UtcNow.AddHours(-9)));
        note.Write(Start, State(6), 10, 1);
        var found = note.Take(DateTime.UtcNow.AddHours(-9))!.Value;
        Assert.Equal((false, 6L), (found.PcWentDown, found.Entry.Errors));
        File.WriteAllText(Path.Combine(dir.Path, Volt.Desktop.Services.MemoryNote.FileName), "{ broken");
        Assert.Null(note.Take(DateTime.UtcNow));
    }

    [Fact]
    public void An_interrupted_test_is_no_pass() =>
        Assert.Null(Volt.Windows.Crashes.TestHistory.Read([], [new(Start, """{"errors":0,"minutes":40,"interrupted":true}""")], null).LastPassUtc);

    /// <summary>Tested memory is locked: without giving it back, whatever is opened during the test would get no memory.</summary>
    [Fact]
    public void Memory_other_programs_need_is_given_back_and_the_test_goes_on()
    {
        int asked = 0;
        // The first question is asked at the start; scarce for the second one only.
        using var t = new MemoryTest(new MemoryTestOptions { Hold = TimeSpan.FromMilliseconds(20), Passes = 1, Threads = 2, Share = 0.9 }) { Free = () => (Interlocked.Increment(ref asked) == 2 ? 100L << 20 : 8L << 30, 8L << 30) };
        using var done = new ManualResetEventSlim();
        t.Stopped += _ => done.Set();
        t.Start(320L << 20); // five blocks
        long before = t.Blocks.Sum(b => b.Bytes); // all of them, given back or not; two separate sums could miss one in between
        Assert.True(done.Wait(TimeSpan.FromMinutes(4)));
        var s = t.Status();
        Assert.Equal(("done", 0L), (s.StopReason, s.Errors));
        Assert.True(s.ReleasedBytes > 0 && s.ReleasedBytes + t.AllocatedBytes == before);
        Assert.Equal(1, s.Progress, 6);
    }

    [Fact]
    public void Something_is_always_left_to_test()
    {
        using var t = new MemoryTest(new MemoryTestOptions { Hold = TimeSpan.FromMilliseconds(20), Passes = 1, Threads = 2 }) { Free = () => (0, 0) };
        using var done = new ManualResetEventSlim();
        t.Stopped += _ => done.Set();
        t.Start(400L << 20);
        Assert.True(done.Wait(TimeSpan.FromMinutes(4)));
        Assert.True(t.AllocatedBytes > 0 && t.Status().Errors == 0);
    }

    [Theory]
    [InlineData(16, 30, 15.5)]
    [InlineData(16, 10, 8.5)] // no page file: the promise ends before the memory
    [InlineData(1, 0.5, 0)]
    public void Room_for_other_programs_stays(double memory, double promise, double most) =>
        Assert.Equal(most, MemoryTest.Most((long)(memory * (1L << 30)), (long)(promise * (1L << 30))) / (double)(1L << 30), 3);
}
