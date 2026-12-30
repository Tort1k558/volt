using Volt.Core.Analysis;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

public class DriverDelaysTests
{
    [Fact]
    public void One_long_call_does_not_make_a_culprit()
    {
        var v = DriverDelays.Judge([new("ndis.sys", 2400, 1, 1), new("dxgkrnl.sys", 180, 0, 0)], 120);
        Assert.Equal(("rare", "ndis.sys"), (v.Kind, v.Culprit));
    }

    [Fact]
    public void Repeated_long_calls_do() => Assert.Equal(("bad", "ndis.sys", 9L), DriverDelays.Judge([new("ndis.sys", 2400, 12, 9), new("storport.sys", 5000, 1, 1)], 120) is var v ? (v.Kind, v.Culprit, v.Times) : default);

    [Theory]
    [InlineData(30, "warn")]
    [InlineData(300, "ok")] // four calls of half a millisecond in five minutes are nothing
    public void The_same_number_means_less_over_a_longer_time(double seconds, string kind) => Assert.Equal(kind, DriverDelays.Judge([new("x.sys", 700, 4, 0)], seconds).Kind);

    [Fact]
    public void A_quiet_pc_is_fine() => Assert.Equal(("ok", 210d), DriverDelays.Judge([new("x.sys", 210, 0, 0)], 30) is var v ? (v.Kind, v.MaxUs) : default);

    /// <summary>ACPI.sys with half a core in calls of 0.2 ms: "The PC is slow" sends people here, and the answer used to be that no driver was in the way.</summary>
    [Theory]
    [InlineData(0.5, "busy")]
    [InlineData(0.1, "ok")]
    public void Many_short_calls_are_noticed_too(double share, string kind) => Assert.Equal(kind, DriverDelays.Judge([new("ACPI.sys", 210, 0, 0, share), new("ndis.sys", 90, 0, 0, 0.01)], 120).Kind);

    [Theory]
    [InlineData("nvlddmkm.sys", "graphics")]
    [InlineData("NDIS.sys", "network")]
    [InlineData("Netwtw10.sys", "network")]
    [InlineData("stornvme.sys", "storage")]
    [InlineData("HDAudBus.sys", "audio")]
    [InlineData("USBXHCI.SYS", "usb")]
    [InlineData("ibtusb.sys", "usb")]
    [InlineData("ACPI.sys", "power")]
    [InlineData("ntoskrnl.exe", "windows")]
    [InlineData("klwtp.sys", "other")] // an antivirus in the network: a new driver of the card would not help
    [InlineData("something.sys", "other")]
    public void The_advice_follows_the_kind_of_driver(string driver, string kind) => Assert.Equal(kind, DriverDelays.KindOf(driver));

    // ---- what the user has heard ----

    private static LongDelay Delay(double atSeconds, string driver, double us = 1500) => new(atSeconds * 1000, us, driver);
    private static readonly DriverDelay[] Two = [new("rare.sys", 1500, 3, 3), new("often.sys", 1800, 40, 40)];
    /// <summary>One driver every three seconds, another one only three times.</summary>
    private static readonly LongDelay[] Mixed = [.. Enumerable.Range(0, 40).Select(i => Delay(i * 3, "often.sys")), Delay(20, "rare.sys"), Delay(65, "rare.sys"), Delay(100, "rare.sys")];

    [Fact]
    public void The_driver_that_was_there_each_time_counts_more_than_the_one_that_is_always_there()
    {
        var heard = DriverDelays.Match([21_000, 66_000, 101_500], Mixed, 120);
        Assert.Equal((3, 3, "rare.sys", 3), (heard.Said, heard.Met, heard.Driver, heard.ByDriver));
        Assert.InRange(heard.Chance, 0.05, 0.1); // three times three seconds of 120
        Assert.Equal(("heard", "rare.sys"), DriverDelays.Judge(Two, 120, heard) is var v ? (v.Kind, v.Culprit) : default);
        Assert.Equal("often.sys", DriverDelays.Judge(Two, 120).Culprit); // without the help of the user
    }

    [Fact]
    public void A_driver_that_is_there_all_the_time_is_not_confirmed_by_that()
    {
        var heard = DriverDelays.Match([21_000, 66_000], [.. Mixed.Where(d => d.Driver == "often.sys")], 120);
        Assert.Equal(1, heard.Chance, 2);
        Assert.Equal("bad", DriverDelays.Judge(Two, 120, heard).Kind); // blamed for its number only
    }

    [Fact]
    public void When_it_crackles_without_a_driver_nobody_is_blamed()
    {
        // Three long delays in two minutes would be called a culprit, but none of them was near.
        LongDelay[] delays = [Delay(5, "ndis.sys"), Delay(6, "ndis.sys"), Delay(7, "ndis.sys"), Delay(8, "ndis.sys"), Delay(9, "ndis.sys"), Delay(9.5, "ndis.sys")];
        var heard = DriverDelays.Match([30_000, 60_000, 90_000, 110_000], delays, 120);
        Assert.Equal((4, 0), (heard.Said, heard.Met));
        DriverDelay[] drivers = [new("ndis.sys", 1500, 6, 6)];
        Assert.Equal("elsewhere", DriverDelays.Judge(drivers, 120, heard).Kind);
        Assert.Equal("bad", DriverDelays.Judge(drivers, 120).Kind);
        // One press says too little against six delays.
        Assert.Equal("bad", DriverDelays.Judge(drivers, 120, DriverDelays.Match([30_000], delays, 120)).Kind);
    }

    [Fact]
    public void Only_what_came_before_the_press_counts()
    {
        Assert.Equal(0, DriverDelays.Match([10_000], [Delay(10.5, "x.sys")], 60).Met);
        Assert.Equal(0, DriverDelays.Match([10_000], [Delay(6.5, "x.sys")], 60).Met);
        Assert.Equal(1, DriverDelays.Match([10_000], [Delay(8, "x.sys")], 60).Met);
        Assert.Equal(1, DriverDelays.Match([10_000], [Delay(6.5, "x.sys", 1_000_000)], 60).Met); // it lasted until then
    }

    // ---- who is behind a part of Windows ----

    [Fact]
    public void The_innermost_driver_was_at_work()
    {
        Assert.Equal("Netwtw10.sys", DriverDelays.Worker(["ntoskrnl.exe", "Netwtw10.sys", "ndis.sys", "ntoskrnl.exe"], "ndis.sys"));
        // A filter that the card's driver has called through ndis and tcpip.
        Assert.Equal("vpn.sys", DriverDelays.Worker(["vpn.sys", "fwpkclnt.sys", "tcpip.sys", "ndis.sys", "Netwtw10.sys", "ndis.sys"], "ndis.sys"));
        // What was interrupted lies further out and has nothing to do with it.
        Assert.Equal("ndis.sys", DriverDelays.Worker(["ndis.sys", "ntoskrnl.exe", "game.sys"], "ndis.sys"));
        Assert.Equal("ndis.sys", DriverDelays.Worker([], "ndis.sys"));
    }

    [Fact]
    public void Behind_a_part_of_windows_somebody_is_named_only_when_the_looks_agree()
    {
        Assert.Equal("Netwtw10.sys", DriverDelays.Behind("ndis.sys", new Dictionary<string, int> { ["Netwtw10.sys"] = 41, ["ndis.sys"] = 6 })?.Driver);
        Assert.Null(DriverDelays.Behind("ndis.sys", new Dictionary<string, int> { ["Netwtw10.sys"] = 4 }));
        Assert.Null(DriverDelays.Behind("ndis.sys", new Dictionary<string, int> { ["Netwtw10.sys"] = 20, ["ndis.sys"] = 30 }));
        Assert.Null(DriverDelays.Behind("ndis.sys", new Dictionary<string, int> { ["a.sys"] = 10, ["b.sys"] = 9, ["ndis.sys"] = 8 }));
        Assert.True(DriverDelays.IsCarrier("NDIS.SYS"));
        Assert.False(DriverDelays.IsCarrier("nvlddmkm.sys"));
        Assert.False(DriverDelays.IsCarrier("ACPI.sys")); // runs the firmware of the board; that is the culprit
    }

    // ---- times without a break ----

    private static BlockedStretches Stretches(params (int Cpu, double Start, double End, ulong Routine)[] calls)
    {
        var s = new BlockedStretches(500);
        foreach (var c in calls) s.Add(c.Cpu, c.Start, c.End, c.Routine);
        s.Finish();
        return s;
    }

    [Fact]
    public void Calls_that_follow_each_other_at_once_are_one_delay()
    {
        // Twenty calls of 0.3 ms: each is harmless, the sound waits for six.
        var calls = Enumerable.Range(0, 20).Select(i => (0, i * 302.0, i * 302.0 + 300, i == 7 ? 2UL : 1UL)).ToArray();
        var found = Assert.Single(Stretches(calls).Found);
        Assert.Equal(19 * 302 + 300, found.LengthUs, 3);
        Assert.Equal(5700, found.Parts[1], 3);
        Assert.Equal(300, found.Parts[2], 3);
        // With room between them programs get their turn.
        Assert.Empty(Stretches([.. calls.Select(c => (c.Item1, c.Item2 * 2, c.Item2 * 2 + 300, c.Item4))]).Found);
        // On different processors they do not add up.
        Assert.Empty(Stretches((0, 0, 300, 1), (1, 300, 600, 1), (2, 600, 900, 1)).Found);
    }

    [Fact]
    public void An_interrupt_in_the_middle_belongs_to_its_own_driver()
    {
        // The call of driver 1 takes 1000 µs, but for 800 of them it was interrupted by driver 2, and that by driver 3.
        var s = Stretches((0, 300, 350, 3), (0, 100, 900, 2), (0, 0, 1000, 1));
        var found = Assert.Single(s.Found);
        Assert.Equal((1000d, 200d, 750d, 50d), (found.LengthUs, found.Parts[1], found.Parts[2], found.Parts[3]));
        Assert.Equal(200, s.OwnUs[1]);
    }

    [Fact]
    public void A_storm_without_end_keeps_its_length_and_its_sum()
    {
        var s = Stretches([.. Enumerable.Range(0, 5000).Select(i => (0, i * 100.0, i * 100.0 + 95, 1UL))]);
        Assert.Equal(499_995, Assert.Single(s.Found).LengthUs, 3);
        Assert.Equal(475_000, s.OwnUs[1], 3);
    }

    // ---- before and after ----

    [Fact]
    public void Measurements_of_different_length_can_be_compared()
    {
        Assert.Equal(6, new DriverDelayViewModel.Stored(30, 3, "warn", "x.sys").PerMinute);
        Assert.Equal(6, new DriverDelayViewModel.Stored(300, 30, "warn", "x.sys").PerMinute);
    }

    [Fact]
    public void The_way_of_the_sound_decides_where_to_look()
    {
        static SoundState Out(Func<SoundOutput, SoundOutput> change) => new(true, [new("a", "Other", false, false, 1, false, 0) { Usb = true }, change(new("b", "Main", true, false, 1, false, 0))], []);
        Assert.Equal("bluetooth", DriverDelayViewModel.OutputOf(Out(o => o with { Bluetooth = true })));
        Assert.Equal("virtual", DriverDelayViewModel.OutputOf(Out(o => o with { Virtual = true })));
        Assert.Equal("usb", DriverDelayViewModel.OutputOf(Out(o => o with { Usb = true })));
        Assert.Equal("", DriverDelayViewModel.OutputOf(Out(o => o)));
        Assert.Equal("", DriverDelayViewModel.OutputOf(new(false, [], [])));
    }
}
