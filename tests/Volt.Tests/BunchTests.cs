using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;

namespace Volt.Tests;

/// <summary>With frame generation on, other recorders showed 1 % lows of a third of what was seen (CapFrameX #347, #379).</summary>
public class BunchTests
{
    private static List<double> Game(int size, double period, int groups, double noise, int seed = 1, double tiny = 1)
    {
        var random = new Random(seed);
        var list = new List<double>();
        for (int g = 0; g < groups; g++)
        {
            // The frame rate drifts, and now and then something takes long.
            double whole = period * (1 + 0.4 * Math.Sin(g / 300.0)) * (1 + noise * (random.NextDouble() - 0.5)) * (random.Next(400) == 0 ? 5 : 1), used = 0;
            for (int i = 1; i < size; i++) { double t = tiny * (0.7 + random.NextDouble() * 0.6); list.Add(t); used += t; }
            list.Add(whole - used);
        }
        return list;
    }

    [Theory]
    [InlineData(2, 14)]
    [InlineData(3, 16)]
    [InlineData(4, 16)]
    [InlineData(6, 20)]
    public void Bunches_are_recognised(int size, double period)
    {
        var frames = Game(size, period, 3000, 0.3);
        Assert.Equal(size, FrameStats.Bunch(frames));
        var s = FrameStats.Compute(frames);
        Assert.True(s.Low1Fps < s.AverageFps / size); // the number that needs a word
    }

    [Fact]
    public void Ordinary_games_are_left_alone()
    {
        var random = new Random(2);
        Assert.Equal(0, FrameStats.Bunch(Game(1, 10, 5000, 0.5)));
        Assert.Equal(0, FrameStats.Bunch([.. Enumerable.Range(0, 5000).Select(_ => 4 + random.NextDouble() * 12)]));
        // Two frames of different length in turn, as with an uneven frame-rate limit.
        Assert.Equal(0, FrameStats.Bunch([.. Enumerable.Range(0, 5000).Select(i => i % 2 == 0 ? 6.0 : 10.0)]));
        // Generated frames that are spread evenly cannot be told from others.
        Assert.Equal(0, FrameStats.Bunch([.. Enumerable.Repeat(4.0, 5000)]));
        // Only a part of the recording, bunches of all sizes, or too few frames.
        Assert.Equal(0, FrameStats.Bunch([.. Game(4, 16, 400, 0.2), .. Game(1, 8, 4000, 0.2)]));
        Assert.Equal(0, FrameStats.Bunch([.. Enumerable.Range(0, 1500).SelectMany(_ => Game(random.Next(1, 7), 16, 1, 0.2, random.Next()))]));
        Assert.Equal(0, FrameStats.Bunch(Game(4, 16, 100, 0.2)));
        Assert.Equal(0, FrameStats.Bunch([]));
    }

    [Fact]
    public void It_has_its_words() => Assert.NotEqual("frames.bunches", Loc.F("frames.bunches", 4, "62", "250"));
}
