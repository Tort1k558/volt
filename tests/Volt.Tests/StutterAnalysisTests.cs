using Volt.Core.Analysis;
using Volt.Core.Testing;
using Volt.Storage;
using Volt.Windows.Frames;

namespace Volt.Tests;

public class StutterAnalysisTests
{
    private const double Usual = 10, Long = 80;

    /// <summary>A minute at 100 FPS with a long frame at each given second.</summary>
    private static List<FrameTiming> Frames(IEnumerable<double> stutterSeconds, double cpuShare, double gpuShare)
    {
        var at = new Queue<double>(stutterSeconds.Select(s => s * 1000).Order());
        var list = new List<FrameTiming>();
        for (double t = 0; t < 60_000;)
        {
            bool stutter = at.Count > 0 && t >= at.Peek();
            if (stutter) at.Dequeue();
            double ms = stutter ? Long : Usual;
            list.Add(new(t, ms, stutter ? ms * cpuShare : 6, stutter ? ms * gpuShare : 7));
            t += ms;
        }
        return list;
    }

    private static List<ActivitySample> Activity(Func<double, bool> special, Func<ActivitySample, ActivitySample> change)
    {
        var list = new List<ActivitySample>();
        for (double end = 200; end <= 60_000; end += 200)
        {
            var a = new ActivitySample(end, 200, 30, 60, 0, 100_000, 5, "explorer.exe", 2);
            list.Add(special(end) ? change(a) : a);
        }
        return list;
    }

    private static readonly double[] Irregular = [5, 9.1, 17.3, 22, 31.7, 44.4, 52.9];
    private static bool Covers(double end, IEnumerable<double> seconds) => seconds.Any(s => end > s * 1000 && end - 200 < s * 1000 + Long + Usual);

    [Fact]
    public void A_busy_graphics_card_explains_the_frame_by_itself()
    {
        var r = StutterAnalyzer.Analyze(Frames(Irregular, 0.2, 0.9), [], null);
        Assert.Equal(7, r.Stutters.Count);
        Assert.All(r.Stutters, s => Assert.Equal(StutterCause.Gpu, s.Cause));
    }

    [Fact]
    public void Reads_during_stutters_mean_loading()
    {
        var activity = Activity(t => Covers(t, Irregular), a => a with { GameReadBytes = 30_000_000 });
        var r = StutterAnalyzer.Analyze(Frames(Irregular, 0.95, 0.1), activity, null);
        Assert.Equal(StutterCause.Loading, r.Causes[0].Cause);
        Assert.Equal(7, r.Causes[0].Count);
        Assert.True(r.Causes[0].NormalShare < 0.05);
    }

    [Fact]
    public void A_condition_that_holds_all_the_time_explains_nothing()
    {
        // Half of all moments have heavy reads, stutters no more often than the rest.
        int n = 0;
        var activity = Activity(_ => n++ % 2 == 0, a => a with { GameReadBytes = 30_000_000 });
        var r = StutterAnalyzer.Analyze(Frames(Irregular, 0.95, 0.1), activity, null);
        Assert.DoesNotContain(r.Causes, c => c.Cause == StutterCause.Loading);
        Assert.Equal(StutterCause.Game, r.Causes[0].Cause);
    }

    [Fact]
    public void The_background_program_is_named()
    {
        var activity = Activity(t => Covers(t, Irregular), a => a with { OtherCpu = 55, TopName = "MsMpEng.exe", TopCpu = 50 });
        var r = StutterAnalyzer.Analyze(Frames(Irregular, 0.9, 0.1), activity, null);
        Assert.Equal((StutterCause.Background, "MsMpEng.exe"), (r.Stutters[0].Cause, r.Stutters[0].Program));
    }

    /// <summary>Measured: twelve threads on four processors, none of them busy for even half of the time.</summary>
    [Fact]
    public void A_game_that_computes_on_all_processors_is_not_waiting()
    {
        List<ActivitySample> Busy(double game) => Activity(t => Covers(t, Irregular), a => a with { GameCpu = game, GameThread = 30 });
        Assert.All(StutterAnalyzer.Analyze(Frames(Irregular, 0.9, 0.1), Busy(85), null).Stutters, s => Assert.Equal(StutterCause.Game, s.Cause));
        Assert.All(StutterAnalyzer.Analyze(Frames(Irregular, 0.9, 0.1), Busy(20), null).Stutters, s => Assert.Equal(StutterCause.Wait, s.Cause));
    }

    /// <summary>Measured: the game computed for the whole frame on one processor, and svchost.exe used another one.</summary>
    [Theory]
    [InlineData(29, StutterCause.Game)] // two of four processors were free
    [InlineData(72, StutterCause.Background)] // none was
    public void Who_used_a_free_processor_is_not_to_blame(double others, StutterCause expected)
    {
        var activity = Activity(t => Covers(t, Irregular), a => a with { GameThread = 100, GameCpu = 25, OtherCpu = others, TopName = "svchost.exe", TopCpu = others });
        Assert.All(StutterAnalyzer.Analyze(Frames(Irregular, 0.95, 0.1), activity, null).Stutters, s => Assert.Equal(expected, s.Cause));
    }

    /// <summary>Games start a thread for one piece of work; it was in no list and the game seemed to wait.</summary>
    [Fact]
    public void A_thread_that_has_ended_is_counted()
    {
        using var sampler = new ActivitySampler(() => Environment.ProcessId);
        double best = 0;
        for (int attempt = 0; attempt < 5 && best < 30; attempt++)
        {
            sampler.Sample();
            var worker = new Thread(() => { var s = System.Diagnostics.Stopwatch.StartNew(); while (s.ElapsedMilliseconds < 300) { } });
            worker.Start();
            worker.Join();
            best = Math.Max(best, sampler.Sample()?.GameThread ?? 0);
        }
        Assert.True(best > 30, $"busiest thread {best}");
    }

    [Fact]
    public void Waiting_and_missing_measurements_are_not_blamed_on_anything()
    {
        Assert.All(StutterAnalyzer.Analyze(Frames(Irregular, 0.1, 0.1), [], null).Stutters, s => Assert.Equal(StutterCause.Wait, s.Cause));
        var old = Frames(Irregular, 0.1, 0.1).Select(f => f with { CpuMs = double.NaN }).ToList();
        var r = StutterAnalyzer.Analyze(old, [], null);
        Assert.All(r.Stutters, s => Assert.Equal(StutterCause.Unknown, s.Cause));
        Assert.False(r.HasCpuTimes);
    }

    [Fact]
    public void Only_regular_stutters_have_a_period()
    {
        Assert.Equal(6, StutterAnalyzer.Analyze(Frames(Enumerable.Range(1, 9).Select(i => i * 6.0), 0.9, 0.1), [], null).PeriodSeconds, 0.2);
        Assert.True(double.IsNaN(StutterAnalyzer.Analyze(Frames(Irregular, 0.9, 0.1), [], null).PeriodSeconds));
    }

    [Fact]
    public void Findings_match_the_recorded_events()
    {
        var (offsets, frames) = DemoFrames.Create(hot: true);
        var r = StutterAnalyzer.Analyze(offsets.Select((o, i) => new FrameTiming(o, frames[i], double.NaN, double.NaN)).ToList(), [], null);
        var events = FrameStats.StutterEvents(offsets, frames);
        Assert.Equal(events.Count, r.Stutters.Count);
        Assert.All(events.Zip(r.Stutters), p => Assert.InRange((long)p.Second.OffsetMs, p.First.StartMs, p.First.EndMs));
    }

    [Fact]
    public void Demo_recording_has_an_answer()
    {
        var (offsets, frames) = DemoFrames.Create(hot: true);
        var r = StutterAnalyzer.Analyze(offsets.Select((o, i) => new FrameTiming(o, frames[i], DemoFrames.CpuMs(frames[i]), DemoFrames.GpuMs(frames[i]))).ToList(),
            DemoFrames.Activity(offsets, frames), DemoData.Create(hot: true));
        Assert.Equal(StutterCause.Loading, r.Causes[0].Cause);
        Assert.Contains(r.Causes, c => c.Cause == StutterCause.Background);
    }

    [Fact]
    public void Activity_and_processor_time_are_stored_and_deleted_with_the_session()
    {
        using var temp = new TempDir();
        using var db = VoltDatabase.Open(temp.Path);
        long id = db.ImportSession(DemoData.Create(hot: false, durationSeconds: 30));
        db.AppendPresentFrames(id, [new(10, 7, 5, 12, 6.5), new(17, 7, double.NaN, double.NaN)]);
        db.AppendActivity(id, [new(200, 200, 31.5, 88, 12, 4096, 7.25, "a.exe", 3)]);
        var frames = db.LoadPresentFrames(id);
        Assert.Equal(6.5, frames[0].CpuMs, 3);
        Assert.True(double.IsNaN(frames[1].CpuMs));
        var a = Assert.Single(db.LoadActivity(id));
        Assert.Equal((31.5, 12L, 4096L, "a.exe"), (a.GameCpu, a.GameFaults, a.GameReadBytes, a.TopName));
        db.DeleteSession(id);
        Assert.Empty(db.LoadActivity(id));
    }

    [Fact]
    public void The_sampler_sees_this_process_working()
    {
        using var sampler = new ActivitySampler(() => Environment.ProcessId);
        Assert.Null(sampler.Sample());
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(file, new byte[8 << 20]);
            // The sampler rejects a gap of more than 5 s on purpose; on an overloaded PC this thread can wait that long.
            Volt.Core.Analysis.ActivitySample? s = null;
            for (int attempt = 0; attempt < 5 && s is null; attempt++)
            {
                sampler.Sample();
                var until = DateTime.UtcNow.AddMilliseconds(300);
                _ = File.ReadAllBytes(file);
                while (DateTime.UtcNow < until) { }
                s = sampler.Sample();
            }
            Assert.NotNull(s);
            Assert.InRange(s.Value.SpanMs, 250, 5000);
            Assert.True(s.Value.GameReadBytes >= 8 << 20);
            // On a busy PC Windows gives this thread only a part of a processor; an idle thread would show 0.
            Assert.True(s.Value.GameThread > 5, $"busiest thread {s.Value.GameThread}");
            // Windows books processor time in ticks of about 16 ms, so a short sample can exceed 100 %.
            Assert.InRange(s.Value.GameCpu + s.Value.OtherCpu, 0.1, 130);
        }
        finally { File.Delete(file); }
    }

    /// <summary>A quiet recording in which every 200th frame is followed by the given rows.</summary>
    private static List<FrameTiming> Around(params (double Frame, double Cpu, double Gpu)[] rows)
    {
        var list = new List<FrameTiming>();
        double t = 0;
        void Add(double frame, double cpu, double gpu) { list.Add(new(t, frame, cpu, gpu)); t += frame; }
        for (int k = 0; k < 8; k++) { for (int i = 0; i < 200; i++) Add(10.2, 9.9, 0.2); foreach (var x in rows) Add(x.Frame, x.Cpu, x.Gpu); }
        for (int i = 0; i < 200; i++) Add(10.2, 9.9, 0.2);
        return list;
    }

    /// <summary>Rows of a real PresentMon: the graphics card worked 150 ms on one frame, the game stood still three frames later.</summary>
    [Fact]
    public void Heavy_graphics_work_is_found_in_an_earlier_frame()
    {
        var r = StutterAnalyzer.Analyze(Around((11.1, 10.6, 150.4), (10.2, 9.9, 0), (10.1, 9.8, 0.1), (143.1, 9.8, 0.09), (4.3, 4, 0.1)), [], null);
        Assert.Equal(8, r.Stutters.Count);
        Assert.All(r.Stutters, s => { Assert.Equal(StutterCause.Gpu, s.Cause); Assert.Equal(143.1, s.FrameMs, 0.01); Assert.InRange(s.Value, 100, s.FrameMs); });
    }

    [Fact]
    public void A_wait_without_heavy_graphics_work_stays_a_wait_and_calculation_stays_the_game()
    {
        Assert.All(StutterAnalyzer.Analyze(Around((143.1, 9.8, 0.09)), [], null).Stutters, s => Assert.Equal(StutterCause.Wait, s.Cause));
        // Heavy work long before has nothing to do with it any more.
        var quiet = (10.2, 9.9, 0.2);
        Assert.All(StutterAnalyzer.Analyze(Around((11.1, 10.6, 150), quiet, quiet, quiet, quiet, quiet, quiet, (143.1, 9.8, 0.09)), [], null).Stutters, s => Assert.Equal(StutterCause.Wait, s.Cause));
        Assert.All(StutterAnalyzer.Analyze(Around((120.5, 120.2, 1.6)), [], null).Stutters, s => Assert.Equal(StutterCause.Game, s.Cause));
    }

    /// <summary>
    /// Measured with a real game process: usual load of its thread 22 %, samples of 217 ms. While it calculated for 170 ms the
    /// samples showed 15 and 72 %, while it waited for another program 22 and 14 %.
    /// </summary>
    [Theory]
    [InlineData(15, 72, StutterCause.Game)]
    [InlineData(22, 14, StutterCause.Wait)]
    [InlineData(14, 7, StutterCause.Wait)]
    [InlineData(29, 59, StutterCause.Game)]
    public void A_game_that_did_not_work_during_the_stutter_was_waiting(double first, double second, StutterCause expected)
    {
        var frames = Around((170, 169.8, 0.2));
        var stutters = frames.Where(f => f.FrameMs > 100).ToList();
        var activity = new List<ActivitySample>();
        for (double t = 217; t < frames[^1].OffsetMs; t += 217)
        {
            // The sample in which a stutter begins gets the first value, the next one the second.
            var hit = stutters.Where(s => s.OffsetMs < t && s.OffsetMs + s.FrameMs > t - 217).Select(s => (double?)s.OffsetMs).FirstOrDefault();
            double thread = hit is { } o ? o >= t - 217 ? first : second : 22;
            activity.Add(new(t, 217, thread / 12, thread, 0, 0, 60, "clang.exe", 30));
        }
        // Only stutters that reach over two samples are like the measured ones.
        var both = StutterAnalyzer.Analyze(frames, activity, null).Stutters.Where(s => activity.Count(a => a.OffsetMs > s.OffsetMs && a.OffsetMs - a.SpanMs < s.OffsetMs + s.FrameMs) == 2).ToList();
        Assert.NotEmpty(both);
        Assert.All(both, s => Assert.Equal(expected, s.Cause));
    }
}
