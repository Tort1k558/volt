using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"Why is my CPU at 100 %?" (superuser.com/questions/1719611, 1660935, 1765227).</summary>
public class SlowReportTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const long Gb = 1L << 30;
    private static BusyProgram P(string name, double cpu, double gb = 0.1) => new(name, cpu, cpu / 100 * 8, (long)(gb * Gb), 1);
    private static SlowVerdict Of(double cpu = 10, double drivers = 0.5, double disk = 5, double freeGb = 6, double ghz = 4, params BusyProgram[] programs) =>
        SlowReport.Judge(new(cpu, drivers, disk, "C:", (long)(freeGb * Gb), 16 * Gb, ghz, 3.6, programs));

    [Fact]
    public void One_cause_is_named_and_the_right_one()
    {
        Assert.Equal("fine", Of().Key);
        Assert.Equal(("cpu", "miner.exe"), Of(cpu: 95, programs: [P("a.exe", 3), P("miner.exe", 90)]) is var v ? (v.Key, v.Program?.Name) : default);
        Assert.Equal("many", Of(cpu: 90, programs: [P("a.exe", 20), P("b.exe", 22), P("c.exe", 19)]).Key);
        Assert.Equal("disk", Of(cpu: 40, disk: 99).Key);
        Assert.Equal("cpu", Of(cpu: 99, disk: 99, programs: [P("x.exe", 98)]).Key);
        Assert.Equal("drivers", Of(cpu: 30, drivers: 22).Key);
        Assert.Equal(("thread", "old.exe"), Of(cpu: 14, programs: [P("old.exe", 12.4)]) is var t ? (t.Key, t.Program?.Name) : default);
        Assert.Equal("fine", Of(cpu: 14, programs: [P("old.exe", 5)]).Key);
        // A full memory keeps the drive busy as well; the drive is not the cause.
        Assert.Equal(("memory", "chrome.exe"), Of(disk: 99, freeGb: 0.4, programs: [P("a.exe", 50), P("chrome.exe", 5, 9)]) is var m ? (m.Key, m.Program?.Name) : default);
        Assert.Equal("stuck", Of(cpu: 100, ghz: 0.39, programs: [P("a.exe", 99)]).Key);
        Assert.Equal("cpu", Of(cpu: 100, ghz: 0, programs: [P("a.exe", 99)]).Key); // on battery the clock is not judged
    }

    [Fact]
    public void Every_answer_has_its_words()
    {
        foreach (string key in new[] { "stuck", "memory", "disk", "cpu", "many", "drivers", "thread", "fine" })
            foreach (string part in new[] { "", ".text" }) Assert.NotEqual($"trouble.slow.{key}{part}", Loc.F($"trouble.slow.{key}{part}", "1", "2"));
        Assert.Equal(("C: D:", "2"), (BusyWatch.Letters("0 C: D:"), BusyWatch.Letters("2")));
    }

    /// <summary>A compiler starts one program after the other, and each lives for a second or two.</summary>
    [Fact]
    public async Task Programs_that_live_shortly_are_counted()
    {
        const string one = "$e=(Get-Date).AddSeconds(1.2); while((Get-Date) -lt $e){}";
        using var stop = new CancellationTokenSource();
        var spent = new List<(DateTime From, DateTime To, double Seconds)>();
        var chain = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe", $"-NoProfile -Command \"{one}\"") { CreateNoWindow = true, UseShellExecute = false })!;
                p.WaitForExit();
                lock (spent) spent.Add((p.StartTime, p.ExitTime, p.TotalProcessorTime.TotalSeconds));
            }
        });
        try
        {
            await Task.Delay(1000);
            var begin = DateTime.Now;
            var s = BusyWatch.Look(TimeSpan.FromSeconds(6));
            var end = begin.AddSeconds(6);
            double cores = s.Programs.Where(p => p.Name.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase)).Sum(p => p.Cores);
            // Compared with what they have really used: on a slow server the programs themselves get less done.
            double real;
            lock (spent) real = spent.Where(x => x.From >= begin && x.To <= end).Sum(x => x.Seconds) / 6;
            output.WriteLine($"SLOW short ones: {cores:0.00} cores, those that began and ended in this time used {real:0.00}");
            Assert.True(cores >= real * 0.5, $"{cores} of {real}"); // looking at both ends only sees none of these
        }
        finally { await stop.CancelAsync(); await chain; }
    }

    /// <summary>Another program works on one core; it has to be seen with the right share.</summary>
    [Fact]
    public void The_program_that_works_is_found()
    {
        using var busy = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe", "-NoProfile -Command \"$e=(Get-Date).AddSeconds(20); while((Get-Date) -lt $e){}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            Thread.Sleep(2500);
            var s = BusyWatch.Look(TimeSpan.FromSeconds(3));
            var mine = s.Programs.First(p => p.Name.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase));
            output.WriteLine($"SLOW cpu {s.Cpu:0}, drivers {s.Drivers:0.0}, disk {s.Disk} {s.DiskBusy:0}, free {s.FreeMemory >> 20} MB of {s.AllMemory >> 20}, {s.GHz:0.00} of {s.RatedGHz:0.00} GHz; powershell {mine.Cpu:0.0} %, {mine.Cores:0.00} cores, {mine.Memory >> 20} MB; {SlowReport.Judge(s).Key}");
            Assert.InRange(mine.Cores, 0.4, 1.6);
            Assert.True(mine.Memory > 5 << 20);
            Assert.InRange(s.Cpu, 1, 100);
        }
        finally { busy.Kill(); }
    }
}
