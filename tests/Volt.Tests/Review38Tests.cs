using System.Diagnostics;
using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Core.Testing;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Storage;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>Found by reviewing what came together before beta.38: each of these was wrong, mostly where two right changes met.</summary>
[Collection(LanguageCollection.Name)]
public class Review38Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static SessionsViewModel.Opened Example(string name) => PlayExamples.All().First(x => x.Name == name).Opened;
    private static SessionsViewModel.Opened With(SessionsViewModel.Opened o, double[] ms)
    {
        var at = new long[ms.Length];
        double t = 0;
        for (int i = 0; i < ms.Length; i++) { at[i] = (long)t; t += ms[i]; }
        return o with { FrameAt = at, FrameMs = ms, Stats = FrameStats.Compute(ms) };
    }
    private static Answer Of(SessionsViewModel.Opened o) => PlayAnswer.Of(o, new StutterPanel(o.Stutters, [], o.Limits!, o.Freezes, o.GpuUsers, o.WrongCard), true, false, _ => { });
    private static string Smooth => Loc.T("play.smooth").Split('{')[0].Trim();

    // ---- after a game ----
    /// <summary>The limit "another program took the processor" brings the name of the program, and the sentence after a game did not look at it.</summary>
    [Fact]
    public void Nobody_is_told_to_close_the_antivirus()
    {
        var o = Example("smooth-cpuElsewhere");
        var a = Of(o with { Limits = o.Limits! with { Program = "MsMpEng.exe" } });
        Assert.DoesNotContain(Loc.T("play.faster.cpuElsewhere"), a.Step);
        Assert.Contains(Loc.T("play.part.defender"), a.Step);
        Assert.DoesNotContain(a.Actions, x => x.Title == Loc.T("trouble.heat.taskmgr"));
        Assert.Contains("encoder", Of(o with { Limits = o.Limits! with { Program = "encoder.exe" } }).Step); // a name that is known is told
    }

    [Fact]
    public void Twenty_frames_a_second_are_not_almost_smooth()
    {
        double[] ms = [.. Enumerable.Repeat(50d, 24_000), 300, .. Enumerable.Repeat(50d, 24_000)];
        var a = Of(With(Example("few"), ms));
        Assert.DoesNotContain(Loc.T("play.almost"), a.Title);
        Assert.Contains("20", a.Title + a.Caution);
    }

    /// <summary>A menu or a film inside the game at 60 FPS, the game itself at 200: nothing is uneven about that.</summary>
    [Fact]
    public void A_menu_with_a_limit_of_its_own_makes_no_game_uneven()
    {
        double[] ms = [.. Enumerable.Repeat(1000 / 60d, 1_800), .. Enumerable.Repeat(5d, 120_000)];
        Assert.StartsWith(Smooth, Of(With(Example("smooth-nolimits"), ms)).Title);
        ms = [.. Enumerable.Repeat(1000 / 30d, 1_800), .. Enumerable.Repeat(5d, 120_000)];
        Assert.StartsWith(Smooth, Of(With(Example("smooth-nolimits"), ms)).Title);
    }

    /// <summary>At 240 FPS a frame of 36 ms is nine times as long as usual and plainly seen, but no stutter by the usual 40 ms and rarer than one in a hundred.</summary>
    [Fact]
    public void Hitches_every_second_are_not_smooth()
    {
        double[] ms = [.. Enumerable.Range(0, 600).SelectMany(_ => Enumerable.Repeat(1000 / 240d, 230).Append(36))];
        Assert.DoesNotContain(Smooth, Of(With(Example("smooth-nolimits"), ms)).Title);
        // One in several minutes is nothing to speak of.
        ms = [.. Enumerable.Range(0, 3).SelectMany(_ => Enumerable.Repeat(1000 / 240d, 48_000).Append(36))];
        Assert.StartsWith(Smooth, Of(With(Example("smooth-nolimits"), ms)).Title);
    }

    [Fact]
    public void A_recording_that_is_too_short_offers_no_Task_Manager()
    {
        var o = With(Example("smooth-cpuElsewhere"), [.. Enumerable.Repeat(15d, 3_000)]);
        var a = Of(o);
        Assert.Equal(Loc.T("play.short.step"), a.Step);
        Assert.DoesNotContain(a.Actions, x => x.Title == Loc.T("trouble.heat.taskmgr"));
    }

    [Fact]
    public void Jumps_are_counted_quickly_and_only_where_they_are()
    {
        double[] ms = [.. Enumerable.Repeat(5d, 1_000_000), .. Enumerable.Repeat(33d, 1_000_000)];
        var clock = Stopwatch.StartNew();
        var (twice, hitches) = FrameStats.Jumps(ms);
        output.WriteLine($"REVIEW jumps in two million frames: {clock.Elapsed.TotalMilliseconds:0} ms");
        Assert.InRange(twice, 0, 60);
        Assert.InRange(hitches, 0, 60);
        ms[500] = 36;
        Assert.Equal((twice + 1, hitches + 1), FrameStats.Jumps(ms));
        Assert.Equal((0, 0), FrameStats.Jumps([5, 100]));
    }

    // ---- the PC is slow ----
    /// <summary>Whoever opens programs by hand starts them all from the Explorer, and every scheduled task comes from a service.</summary>
    [Theory]
    [InlineData("explorer.exe")]
    [InlineData("services.exe")]
    [InlineData("svchost.exe")]
    [InlineData("userinit.exe")]
    public void Who_starts_everything_is_no_culprit(string starter)
    {
        var by = new BusyProgram(starter, 30, 2, 0, 4321);
        var s = new SlowState(98, 1, 5, "C:", 8L << 30, 16L << 30, 3.5, 3.6, [new("compiler.exe", 20, 1.6, 1 << 20, 99)]) { Short = 60, Starter = by };
        var card = new TroubleViewModel(null!);
        var v = SlowReport.Judge(s);
        Assert.Equal(("short", null), (v.Key, v.Program));
        card.ShowSlow(s, v, "");
        Assert.Equal(Loc.T("trouble.slow.short.unknown"), card.Title);
        Assert.Equal("make.exe", SlowReport.Judge(s with { Starter = by with { Name = "make.exe" } }).Program?.Name);
    }

    /// <summary>Plain calculating for a quarter of a second, and it ran with the priority that was meant for the short looks.</summary>
    [Fact]
    public void The_clock_is_not_measured_with_high_priority()
    {
        ThreadPriority? then = null;
        BusyWatch.Look(TimeSpan.FromSeconds(0.5), default, () => then = Thread.CurrentThread.Priority);
        Assert.Equal(ThreadPriority.Normal, then);
        Assert.Equal(ThreadPriority.Normal, Thread.CurrentThread.Priority);
    }

    [Fact]
    public void A_number_that_was_given_again_is_no_parent()
    {
        Assert.Equal(7, BusyWatch.ParentOf(7, created: 200, parentCreated: 100));
        Assert.Equal(0, BusyWatch.ParentOf(7, created: 200, parentCreated: 300));
    }

    [Fact]
    public async Task Asking_again_and_again_leaves_nothing_behind()
    {
        static int Threads() { using var p = Process.GetCurrentProcess(); return p.Threads.Count; }
        int before = Threads();
        for (int i = 0; i < 12; i++)
        {
            using var stop = new CancellationTokenSource(150);
            ThreadPriority after = default;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => { try { BusyWatch.Look(TimeSpan.FromSeconds(6), stop.Token); } finally { after = Thread.CurrentThread.Priority; } }));
            Assert.Equal(ThreadPriority.Normal, after);
        }
        int left = 0;
        for (int i = 0; i < 300 && (left = Threads() - before) > 8; i++) await Task.Delay(100);
        output.WriteLine($"REVIEW threads: {before} before, {left} more after twelve cancelled questions");
        Assert.True(left <= 8, $"{left} threads more");
    }

    // ---- graphics card ----
    /// <summary>What the page reads each time it opens: half an hour, every second, of 200 sensors.</summary>
    [Fact]
    public void The_cost_of_half_an_hour()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        var metrics = Enumerable.Range(0, 200).Select(i => new MetricInfo("m" + i, "gpu", "m" + i, MetricKind.Other, "", "test", i == 0 ? MetricRole.GpuLoad : MetricRole.None)).ToList();
        var b = new SessionBuilder([new("gpu", DeviceKind.Gpu, "Card")], metrics);
        var start = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 1800; i++) { b.AddFrame(i * 1000L, start.AddSeconds(i)); for (int k = 0; k < 200; k++) b.AddReading(k, i * 1000L, (i * 7 + k) % 100 + 0.5, SampleStatus.Ok); }
        long id = db.ImportSession(b.Build(new SessionInfo { Name = "x", StartedUtc = start, PeriodMs = 1000, Status = SessionStatus.Completed }));
        for (int i = 0; i < 3; i++)
        {
            var clock = Stopwatch.StartNew();
            var data = db.LoadSession(id)!;
            double read = clock.Elapsed.TotalMilliseconds;
            var course = GpuCourse.Of(data, "gpu", 90, 200);
            output.WriteLine($"REVIEW half an hour: read {read:0} ms, judged {clock.Elapsed.TotalMilliseconds - read:0} ms, {course}");
            Assert.NotNull(course);
        }
    }
}
