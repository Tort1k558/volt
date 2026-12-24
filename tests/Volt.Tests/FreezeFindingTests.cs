using Volt.Core.Analysis;
using Volt.Core.Testing;
using Volt.Storage;

namespace Volt.Tests;

public class FreezeFindingTests
{
    private static readonly TraceData Names = new() { Threads = new() { [1] = new(1, "game.exe"), [2] = new(1, "game.exe"), [3] = new(2, "MsMpEng.exe") } };

    [Fact]
    public void Threads_of_one_program_are_one_step_and_the_culprit_is_named()
    {
        var f = FreezeExplainer.Describe("game.exe", true, new(1, 0, 200, [new(ChainKind.Disk, 150, 3, @"D:\a.pak", [1, 2, 3]), new(ChainKind.Cpu, 50, 1, "", [1])]), Names);
        Assert.Equal(("diskOther", "MsMpEng.exe", @"D:\a.pak"), (f.Key, f.Culprit, f.Detail));
        Assert.Equal(["game.exe", "MsMpEng.exe"], f.Path);
        Assert.True(f.Blames);
    }

    [Fact]
    public void Nobody_is_blamed_for_less_than_half_of_the_delay()
    {
        var f = FreezeExplainer.Describe("game.exe", true, new(1, 0, 200, [new(ChainKind.Cpu, 80, 3, "", [1, 3]), new(ChainKind.Cpu, 70, 1, "", [1]), new(ChainKind.Device, 50, 1, "", [1])]), Names);
        Assert.Equal("mixed", f.Key);
        Assert.False(f.Blames);
    }

    [Fact]
    public void The_trigger_waits_between_dumps_and_has_an_allowance()
    {
        var trigger = new StutterTrigger();
        double t = 0;
        int taken = 0;
        bool Frame(double ms) { bool r = trigger.Offer(t, ms); t += ms; if (r) taken++; return r; }
        Assert.False(Frame(500)); // too early: nothing to compare with yet
        for (int i = 0; i < 300; i++) Assert.False(Frame(10));
        Assert.False(Frame(30)); // long for this game, but hardly noticeable
        Assert.True(Frame(90));
        Assert.False(Frame(90)); // right after a dump
        for (int minute = 0; minute < 60; minute++)
        {
            for (int i = 0; i < 6000; i++) Frame(10);
            Frame(120);
        }
        Assert.Equal(StutterTrigger.MaxPerGame + 1, taken); // the first, weaker one made room for one more; equal ones do not
    }

    [Fact]
    public void The_strongest_stutter_is_examined_even_at_the_end_of_a_long_evening()
    {
        var trigger = new StutterTrigger();
        double t = 0;
        for (int i = 0; i < 300; i++) trigger.Offer(t += 10, 10);
        for (int i = 0; i < 200; i++) trigger.Offer(t += 30_000, 60 + i % 7);
        int used = trigger.Taken;
        Assert.InRange(used, StutterTrigger.MaxPerGame, StutterTrigger.MaxPerGame + 5); // no endless writing for more of the same
        Assert.False(trigger.Offer(t += 30_000, 62));
        Assert.True(trigger.Offer(t += 30_000, 400));
    }

    [Fact]
    public void Only_the_strongest_traces_stay_and_the_file_of_the_weakest_is_named()
    {
        var pending = new List<Volt.Desktop.Services.BlackBox.Pending>();
        string? Add(string file, double ms) => Volt.Desktop.Services.BlackBox.Keep(pending, new(new(file, [], DateTime.UtcNow), 1, DateTime.UtcNow, 0, ms), 3);
        Assert.Null(Add("a", 80));
        Assert.Null(Add("b", 60));
        Assert.Null(Add("c", 300));
        Assert.Equal("b", Add("d", 120));
        Assert.Equal("a", Add("e", 500));
        Assert.Equal(["c", "d", "e"], pending.Select(p => p.Trace.File));
    }

    [Fact]
    public void A_slow_game_is_not_dumped_for_its_usual_frames()
    {
        var trigger = new StutterTrigger();
        for (int i = 0; i < 2000; i++) Assert.False(trigger.Offer(i * 60, 60)); // 16 FPS all the time
    }

    [Fact]
    public void The_known_moment_wins_over_a_longer_gap_elsewhere()
    {
        var d = new TraceData { End = 2000, Threads = Names.Threads };
        double t = 0;
        for (int i = 0; i < 120; i++) d.Presents.Add(new(t += i == 30 ? 300 : i == 90 ? 100 : 10, 1, 1));
        d.End = t + 5;
        double second = d.Presents[89].T;
        Assert.Equal(300, new WaitChain(d).LongestDelay(1, 0, 40) is { } a ? a.To - a.From : 0, 3);
        Assert.Equal(100, new WaitChain(d).LongestDelay(1, 0, 40, second + 5) is { } b ? b.To - b.From : 0, 3);
    }

    [Fact]
    public void Findings_are_stored_with_their_recording_or_on_their_own()
    {
        using var temp = new TempDir();
        using var db = VoltDatabase.Open(temp.Path);
        long id = db.ImportSession(DemoData.Create(hot: false, durationSeconds: 30));
        var f = new FreezeFinding("other", "game.exe", "MsMpEng.exe", "", ["game.exe", "MsMpEng.exe"], 180, 150, true, [new(ChainKind.Cpu, "MsMpEng.exe", 150)]);
        var at = new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
        db.AddFreeze(id, at, 1234.5, f);
        db.AddFreeze(null, at, 0, f with { Program = "notepad.exe", Frame = false });
        var own = Assert.Single(db.ListFreezes(id));
        Assert.Equal((1234.5, "MsMpEng.exe", at), (own.OffsetMs, own.Finding.Culprit, own.AtUtc));
        Assert.Equal(150, own.Finding.Parts[0].Ms);
        Assert.Equal("notepad.exe", Assert.Single(db.ListFreezes(null)).Finding.Program);
        db.DeleteSession(id);
        Assert.Empty(db.ListFreezes(id));
        Assert.Single(db.ListFreezes(null));
    }

    [Fact]
    public void A_proved_cause_replaces_the_one_from_averages()
    {
        StutterFinding S(double at, StutterCause c) => new(at, 170, c, 1, 1, "");
        var report = new StutterReport([S(1000, StutterCause.Game), S(30000, StutterCause.Game), S(60000, StutterCause.Wait), S(90000, StutterCause.Gpu)],
            [new(StutterCause.Game, 2, 0.1), new(StutterCause.Wait, 1, double.NaN), new(StutterCause.Gpu, 1, double.NaN)], double.NaN, false, true, true);
        FreezeFinding F(string key, string culprit) => new(key, "game.exe", culprit, "", ["game.exe"], 170, 160, true, []);
        var r = StutterAnalyzer.Refine(report, [(1010, F("other", "MsMpEng.exe")), (60000, F("queue", "MsMpEng.exe")), (90000, F("mixed", ""))]);
        Assert.Equal([StutterCause.Background, StutterCause.Game, StutterCause.Background, StutterCause.Gpu], r.Stutters.Select(s => s.Cause));
        Assert.Equal((StutterCause.Background, 2), (r.Causes[0].Cause, r.Causes[0].Count));
        Assert.Equal("MsMpEng.exe", r.Stutters[0].Exact!.Culprit);
        Assert.Null(r.Stutters[3].Exact); // "no single culprit" does not overrule the measurement
    }

    [Fact]
    public void A_big_stutter_right_after_a_small_one_is_examined_too()
    {
        var trigger = new StutterTrigger();
        for (int i = 0; i < 200; i++) trigger.Offer(i * 10, 10);
        Assert.True(trigger.Offer(2000, 51));
        Assert.False(trigger.Offer(6000, 60));
        Assert.True(trigger.Offer(6200, 253));
        Assert.False(trigger.Offer(7000, 900)); // the previous one is still being saved
    }

    [Fact]
    public void A_stutter_during_saving_does_not_use_up_a_turn()
    {
        var trigger = new StutterTrigger();
        for (int i = 0; i < 200; i++) trigger.Offer(i * 10, 10);
        Assert.False(trigger.Offer(2000, 200, busy: true));
        Assert.Equal(0, trigger.Taken);
        Assert.True(trigger.Offer(2300, 200));
    }
}
