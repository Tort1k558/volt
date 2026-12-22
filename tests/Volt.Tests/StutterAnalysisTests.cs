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
}
