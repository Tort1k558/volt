using System.Diagnostics;
using Volt.Core.Sampling;

namespace Volt.Tests;

public class BackgroundRefreshTests
{
    [Fact]
    public void A_drive_that_hangs_does_not_hold_up_the_others()
    {
        using var release = new ManualResetEventSlim();
        int running = 0, most = 0;
        using var refresh = new BackgroundRefresh("test", () => { most = Math.Max(most, Interlocked.Increment(ref running)); release.Wait(); Interlocked.Decrement(ref running); });
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 5; i++) Assert.False(refresh.Request(TimeSpan.FromMilliseconds(20)));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
        Assert.True(refresh.Overdue > TimeSpan.FromMilliseconds(50));
        Assert.Equal(0, refresh.Completed);
        release.Set();
        Assert.True(SpinWait.SpinUntil(() => refresh.Completed == 1, TimeSpan.FromMinutes(1)));
        Assert.True(refresh.Request(TimeSpan.FromMinutes(1)));
        Assert.Equal(TimeSpan.Zero, refresh.Overdue);
        Assert.Equal((1, 2), (most, refresh.Completed));
    }

    [Fact]
    public void A_failed_reading_does_not_end_the_thread()
    {
        int calls = 0;
        using var refresh = new BackgroundRefresh("test", () => { if (++calls == 1) throw new IOException(); });
        Assert.True(refresh.Request(TimeSpan.FromMinutes(1)));
        Assert.True(refresh.Request(TimeSpan.FromMinutes(1)));
        Assert.Equal(2, calls);
    }
}
