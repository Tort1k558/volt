using Volt.Core.Analysis;

namespace Volt.Tests;

public class FanNoiseTests
{
    private const int Rate = 48000;

    private static float[] Sound(double noise, double toneHz = 0, double tone = 0, int seconds = 3, int seed = 1)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, Rate * seconds).Select(i => (float)((random.NextDouble() - 0.5) * noise + tone * Math.Sin(2 * Math.PI * toneHz * i / Rate))).ToArray();
    }

    [Fact]
    public void Level_follows_the_loudness_and_a_hum_is_found()
    {
        var quiet = NoiseAnalyzer.Analyze(Sound(0.01), Rate);
        var loud = NoiseAnalyzer.Analyze(Sound(0.1), Rate);
        Assert.Equal(20, loud.LevelDb - quiet.LevelDb, 0.5);
        Assert.True(quiet.ToneDb < FanNoiseSweep.HumDb, $"plain noise has a tone of {quiet.ToneDb}");
        var hum = NoiseAnalyzer.Analyze(Sound(0.01, 420, 0.005), Rate);
        Assert.Equal(420, hum.ToneHz, 6.0);
        Assert.True(hum.ToneDb > 20);
    }

    [Fact]
    public void Speech_and_clicks_do_not_raise_the_level()
    {
        var calm = Sound(0.01);
        var disturbed = (float[])calm.Clone();
        var random = new Random(9);
        for (int i = Rate; i < Rate * 2; i++) disturbed[i] += (float)(random.NextDouble() - 0.5); // a second of loud talk
        Assert.Equal(NoiseAnalyzer.Analyze(calm, Rate).LevelDb, NoiseAnalyzer.Analyze(disturbed, Rate).LevelDb, 1.0);
    }

    [Fact]
    public void Low_notes_count_less_than_high_ones()
    {
        Assert.Equal(1, NoiseAnalyzer.Weight(1000), 0.02);
        Assert.Equal(-19.1, 10 * Math.Log10(NoiseAnalyzer.Weight(100)), 0.3);
    }

    private sealed class Rig(Func<int, NoiseReading> noise) : IFanRig
    {
        public int Percent = -1;
        public int Lowest = 100;
        public bool Restored;
        public double Heat = 50;
        public bool Stuck;
        public void Set(int fan, int percent) { Percent = percent; Lowest = Math.Min(Lowest, percent); Restored = false; }
        public void Restore() => Restored = true;
        public double Rpm(int fan) => Stuck ? 1700 : Percent * 18;
        public double Temperature() => Heat;
        public NoiseReading Listen(TimeSpan time, CancellationToken token) => noise(Percent);
        public void Wait(TimeSpan time, CancellationToken token) => token.ThrowIfCancellationRequested();
    }

    /// <summary>Silent up to 60 %, then louder; hums at 80 %.</summary>
    private static NoiseReading Typical(int p) => new(-60 + Math.Max(0, p - 60) * 0.4, p == 80 ? 310 : 100, p == 80 ? 18 : 3);

    [Fact]
    public void The_quiet_range_and_the_hum_are_named()
    {
        var rig = new Rig(Typical);
        var r = new FanNoiseSweep(rig).Run(0, default);
        Assert.Equal((FanVerdict.Measured, 60), (r.Verdict, r.QuietPercent));
        Assert.Equal((80, 310.0), Assert.Single(r.Hums));
        Assert.True(rig.Restored);
        Assert.Equal(FanNoiseSweep.Lowest, rig.Lowest);
    }

    [Fact]
    public void Nothing_is_claimed_when_the_microphone_or_the_fan_does_not_respond()
    {
        Assert.Equal(FanVerdict.NotHeard, new FanNoiseSweep(new Rig(_ => new(-60, 100, 3))).Run(0, default).Verdict);
        Assert.Equal(FanVerdict.NotControlled, new FanNoiseSweep(new Rig(Typical) { Stuck = true }).Run(0, default).Verdict);
    }

    [Fact]
    public void A_hum_of_something_else_is_not_blamed_on_the_fan() =>
        Assert.Empty(new FanNoiseSweep(new Rig(p => new(-60 + Math.Max(0, p - 60) * 0.4, 100, 20))).Run(0, default).Hums);

    [Fact]
    public void Heat_an_unknown_temperature_and_cancelling_give_the_fans_back()
    {
        foreach (double heat in new[] { 85, double.NaN })
        {
            var rig = new Rig(Typical) { Heat = heat };
            Assert.Equal(FanVerdict.TooHot, new FanNoiseSweep(rig).Run(0, default).Verdict);
            Assert.True(rig.Restored);
            Assert.Equal(-1, rig.Percent); // nothing was changed at all
        }
        var cancelled = new Rig(Typical);
        using var source = new CancellationTokenSource();
        Assert.Equal(FanVerdict.Cancelled, new FanNoiseSweep(cancelled, (p, _) => { if (p == 70) source.Cancel(); }).Run(0, source.Token).Verdict);
        Assert.True(cancelled.Restored);
    }
}
