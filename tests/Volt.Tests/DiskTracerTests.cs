using Microsoft.Diagnostics.Tracing.Session;
using Volt.Windows.Latency;

namespace Volt.Tests;

/// <summary>A trace belongs to Windows: it goes on when nobody ends it. Real traces; without administrator rights there is nothing to test.</summary>
public class DiskTracerTests
{
    /// <summary>Called on the thread that measures, as soon as it has begun.</summary>
    private sealed class AtOnce(Action act) : IProgress<double> { public void Report(double value) => act(); }

    private static bool Rights => TraceEventSession.IsElevated() == true;
    private static bool Runs => TraceEventSession.GetActiveSessionNames().Contains(DiskTracer.SessionName);

    [Fact]
    public async Task Two_measurements_do_not_end_each_other()
    {
        if (!Rights) return;
        using var dir = new TempDir();
        Task Measure(double seconds) => Task.Run(() => DiskTracer.Measure(TimeSpan.FromSeconds(seconds), dir.Path, null, default));
        var first = Measure(3);
        await Task.Delay(1000);
        await Task.WhenAll(first, Measure(1)); // the first one used to fail: its file was gone
        Assert.Empty(Directory.GetFiles(dir.Path));
        Assert.False(Runs);
    }

    [Fact]
    public void Cancelled_it_leaves_nothing_behind()
    {
        if (!Rights) return;
        using var dir = new TempDir();
        using var stop = new CancellationTokenSource();
        // In the middle of it, and not by a timer: on a loaded server one came after the thirty seconds were over.
        Assert.ThrowsAny<OperationCanceledException>(() => DiskTracer.Measure(TimeSpan.FromSeconds(30), dir.Path, new AtOnce(stop.Cancel), stop.Token));
        Assert.Empty(Directory.GetFiles(dir.Path));
        Assert.False(Runs);
    }

    [Fact]
    public void What_a_killed_volt_has_left_is_ended_and_what_a_running_one_needs_stays()
    {
        using var dir = new TempDir();
        string dead = Path.Combine(dir.Path, "diskuse-111.etl"), alive = Path.Combine(dir.Path, "diskuse-222.etl"), other = Path.Combine(dir.Path, "diskuse-notes.etl");
        foreach (string f in new[] { dead, alive, other }) File.WriteAllText(f, "");
        Assert.Equal(1, DiskTracer.EndLeftOver(dir.Path, pid => pid == 222));
        Assert.Equal([alive, other], Directory.GetFiles(dir.Path).Order());
    }
}
