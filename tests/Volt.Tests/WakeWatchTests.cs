using Volt.Core.Sampling;

namespace Volt.Tests;

public class WakeWatchTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    /// <summary>Awake for 100 s, asleep for an hour, awake again. Returns the awake seconds at which the sensors are opened anew.</summary>
    private static List<int> Opened(int seconds, Func<int, bool> missing, double slept = 3600)
    {
        var w = new WakeWatch();
        var list = new List<int>();
        for (int s = 0; s < seconds; s++)
        {
            w.Woke(S(s + (s >= 100 ? slept : 0)), S(s));
            if (w.OpenAnew(missing(s), S(s))) list.Add(s);
        }
        return list;
    }

    [Fact]
    public void Silent_sensors_are_opened_anew_three_times_at_most() => Assert.Equal([115, 175, 475], Opened(5000, _ => true));

    [Fact]
    public void Once_they_are_back_nothing_more_happens() => Assert.Equal([115], Opened(5000, s => s < 116));

    [Fact]
    public void Sensors_that_answer_a_little_late_are_left_alone() => Assert.Empty(Opened(5000, s => s < 110));

    [Fact]
    public void Without_sleep_nothing_is_touched() => Assert.Empty(Opened(5000, _ => true, slept: 0));

    [Fact]
    public void Every_sleep_counts_anew()
    {
        var w = new WakeWatch();
        Assert.False(w.Woke(S(0), S(0)));
        Assert.True(w.Woke(S(1000), S(1)));
        Assert.False(w.Woke(S(1001), S(2)));
        Assert.True(w.OpenAnew(true, S(20)));
        Assert.True(w.Woke(S(9000), S(21)));
        Assert.False(w.OpenAnew(true, S(30)));
        Assert.True(w.OpenAnew(true, S(36)));
    }
}
