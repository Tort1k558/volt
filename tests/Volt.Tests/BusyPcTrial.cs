using System.Diagnostics;
using System.Reflection;
using Volt.Bench;
using Volt.Gpu;

namespace Volt.Tests;

/// <summary>Only for the trial: how long does a healthy but full PC leave the watchers without a sign of life?</summary>
public class BusyPcTrial(Xunit.Abstractions.ITestOutputHelper output)
{
    private static List<Process> Load(int perCore, string priority) => [.. Enumerable.Range(0, perCore * Environment.ProcessorCount).Select(_ =>
        Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -Command \"(Get-Process -Id $PID).PriorityClass='{priority}'; while($true){{ for($i=0;$i -lt 1e7;$i++){{}} }}\"") { CreateNoWindow = true, UseShellExecute = false })!)];

    private static double Longest(object test, Func<bool> over, double seconds)
    {
        var beat = test.GetType().GetField("_beat", BindingFlags.Instance | BindingFlags.NonPublic)!;
        double most = 0; long last = -1; var still = Stopwatch.StartNew(); var all = Stopwatch.StartNew();
        Thread.CurrentThread.Priority = ThreadPriority.Highest;
        while (!over() && all.Elapsed.TotalSeconds < seconds) { long now = (long)beat.GetValue(test)!; if (now != last) { last = now; still.Restart(); } else most = Math.Max(most, still.Elapsed.TotalSeconds); Thread.Sleep(50); }
        Thread.CurrentThread.Priority = ThreadPriority.Normal;
        return most;
    }

    [Theory]
    [InlineData(0)]
    public void How_long_without_a_sign(int _)
    {
        string[] what = Environment.GetEnvironmentVariable("BUSY")!.Split(' '); int perCore = int.Parse(what[0]); string priority = what[1];
        var load = Load(perCore, priority);
        try
        {
            Thread.Sleep(perCore == 0 ? 0 : 15000);
            using (var memory = new MemoryTest(new MemoryTestOptions { Passes = 1, Share = 0.5, Hold = TimeSpan.FromSeconds(2) }))
            {
                string? why = null; memory.Stopped += r => why = r;
                var clock = Stopwatch.StartNew(); memory.Start(3L << 30);
                double most = Longest(memory, () => why is not null, 400);
                System.IO.File.AppendAllText(@"C:\busy.txt", $"BUSY {perCore} x {priority}: memory test: longest pause {most:0.0} s of 120; ended {why} after {clock.Elapsed.TotalSeconds:0} s\n");
            }
            using (var stress = new StressTest(new StressOptions { Cpu = true, Memory = true, MemoryShare = 0.3, Duration = TimeSpan.FromSeconds(10) }, () => null))
            {
                using var done = new ManualResetEventSlim(); StressStopReason why = default; stress.Stopped += r => { why = r; done.Set(); };
                var clock = Stopwatch.StartNew(); stress.Start(3L << 30); double ready = clock.Elapsed.TotalSeconds; done.Wait(TimeSpan.FromSeconds(200));
                System.IO.File.AppendAllText(@"C:\busy.txt", $"BUSY {perCore} x {priority}: stability: start took {ready:0.0} s, ended {why} {clock.Elapsed.TotalSeconds - ready - 10:0.0} s after its time (limit 120)\n");
            }
            using (var card = new GpuStressTest(GpuDevice.SoftwareAdapter()!, new GpuStressOptions { Vram = true, VramShare = 0.1, Duration = TimeSpan.FromSeconds(30) }) { WorkGroups = 64, VramBlocks = 2 })
            {
                GpuStressStop? why = null; card.Stopped += r => why = r;
                var clock = Stopwatch.StartNew(); card.Start();
                double most = Longest(card, () => why is not null, 120);
                System.IO.File.AppendAllText(@"C:\busy.txt", $"BUSY {perCore} x {priority}: graphics test without a card: longest pause {most:0.0} s of 60; ended {why} after {clock.Elapsed.TotalSeconds:0} s {card.Status().Detail}\n");
            }
        }
        finally { foreach (var p in load) { try { p.Kill(); } catch (Exception) { } p.Dispose(); } }
    }
}
