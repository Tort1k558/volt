using Volt.Core.Analysis;
using Volt.Core.Testing;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>Which of two runs was better, and when nothing can be said.</summary>
public class RunVerdictTests
{
    /// <summary>A minute at about <paramref name="ms"/> per frame, with a slow frame of <paramref name="slow"/> ms every 50.</summary>
    private static List<double> Run(double ms, double slow, int seed, double seconds = 60)
    {
        var rnd = new Random(seed);
        var frames = new List<double>();
        for (double t = 0; t < seconds * 1000; t += frames[^1]) frames.Add((frames.Count % 50 == 49 ? slow : ms) * (0.95 + rnd.NextDouble() * 0.1));
        return frames;
    }

    [Theory]
    [InlineData(10, 14, 10, 14, RunOutcome.Same)]
    [InlineData(10, 14, 9.9, 13.9, RunOutcome.Same)] // 1 % is no difference
    [InlineData(10, 14, 8, 11, RunOutcome.Better)]
    [InlineData(8, 11, 10, 14, RunOutcome.Worse)]
    [InlineData(10, 25, 10, 14, RunOutcome.Better)] // the same FPS, but smoother
    [InlineData(10, 14, 8, 25, RunOutcome.Mixed)]
    public void Two_steady_runs(double msA, double slowA, double msB, double slowB, RunOutcome expected) =>
        Assert.Equal(expected, RunVerdict.Judge(Run(msA, slowA, 1), Run(msB, slowB, 2)).Outcome);

    [Fact]
    public void A_difference_inside_the_scatter_of_the_runs_is_none()
    {
        // Light and heavy places by turns: 60 to 160 FPS within each run. Six per cent on average then say nothing.
        static List<double> Uneven(double factor, int seed) => [.. Enumerable.Range(0, 10).SelectMany(i => Run((i % 2 == 0 ? 6 : 16) * factor, 20, seed + i, 6))];
        var result = RunVerdict.Judge(Uneven(1, 10), Uneven(0.94, 50));
        Assert.True(result.Average > RunVerdict.Least);
        Assert.Equal(RunOutcome.Same, result.Outcome);
        // The same six per cent of a steady game do.
        Assert.Equal(RunOutcome.Better, RunVerdict.Judge(Run(10, 14, 1), Run(9.4, 13.16, 2)).Outcome);
    }

    [Fact]
    public void Too_little_says_nothing()
    {
        Assert.Equal(RunOutcome.Short, RunVerdict.Judge(Run(10, 14, 1, 12), Run(5, 7, 2)).Outcome);
        Assert.Equal(RunOutcome.Short, RunVerdict.Judge([], []).Outcome);
    }

    [Fact]
    public void Generated_frames_in_one_of_them_are_no_gain()
    {
        var plain = Run(16, 20, 1);
        var generated = plain.SelectMany(ms => new[] { ms - 1, 1.0 }).ToList();
        Assert.Equal(RunOutcome.Generated, RunVerdict.Judge(plain, generated).Outcome);
        // On in both: the FPS can be compared again.
        Assert.Equal(RunOutcome.Same, RunVerdict.Judge(generated, generated).Outcome);
    }

    [Fact]
    public void The_new_cooler_of_the_demo_is_better()
    {
        var result = RunVerdict.Judge(DemoFrames.Create(hot: true).FrameMs, DemoFrames.Create(hot: false).FrameMs);
        Assert.Equal(RunOutcome.Better, result.Outcome);
        Assert.Equal(Loc.T("compare.verdict.faster"), CompareViewModel.TitleOf(result));
    }

    [Fact]
    public void Same_fps_but_smoother_is_said_like_that()
    {
        var result = RunVerdict.Judge(Run(10, 25, 1), Run(10.15, 14, 2));
        Assert.Equal(Loc.T("compare.verdict.smoother"), CompareViewModel.TitleOf(result));
    }
}
