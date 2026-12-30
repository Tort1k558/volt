using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Storage;
using static Volt.Tests.TestData;

namespace Volt.Tests;

/// <summary>A run between two presses of a key: what counts, what is kept and what is compared.</summary>
public class MeasuredRunTests
{
    [Fact]
    public void Only_frames_between_the_two_presses_count()
    {
        var meter = new RunMeter();
        meter.Frame(500, 100); // nothing is measured yet
        Assert.True(meter.Begin(1000));
        Assert.True(meter.Running);
        meter.Frame(990, 100); // told late, but shown before
        for (int i = 0; i < 2000; i++) meter.Frame(1000 + i * 10, 10);
        Assert.Equal((1000.0, 21_000.0), meter.End(21_000)!.Value);
        Assert.False(meter.Running);
        // The last ones come after the key was pressed.
        meter.Frame(20_995, 10);
        Assert.False(meter.Settled);
        Assert.False(meter.Begin(21_500)); // the result of this one first
        meter.Frame(21_010, 500);
        Assert.True(meter.Settled);
        var stats = meter.Take();
        Assert.Equal(2001, stats.Frames);
        Assert.Equal(100, stats.AverageFps, 6);
        Assert.True(meter.Begin(30_000));
    }

    [Fact]
    public void Two_presses_in_a_row_are_no_run()
    {
        var meter = new RunMeter();
        meter.Begin(0);
        meter.Frame(10, 10);
        Assert.Null(meter.End(3000));
        Assert.Null(meter.End(60_000));
        Assert.True(meter.Begin(4000));
        Assert.False(meter.Take().HasData);
    }

    [Fact]
    public void A_run_is_kept_in_the_recording()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        using var recorder = new SessionRecorder(db);
        long id = recorder.Start(new SessionInfo { Name = "game", StartedUtc = Start, PeriodMs = 1000, AppVersion = "test" }, [Cpu], [Load()]);
        for (int i = 0; i < 60; i++) recorder.OnFrame(new Frame { Utc = Start.AddSeconds(i), OffsetMs = 500_000 + i * 1000L, Readings = [new Reading(0, 50, SampleStatus.Ok)] });
        recorder.AddRun(1, "Run 1", 505_000, 525_000);
        recorder.AddMarker("something else", 526_000, 530_000);
        recorder.AddRun(2, "Run 2", 535_000, 555_000);
        recorder.Stop();
        SessionAnalyzer.Analyze(db, id);
        var data = db.LoadSession(id)!;
        Assert.Equal(new List<MeasuredRun> { new(1, 5000, 25_000), new(2, 35_000, 55_000) }, MeasuredRuns.Of(data));

        // Within one recording the last two runs are compared, with another one the last of each.
        var sections = CompareSection.Of(data);
        var (a, b) = CompareSection.Default(sections, sections, sameRecording: true);
        Assert.Equal((1, 2), (a.Number, b.Number));
        List<CompareSection> whole = [sections[0]];
        (a, b) = CompareSection.Default(whole, sections, sameRecording: false);
        Assert.Equal((0, 2), (a.Number, b.Number));
        Assert.Equal((0, 0), (CompareSection.Default(whole, whole, true).A.Number, CompareSection.Default(whole, whole, true).B.Number));
    }

    [Fact]
    public void The_result_names_the_run_before()
    {
        var first = FrameStats.Compute([.. Enumerable.Repeat(10.0, 3000)]);
        var second = FrameStats.Compute([.. Enumerable.Repeat(8.0, 3000)]);
        string text = MainViewModel.RunText(2, second, first);
        Assert.Contains("125", text);
        Assert.Contains("100", text);
        Assert.DoesNotContain("100", MainViewModel.RunText(1, second, default));
        // Without frames there is no number at all, least of all zero.
        Assert.DoesNotContain("0", MainViewModel.RunText(1, default, first));
    }
}
