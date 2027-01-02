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

    private static SlowState State(double cpu = 10, double disk = 5, double freeGb = 6, params BusyProgram[] programs) => new(cpu, 0.5, disk, "C:", (long)(freeGb * Gb), 16 * Gb, 4, 3.6, programs);

    /// <summary>"Task Manager shows 100 % disk usage" (superuser.com/questions/759152, 1172085): the first question is who does it.</summary>
    [Fact]
    public void Who_keeps_the_drive_busy_is_named_when_it_is_clear()
    {
        var scan = P("MsMpEng.exe", 5) with { Moved = 90e6 };
        Assert.Equal("MsMpEng.exe", SlowReport.Judge(State(disk: 99, programs: [scan, P("a.exe", 20) with { Moved = 2e6 }])).Program?.Name);
        Assert.Null(SlowReport.Judge(State(disk: 99, programs: [scan, P("a.exe", 1) with { Moved = 80e6 }, P("b.exe", 1) with { Moved = 80e6 }])).Program); // nobody stands out
        Assert.Null(SlowReport.Judge(State(disk: 99, programs: [scan with { Moved = 1000 }])).Program); // that does not keep any drive busy
        Assert.Null(SlowReport.Judge(State(disk: 99, programs: [scan, P("System", 1) with { Moved = 300e6 }])).Program); // it only passes on what others write
    }

    /// <summary>Seen on a server: programs fetched their memory back from the page file, the drive stood at 100 %, and all counters at 0.</summary>
    [Fact]
    public void A_trace_of_the_drive_is_believed_before_the_counters()
    {
        var s = State(disk: 99, programs: [P("MsMpEng.exe", 2), P("a.exe", 1) with { Moved = 90e6 }]);
        Assert.Equal("MsMpEng.exe", SlowReport.Judge(s with { DriveUsers = [new("MsMpEng", 0.9, "", 1), new("a", 0.1, "", 1)] }).Program?.Name);
        Assert.Equal("gone.exe", SlowReport.Judge(s with { DriveUsers = [new("gone", 0.9, "", 1)] }).Program?.Name);
        Assert.Null(SlowReport.Judge(s with { DriveUsers = [new("MsMpEng", 0.3, "", 1)] }).Program); // nobody stands out
        Assert.Null(SlowReport.Judge(s with { DriveUsers = [new("System", 0.9, "", 1)] }).Program);
    }

    /// <summary>All services run as "svchost.exe"; the one that computes most is seldom the one that reads.</summary>
    [Fact]
    public void The_service_that_uses_the_drive_is_named_and_not_any_other()
    {
        BusyProgram Service(int pid, double cpu) => new("svchost.exe", cpu, cpu / 100 * 8, 1 << 20, pid);
        var s = State(disk: 99, programs: [Service(700, 9), Service(800, 1), P("a.exe", 1)]);
        Assert.Equal(800, SlowReport.Judge(s with { DriveUsers = [new("svchost", 0.9, "", 1) { Pid = 800 }] }).Program?.Pid);
        Assert.Equal(900, SlowReport.Judge(s with { DriveUsers = [new("svchost", 0.9, "", 1) { Pid = 900 }] }).Program?.Pid); // began after the look
        Assert.Equal("", BusyWatch.ServicesIn(0));
        // Where that number comes from: the process with most of the time.
        DiskRequest Read(int pid, double start, double end) => new(0, "svchost", pid, "", 4096, false, 0, start, end);
        Assert.Equal(800, Assert.Single(Assert.Single(DiskUse.Analyze([Read(700, 0, 1), Read(700, 2, 3), Read(800, 4, 90)], 100)).Users).Pid);
    }

    [Fact]
    public void A_program_on_many_cores_does_not_hide_one_that_is_stuck()
    {
        var render = new BusyProgram("render.exe", 25, 4, 1 << 20, 1) { OneCore = 4 };
        var stuck = new BusyProgram("old.exe", 6, 1, 1 << 20, 2) { OneCore = 0.99 };
        Assert.Equal(("thread", "old.exe"), SlowReport.Judge(State(cpu: 32, programs: [render, stuck])) is var v ? (v.Key, v.Program?.Name) : default);
        Assert.Equal("fine", SlowReport.Judge(State(cpu: 26, programs: [render])).Key);
    }

    /// <summary>With rights and an answer nobody is sent to look for rights once more.</summary>
    [Fact]
    public void When_nobody_stands_out_the_greatest_are_named()
    {
        var s = State(disk: 99) with { DriveUsers = [new("Dism", 0.48, "", 1), new("TiWorker", 0.2, "", 1), new("System", 0.1, "", 1), new("d", 0.05, "", 1)] };
        var trouble = new Volt.Desktop.ViewModels.TroubleViewModel(null!);
        trouble.ShowSlow(s, SlowReport.Judge(s), "");
        // Three shares of the drive, then the processor, the drive and the memory.
        var shares = trouble.Answer.Figures.Take(3).Select(f => f.Spoken.Replace('\u00A0', ' ')).ToList();
        Assert.EndsWith("48 %", shares[0]);
        Assert.Matches("TiWorker.*20 %$", shares[1]);
        Assert.EndsWith("10 %", shares[2]);
        Assert.Equal(6, trouble.Answer.Figures.Count);
    }

    [Fact]
    public void A_drive_that_has_reported_errors_comes_before_any_program()
    {
        var s = State(disk: 99, programs: [P("a.exe", 1) with { Moved = 90e6 }]);
        Assert.Equal("dying", SlowReport.Judge(s with { DriveErrors = 4 }).Key);
        Assert.Equal("dyingAlike", SlowReport.Judge(s with { DriveErrors = 4, ErrorsOfAlike = true }).Key);
        Assert.Equal("disk", SlowReport.Judge(s with { DriveErrors = 1 }).Key); // once may have been a cable
        Assert.Equal("fine", SlowReport.Judge(s with { DriveErrors = 4, DiskBusy = 5 }).Key);
    }

    /// <summary>"System and compressed memory" is no program anybody could close (superuser.com/questions/1063627).</summary>
    [Fact]
    public void A_leak_is_named_also_when_windows_has_compressed_it()
    {
        BusyProgram leak = P("leaky.exe", 0, 1) with { Asked = 20 * Gb }, store = P("Memory Compression", 0, 7), chrome = P("chrome.exe", 5, 3) with { Asked = 4 * Gb };
        var v = SlowReport.Judge(State(freeGb: 0.3, programs: [leak, store, chrome]));
        Assert.Equal(("memory", "leaky.exe", 20 * Gb), (v.Key, v.Program!.Name, v.Program.Memory));
        // As long as little is compressed, what is really in memory counts: some programs ask for much and never use it.
        Assert.Equal("chrome.exe", SlowReport.Judge(State(freeGb: 0.3, programs: [P("java.exe", 0, 1) with { Asked = 30 * Gb }, P("Memory Compression", 0, 1), P("chrome.exe", 5, 9)])).Program!.Name);
        Assert.Equal("hoard", SlowReport.Judge(State(freeGb: 0.3, programs: [chrome])).Key); // 3 of nearly 16 GB: closing it helps nobody
    }

    /// <summary>Sixty tabs that do a little each keep no core busy, and "it may hang" was wrong.</summary>
    [Fact]
    public void Many_small_processes_are_no_hanging_one()
    {
        Assert.Equal("fine", SlowReport.Judge(State(cpu: 20, programs: [P("chrome.exe", 15) with { OneCore = 0.1 }])).Key);
        Assert.Equal("a.exe", SlowReport.Judge(State(cpu: 30, programs: [P("chrome.exe", 15) with { OneCore = 0.1 }, P("a.exe", 12.5)])).Program!.Name);
        Assert.Equal("fine", SlowReport.Judge(State(cpu: 45, programs: [P("game.exe", 40)])).Key); // three cores are not "one core"
    }

    [Fact]
    public void What_is_no_program_is_told_last()
    {
        Assert.Equal("full", SlowReport.Judge(State() with { ShortOfSpace = Gb }).Key);
        Assert.Equal("plan", SlowReport.Judge(State() with { ShortOfSpace = Gb, PlanPercent = 50 }).Key);
        Assert.Equal("fine", SlowReport.Judge(State() with { PlanPercent = 99 }).Key); // many set that on purpose, and nobody feels it
        Assert.Equal("cpu", SlowReport.Judge(State(cpu: 99, programs: [P("x.exe", 98)]) with { ShortOfSpace = Gb, PlanPercent = 50 }).Key);
        Assert.InRange(BusyWatch.PlanPercent(), 1, 100);
        Assert.Equal(("SearchIndexer.exe", "a.exe"), (BusyWatch.Family("SearchFilterHost.exe"), BusyWatch.Family("a.exe")));
    }

    [Fact]
    public void Every_answer_has_its_words()
    {
        foreach (string key in new[] { "stuck", "memory", "disk", "cpu", "many", "drivers", "thread", "fine", "hoard", "dying", "dyingAlike", "plan", "full" })
            foreach (string part in new[] { "", ".step" }) Assert.NotEqual($"trouble.slow.{key}{part}", Loc.F($"trouble.slow.{key}{part}", "1", "2"));
        Assert.Equal(("C: D:", "2"), (BusyWatch.Letters("0 C: D:"), BusyWatch.Letters("2")));
    }

    /// <summary>
    /// PowerShell under a name of its own. The list adds up all programs of one name, and other tests use PowerShell at the same time; that
    /// made one of these tests fail and hid from the other whether it saw anything of its own.
    /// </summary>
    private static string Named(TempDir dir)
    {
        string copy = Path.Combine(dir.Path, $"volt-test-{Guid.NewGuid().ToString("N")[..8]}.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), copy);
        return copy;
    }

    private static void Remove(TempDir dir) { for (int i = 0; i < 20 && Directory.Exists(dir.Path); i++) { if (i > 0) Thread.Sleep(100); dir.Dispose(); } }

    /// <summary>Measured with tools/dev/slow-test.ps1: 17 GB asked for on a PC with 16. "The drive is busy", with nobody to blame, was the answer.</summary>
    [Fact]
    public void A_drive_that_is_busy_with_the_page_file_means_missing_memory()
    {
        var s = State(disk: 100, programs: [P("pager.exe", 1) with { Memory = 143 << 20, Asked = 17L << 30 }, P("a.exe", 1)]);
        DiskUser[] users = [new("System", 0.51, @"C:\pagefile.sys", 1), new("pager", 0.34, @"C:\pagefile.sys", 1), new("Runner", 0.09, @"C:\pagefile.sys", 1)];
        Assert.Equal(("paging", "pager.exe", 17L << 30), SlowReport.Judge(s with { DriveUsers = users }) is var v ? (v.Key, v.Program?.Name, v.Program?.Memory) : default);
        Assert.Equal("disk", SlowReport.Judge(s with { DriveUsers = [new("reader", 0.8, @"C:\big.bin", 1), new("System", 0.2, @"C:\pagefile.sys", 1)] }).Key);
        Assert.Equal("dying", SlowReport.Judge(s with { DriveUsers = users, DriveErrors = 5 }).Key); // files first
        Assert.Equal("disk", SlowReport.Judge(s with { DriveUsers = users, Programs = [P("a.exe", 1)] }).Key); // nobody is large
    }

    [Fact]
    public void A_drive_that_did_not_tell_in_time_is_no_idle_one()
    {
        var s = State(cpu: 98, disk: double.NaN, programs: [P("backup.exe", 90)]);
        Assert.Equal("cpu", SlowReport.Judge(s).Key);
        var trouble = new Volt.Desktop.ViewModels.TroubleViewModel(null!);
        trouble.ShowSlow(s, SlowReport.Judge(s), "");
        Assert.Contains(trouble.Answer.Figures, f => f.Value == "—" && f.Name == Volt.Desktop.Infrastructure.Loc.T("trouble.fig.drive"));
        Assert.DoesNotContain(trouble.Answer.Figures, f => f.Value.Contains("NaN"));
    }

    [Fact]
    public void The_share_of_the_processor_is_what_was_not_idle()
    {
        Assert.Equal((75d, 5d), BusyWatch.Share((100, 1000, 10), (350, 2000, 60)));
        Assert.Equal((0d, 0d), BusyWatch.Share((1, 1, 1), (1, 1, 1))); // no time has passed
    }

    /// <summary>"Close cl.exe" cannot be followed: it is gone, and the next one is there.</summary>
    [Fact]
    public void Who_starts_short_programs_is_named_and_not_they()
    {
        var full = State(cpu: 98, programs: [P("cl.exe", 80), P("msbuild.exe", 2)]);
        Assert.Equal(("cpu", "cl.exe"), SlowReport.Judge(full) is var c ? (c.Key, c.Program?.Name) : default);
        Assert.Equal(("short", "msbuild.exe"), SlowReport.Judge(full with { Short = 78, Starter = P("msbuild.exe", 70) }) is var s ? (s.Key, s.Program?.Name) : default);
        Assert.Equal(("short", null), SlowReport.Judge(full with { Short = 78 }) is var n ? (n.Key, n.Program?.Name) : default);
        Assert.Equal("cpu", SlowReport.Judge(full with { Short = 15, Starter = P("msbuild.exe", 15) }).Key); // a few beside a real one
        Assert.NotEqual("short", SlowReport.Judge(State(cpu: 30) with { Short = 25 }).Key); // that holds nobody up
        // 7 was started by 5, that one by 4, and 4 was there before.
        Assert.Equal(4, BusyWatch.Starter(7, new Dictionary<int, int> { [7] = 5, [5] = 4 }));
        Assert.Equal(1, BusyWatch.Starter(1, new Dictionary<int, int> { [2] = 1 }));
        Assert.InRange(BusyWatch.Starter(3, new Dictionary<int, int> { [3] = 4, [4] = 3 }), 3, 4); // numbers are used again
    }

    /// <summary>A compiler starts one program after the other, and each lives for a second or two.</summary>
    [Fact]
    public async Task Programs_that_live_shortly_are_counted()
    {
        const string one = "$e=(Get-Date).AddSeconds(1.2); while((Get-Date) -lt $e){}";
        var dir = new TempDir();
        string program = Named(dir);
        using var stop = new CancellationTokenSource();
        var spent = new List<(DateTime From, DateTime To, double Seconds)>();
        var chain = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program, $"-NoProfile -Command \"{one}\"") { CreateNoWindow = true, UseShellExecute = false })!;
                p.WaitForExit();
                lock (spent) spent.Add((p.StartTime, p.ExitTime, p.TotalProcessorTime.TotalSeconds));
            }
        });
        try
        {
            // The first one has ended: from here on there is one after the other.
            for (int i = 0; i < 600; i++) { lock (spent) if (spent.Count > 0) break; await Task.Delay(100); }
            double cores = 0, real = 0;
            // On a busy server none may begin and end within six seconds, and then there is nothing to be seen: it looks for longer.
            foreach (int seconds in new[] { 6, 20, 60 })
            {
                // Only the watching itself. Look also asks the counters, the clock and the drive, and on a full server that took seconds in which
                // programs began that could not be seen: they were missed by this test and not by Volt.
                DateTime begin = default, end = default;
                var s = BusyWatch.Watch(TimeSpan.FromSeconds(seconds), default, () => { if (begin == default) begin = DateTime.Now; else end = DateTime.Now; });
                cores = s.Programs.Where(p => p.Name.Equals(Path.GetFileName(program), StringComparison.OrdinalIgnoreCase)).Sum(p => p.Cores);
                // Compared with what they have really used: on a slow server the programs themselves get less done.
                lock (spent) real = spent.Where(x => x.From >= begin && x.To <= end).Sum(x => x.Seconds) / seconds;
                if (real > 0) break;
            }
            output.WriteLine($"SLOW short ones: {cores:0.00} cores, those that began and ended in this time used {real:0.00}");
            Assert.True(cores >= real * 0.5, $"{cores} of {real}"); // looking at both ends only sees none of these
            Assert.True(cores > 0, "not one of them was seen");
        }
        finally { await stop.CancelAsync(); await chain; Remove(dir); }
    }

    /// <summary>Another program works on one core; it has to be seen with the right share.</summary>
    [Fact]
    public void The_program_that_works_is_found()
    {
        var dir = new TempDir();
        string program = Named(dir);
        using var busy = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program, "-NoProfile -Command \"$e=(Get-Date).AddSeconds(90); while((Get-Date) -lt $e){}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            for (int i = 0; i < 300 && busy.TotalProcessorTime.TotalSeconds < 1; i++) { Thread.Sleep(100); busy.Refresh(); } // it works, and does not start any more
            // What it has really got, in exactly the same seconds: beside other work that is less than a core, and the next moment it may be more.
            TimeSpan before = default, after = default;
            var clock = new System.Diagnostics.Stopwatch();
            var w = BusyWatch.Watch(TimeSpan.FromSeconds(3), default, () => { busy.Refresh(); if (clock.IsRunning) { clock.Stop(); after = busy.TotalProcessorTime; } else { before = busy.TotalProcessorTime; clock.Start(); } });
            double real = (after - before) / clock.Elapsed;
            var s = BusyWatch.Look(TimeSpan.FromSeconds(1));
            var mine = w.Programs.First(p => p.Name.Equals(Path.GetFileName(program), StringComparison.OrdinalIgnoreCase));
            output.WriteLine($"SLOW cpu {s.Cpu:0}, drivers {s.Drivers:0.0}, disk {s.Disk} {s.DiskBusy:0}, free {s.FreeMemory >> 20} MB of {s.AllMemory >> 20}, {s.GHz:0.00} of {s.RatedGHz:0.00} GHz; the program {mine.Cpu:0.0} %, {mine.Cores:0.00} cores, really {real:0.00}, {mine.Memory >> 20} MB; {SlowReport.Judge(s).Key}");
            Assert.InRange(mine.Cores, real * 0.6, real * 1.5 + 0.1);
            Assert.True(real > 0 && mine.Cores > 0, $"{mine.Cores} of {real}"); // on a full server it may really get no more than 0.03 of a core
            Assert.True(mine.Memory > 5 << 20);
            Assert.InRange(s.Cpu, 1, 100);
        }
        finally { busy.Kill(); busy.WaitForExit(); Remove(dir); }
    }
}
