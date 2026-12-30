using Volt.Core.Sampling;

namespace Volt.Tests;

/// <summary>"One fan had a cable stuck in the blades and I didn't know" (github.com/Rem0o/FanControl.Releases/issues/807), and no alarm for fans that rest.</summary>
public class FanWatchTests
{
    private static readonly DateTime Start = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>One look a second; returns the seconds at which fan "a" is told to have stopped.</summary>
    /// <param name="second">Another fan read by the same chip.</param>
    private static List<int> Stopped(int seconds, Func<int, double?> rpm, Func<int, double?> heat, Func<int, double?>? second = null, bool card = false, double? limit = null, Func<int, int>? clock = null)
    {
        var watch = new FanWatch();
        return Enumerable.Range(0, seconds).Where(s =>
        {
            List<FanReading> all = [new("a", "chip", rpm(s), heat(s), card, limit)];
            if (second is not null) all.Add(new("b", "chip", second(s), heat(s), card, limit));
            return watch.Look(all, Start.AddSeconds(clock?.Invoke(s) ?? s)).Contains("a");
        }).ToList();
    }

    /// <summary>
    /// A graphics card second by second: it heats towards 78 °C at work and cools towards its rest otherwise; without air it ends at 95.
    /// The fans start at <paramref name="start"/> and stop at <paramref name="stop"/>, as "zero fan" modes do.
    /// </summary>
    private static List<(double Heat, double Rpm)> Card(int seconds, Func<int, double> work, double start, double stop, int broken = int.MaxValue)
    {
        double heat = 40;
        bool turns = false;
        var all = new List<(double, double)>();
        for (int s = 0; s < seconds; s++)
        {
            if (heat >= start) turns = true; else if (heat <= stop) turns = false;
            bool air = turns && s < broken;
            double goal = 30 + work(s) * (air ? 48 : 70);
            heat += (goal - heat) / 120;
            all.Add((heat, air ? 1200 : 0));
        }
        return all;
    }

    private static List<int> Stopped(List<(double Heat, double Rpm)> card, bool twoFans = true) => Stopped(card.Count, s => card[s].Rpm, s => card[s].Heat, twoFans ? s => card[s].Rpm : null, card: true);

    [Theory]
    [InlineData(60, 48)]
    [InlineData(65, 50)]
    [InlineData(70, 55)]
    public void A_card_that_rests_its_fans_never_warns(double start, double stop)
    {
        // Half an hour of a game, then a desktop, a film (just below the start of the fans) and work that heats it slowly.
        double film = (start - 1.5 - 30) / 70;
        double Work(int s) => (s % 7200) switch { < 1800 => 1, < 3000 => 0.1, < 5400 => film, < 6600 => 0.6, _ => 0.05 };
        var card = Card(6 * 7200, Work, start, stop);
        Assert.Contains(card, c => c.Rpm > 0);
        Assert.Contains(card.Skip(3600), c => c.Rpm == 0 && c.Heat > start - 3); // it does rest just below its start
        Assert.Empty(Stopped(card));
        Assert.Empty(Stopped(card, twoFans: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_same_card_with_a_broken_fan_does(bool twoFans)
    {
        static double Work(int s) => (s % 3600) < 1800 ? 1 : 0.1;
        // In the third game; before that everything is as it should be.
        var card = Card(4 * 3600, Work, 62, 48, broken: 2 * 3600 + 900);
        int told = Stopped(card, twoFans)[0];
        Assert.InRange(told, 2 * 3600 + 900, 2 * 3600 + 1800); // still in this game
        Assert.True(card[told].Heat >= FanWatch.Hot);
        // It broke while it rested, and the next game shows it.
        card = Card(4 * 3600, Work, 62, 48, broken: 2 * 3600 - 300);
        Assert.InRange(Stopped(card, twoFans)[0], 2 * 3600, 2 * 3600 + 1800);
    }

    [Fact]
    public void One_of_two_fans_of_a_card_is_enough() =>
        Assert.Equal([1180], Stopped(4000, s => s < 1000 ? 1500 : 0, s => s < 1000 ? 65 : 76, _ => 1900, card: true));

    [Fact]
    public void A_fan_of_the_board_that_stops_in_the_heat_is_told_once() => Assert.Equal([1180], Stopped(4000, s => s < 1000 ? 900 : 0, s => s < 1000 ? 45 : 78, _ => 700));

    [Fact]
    public void Fans_that_rest_on_purpose_are_left_alone()
    {
        static List<int> Of(Func<int, double?> rpm, Func<int, double?> heat) => Stopped(8000, rpm, heat, _ => 700);
        Assert.Empty(Of(s => s < 1000 ? 900 : 0, _ => 45));                                    // cool
        Assert.Empty(Of(s => s < 1000 ? 900 : 0, s => s < 1000 ? 45 : 72));                    // warm, and nothing is known about it yet
        Assert.Empty(Of(s => s % 800 < 400 ? 900 : 0, s => s % 800 < 400 ? 70 : 64));          // a warm case
        Assert.Empty(Of(s => s % 800 < 700 ? 900 : 0, s => s % 800 < 700 ? 60 : 78));          // led by another sensor: it has shown that it rests at 78
        Assert.Empty(Of(_ => 0, _ => 85));                                                     // an empty connector has never turned
        Assert.Empty(Of(s => s < 60 ? 900 : 0, _ => 85));                                      // one minute tells nothing about it
        Assert.Empty(Of(s => s < 1000 ? 900 : s % 20 < 15 ? 0 : 300, s => s < 1000 ? 45 : 85)); // turns after all, slowly
        Assert.Empty(Of(s => s < 1000 ? 900 : null, s => s < 1000 ? 45 : 85));                 // no value is not zero
        Assert.Empty(Of(s => s < 1000 ? 900 : 0, s => s < 1000 ? 45 : null));                  // nobody knows how hot it is
    }

    /// <summary>It may follow another part, so only a processor at its limit tells that it is missing.</summary>
    [Fact]
    public void A_fan_that_rests_can_break_as_well()
    {
        static List<int> At(double heat, double? limit) => Stopped(6000, s => s < 3000 && s % 800 < 400 ? 900 : 0, s => s >= 3000 ? heat : s % 800 < 400 ? 62 : 58, _ => 700, limit: limit);
        Assert.Empty(At(80, null));
        Assert.Empty(At(88, 95));
        Assert.Equal([3180], At(91, null));
        Assert.Equal([3180], At(86, 90));
    }

    /// <summary>A case fan that follows the graphics card: it turns in games, rests without them, and then the processor works alone for an hour.</summary>
    [Theory]
    [InlineData(95.0)]
    [InlineData(null)]
    public void A_case_fan_that_follows_the_card_is_not_called_stopped(double? limit)
    {
        static bool Game(int s) => s < 7200 && s % 3600 < 1800;
        Assert.Empty(Stopped(14400, s => Game(s) ? 800 : 0, s => Game(s) ? 70 : s < 7200 ? 45 : 84, _ => 1100, limit: limit));
        // It stood still when Volt started and has turned only once since.
        Assert.Empty(Stopped(7200, s => s is >= 60 and < 1800 ? 800 : 0, s => s < 1800 ? 60 : 84, _ => 1100, limit: limit));
    }

    [Fact]
    public void All_fans_of_the_board_at_once_are_a_silent_chip() =>
        Assert.Empty(Stopped(4000, s => s < 1000 ? 900 : 0, s => s < 1000 ? 45 : 88, s => s < 1000 ? 1200 : 0));

    [Fact]
    public void A_single_fan_needs_more_evidence()
    {
        static List<int> At(double heat, double? limit) => Stopped(4000, s => s < 1000 ? 900 : 0, s => s < 1000 ? 45 : heat, limit: limit);
        Assert.Empty(At(82, null)); // at work with a fan that turns and a sensor that is silent
        Assert.Empty(At(82, 95));
        Assert.Equal([1180], At(91, null));
        Assert.Equal([1180], At(86, 90));
        Assert.Empty(At(91, 105)); // for a laptop that is nothing special
    }

    /// <summary>The PC sleeps for an hour at second 1000 and works hard afterwards; its fan is told as zero for a while.</summary>
    [Fact]
    public void After_sleep_a_silent_sensor_is_given_time()
    {
        static int Clock(int s) => s < 1000 ? s : s + 3600;
        Assert.Empty(Stopped(4000, s => s is >= 1000 and < 1290 ? 0 : 900, s => s < 1000 ? 45 : 92, _ => 700, clock: Clock));
        Assert.Empty(Stopped(4000, s => s is >= 1000 and < 1290 ? 0 : 900, s => s < 1000 ? 45 : 92, clock: Clock));
        // One that stays broken is told later, but it is told.
        int told = Assert.Single(Stopped(4000, s => s < 1000 ? 900 : 0, s => s < 1000 ? 45 : 92, _ => 700, clock: Clock));
        Assert.InRange(told, 1000 + 300 + 180, 1000 + 300 + 190);
    }

    [Fact]
    public void A_fan_that_stops_again_is_told_again() =>
        Assert.Equal([1180, 2180], Stopped(4000, s => s is < 1000 or >= 1500 and < 2000 ? 900 : 0, s => s is < 1000 or >= 1500 and < 2000 ? 45 : 78, _ => 700));
}
