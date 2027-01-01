using Volt.Core.Analysis;

namespace Volt.Tests;

public class WaitChainTests
{
    private const int Game = 10, Helper = 20, Scanner = 30, Other = 40;

    private static TraceData Trace() => new()
    {
        End = 1000,
        Threads = new() { [Game] = new(1, "game.exe"), [Helper] = new(1, "game.exe"), [Scanner] = new(2, "scanner.exe"), [Other] = new(3, "other.exe") },
    };
    private static void Run(TraceData d, double t, int cpu, int thread, int old = 0, bool oldWaits = true, bool message = false) => d.Switches.Add(new(t, cpu, old, thread, oldWaits, message));
    private static void Wait(TraceData d, double t, int cpu, int thread, bool message = false) => d.Switches.Add(new(t, cpu, thread, 0, true, message));
    private static void Wake(TraceData d, double t, int cpu, int thread, bool interrupt = false) => d.Readies.Add(new(t, cpu, thread, interrupt));

    [Fact]
    public void The_chain_leads_through_waiting_threads_to_the_one_that_worked()
    {
        var d = Trace();
        Run(d, 0, 0, Game); Run(d, 0, 1, Helper); Run(d, 5, 2, Scanner);
        Wait(d, 10, 0, Game); Wait(d, 10, 1, Helper);
        Wake(d, 190, 2, Helper); Run(d, 190, 1, Helper);
        Wait(d, 191, 2, Scanner);
        Wake(d, 192, 1, Game); Run(d, 192, 0, Game);
        var r = new WaitChain(d).Explain(Game, 0, 200);
        Assert.Equal((ChainKind.Cpu, Scanner), (r.Main!.Kind, r.Main.Thread));
        Assert.Equal(180, r.Main.Ms, 3);
        Assert.Equal([Game, Helper, Scanner], r.Main.Path);
        Assert.Equal(200, r.Parts.Sum(p => p.Ms), 3); // nothing lost, nothing counted twice
    }

    [Fact]
    public void A_wait_ended_by_a_drive_names_the_file()
    {
        var d = Trace();
        Run(d, 0, 0, Game);
        Wait(d, 10, 0, Game);
        d.Disk.Add(new(10, 99.9, Game, @"D:\game\textures.pak", 1 << 20, false));
        Wake(d, 100, 3, Game, interrupt: true);
        Run(d, 100, 0, Game);
        var r = new WaitChain(d).Explain(Game, 0, 110);
        Assert.Equal((ChainKind.Disk, @"D:\game\textures.pak"), (r.Main!.Kind, r.Main.Detail));
        Assert.Equal(90, r.Main.Ms, 1);
    }

    /// <summary>The game reads 64 KB at a time and waits 90 ms in all, because somebody else has the drive.</summary>
    private static ChainResult Crowded(int rivalThread, long rivalBytes, int disk = 0, string file = @"D:\game\a.pak", int writtenFor = 0)
    {
        var d = Trace();
        d.Threads[50] = new(4, "System");
        Run(d, 0, 0, Game);
        Wait(d, 10, 0, Game);
        d.Disk.Add(new(10, 99.9, Game, file, 64 << 10, false));
        for (int t = 0; t < 110; t += 10) d.Disk.Add(new(t, t + 10, rivalThread, @"D:\other.bin", rivalBytes, writtenFor != 0, disk, writtenFor));
        Wake(d, 100, 3, Game, interrupt: true);
        Run(d, 100, 0, Game);
        return new WaitChain(d).Explain(Game, 0, 110);
    }

    [Fact]
    public void A_program_that_keeps_the_drive_busy_is_named()
    {
        Assert.Equal((ChainKind.DiskBusy, "other.exe"), Crowded(Other, 1 << 20).Main is { } m ? (m.Kind, m.Detail) : default);
        // What a program saves is written later by Windows; the program is meant.
        Assert.Equal((ChainKind.DiskBusy, "other.exe"), Crowded(50, 1 << 20, writtenFor: Other).Main is { } w ? (w.Kind, w.Detail) : default);
    }

    private static DriverStretch Held(int cpu, double from, double to, params (string, double)[] parts) => new(cpu, from, to, parts);

    /// <summary>For Windows the thread ran all the time. That was called the game's own work.</summary>
    [Fact]
    public void A_driver_that_holds_the_processor_is_told_from_the_work_of_the_thread()
    {
        var d = Trace();
        Run(d, 0, 0, Game);
        d.Drivers.AddRange([Held(0, 20, 170, ("slow.sys", 140), ("quick.sys", 10)), Held(1, 0, 200, ("elsewhere.sys", 200)), Held(0, 195, 215, ("slow.sys", 20))]);
        var r = new WaitChain(d).Explain(Game, 0, 200);
        Assert.Equal((ChainKind.Driver, "slow.sys", 145d), (r.Main!.Kind, r.Main.Detail, Math.Round(r.Main.Ms, 3)));
        Assert.Equal(45, r.Parts.Where(p => p.Kind == ChainKind.Cpu).Sum(p => p.Ms), 3);
        Assert.Equal(200, r.Parts.Sum(p => p.Ms), 3); // nothing lost, nothing counted twice
        Assert.DoesNotContain(r.Parts, p => p.Detail == "elsewhere.sys"); // another processor
    }

    [Fact]
    public void A_thread_that_queues_behind_a_driver_was_held_up_by_it()
    {
        var d = Trace();
        Run(d, 0, 0, Game); Wait(d, 10, 0, Game);
        Run(d, 0, 2, Scanner); Wake(d, 20, 2, Game); // the one that wakes it runs elsewhere
        d.Drivers.Add(Held(1, 20, 90, ("slow.sys", 70)));
        Run(d, 90, 1, Game);
        d.Switches.Sort((a, b) => a.T.CompareTo(b.T));
        var r = new WaitChain(d).Explain(Game, 0, 100);
        Assert.Equal((ChainKind.Driver, "slow.sys", 70d), (r.Main!.Kind, r.Main.Detail, Math.Round(r.Main.Ms, 3)));
        Assert.Equal(100, r.Parts.Sum(p => p.Ms), 3);
    }

    [Fact]
    public void A_little_traffic_or_another_drive_accuses_nobody()
    {
        Assert.Equal(ChainKind.Disk, Crowded(Other, 4096).Main!.Kind);
        Assert.Equal(ChainKind.Disk, Crowded(Other, 1 << 20, disk: 1).Main!.Kind);
        Assert.Equal(ChainKind.Disk, Crowded(Helper, 1 << 20).Main!.Kind); // a thread of the game itself
        Assert.Equal(ChainKind.Disk, Crowded(Other, 1 << 20, file: @"D:\pagefile.sys").Main!.Kind); // then memory is what is missing
    }

    [Fact]
    public void An_interrupt_does_not_accuse_the_thread_it_interrupted()
    {
        var d = Trace();
        Run(d, 0, 0, Game); Run(d, 0, 1, Other);
        Wait(d, 10, 0, Game);
        Wake(d, 60, 1, Game, interrupt: true);
        Run(d, 60, 0, Game);
        var r = new WaitChain(d).Explain(Game, 0, 70);
        Assert.Equal(ChainKind.Device, r.Main!.Kind);
        Assert.DoesNotContain(r.Parts, p => p.Thread == Other);
    }

    [Fact]
    public void A_thread_without_a_processor_names_the_program_that_had_it()
    {
        var d = Trace();
        Run(d, 0, 0, Game);
        Run(d, 10, 0, Other, old: Game, oldWaits: false);
        Run(d, 90, 0, Game, old: Other, oldWaits: false);
        var r = new WaitChain(d).Explain(Game, 0, 100);
        Assert.Equal((ChainKind.Queue, "other.exe"), (r.Main!.Kind, r.Main.Detail));
        Assert.Equal(80, r.Main.Ms, 3);
    }

    [Fact]
    public void Threads_that_wait_for_each_other_do_not_loop()
    {
        var d = Trace();
        Run(d, 0, 0, Game); Wait(d, 10, 0, Game);
        Run(d, 0, 1, Helper); Wait(d, 20, 1, Helper);
        Wake(d, 50, 0, Helper); Run(d, 40, 0, Game); Run(d, 50, 1, Helper);
        d.Switches.Sort((a, b) => a.T.CompareTo(b.T));
        Wake(d, 60, 1, Game); Wait(d, 55, 0, Game); Run(d, 61, 0, Game);
        d.Switches.Sort((a, b) => a.T.CompareTo(b.T));
        var r = new WaitChain(d).Explain(Game, 0, 70);
        Assert.Equal(70, r.Parts.Sum(p => p.Ms), 3);
    }

    [Fact]
    public void The_longest_gap_between_frames_is_found()
    {
        var d = Trace();
        double t = 0;
        for (int i = 0; i < 60; i++) d.Presents.Add(new(t += i == 30 ? 140 : 10, 1, Game));
        d.End = t + 5;
        var r = new WaitChain(d).LongestDelay(1, 0, 30);
        Assert.Equal((Game, 140.0), (r!.Value.Thread, r.Value.To - r.Value.From));
        Assert.Null(new WaitChain(d).LongestDelay(1, 0, 200));
    }

    [Fact]
    public void A_window_that_stops_reading_messages_counts_as_frozen()
    {
        var d = Trace();
        Run(d, 0, 0, Game); Wait(d, 5, 0, Game, message: true);
        Run(d, 100, 0, Game); Wait(d, 101, 0, Game, message: true); // a short piece of work
        Run(d, 200, 0, Game); Wait(d, 210, 0, Game);                 // blocks on something else …
        Run(d, 500, 0, Game); Wait(d, 510, 0, Game, message: true); // … and is back
        var r = new WaitChain(d).LongestDelay(1, Game, 50);
        Assert.Equal((200.0, 510.0), (r!.Value.From, r.Value.To));
    }
}
