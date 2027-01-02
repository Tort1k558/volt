using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;

namespace Volt.Tests;

public class SoundReportTests
{
    private static SoundOutput Out(string id, bool main = false, bool made = false, double level = 0, double volume = 1, bool muted = false) => new(id, id, main, made, volume, muted, level);
    private static string Key(IReadOnlyList<SoundOutput> outputs, params SoundStream[] streams) => SoundReport.Judge(new(true, outputs, streams)).Key;

    /// <summary>The case that led to this: the browser played into an input of Voicemeeter, while USB speakers were the default.</summary>
    [Fact]
    public void Sound_that_goes_to_another_output_is_named_with_program_and_place()
    {
        var v = SoundReport.Judge(new(true, [Out("USB", main: true), Out("Voicemeeter In 2", made: true, level: 0.01), Out("Speakers")],
            [new("browser", "Voicemeeter In 2", 1, false, 0.01), new("voicemeeter", "Speakers", 1, false, 0)]));
        Assert.Equal(new SoundVerdict("elsewhere", "browser", "Voicemeeter In 2", "USB"), v);
    }

    [Fact]
    public void The_first_place_where_the_sound_ends_is_named()
    {
        Assert.Equal("service", SoundReport.Judge(new(false, [], [])).Key);
        Assert.Equal("none", Key([]));
        Assert.Equal("none", Key([Out("a")])); // an output, but none is the default
        Assert.Equal("muted", Key([Out("a", main: true, muted: true, level: 0.5)]));
        Assert.Equal("muted", Key([Out("a", main: true, volume: 0)]));
        Assert.Equal("programMuted", Key([Out("a", main: true)], new SoundStream("game", "a", 1, true, 0.3)));
        Assert.Equal("arrives", Key([Out("a", main: true, level: 0.3)], new("game", "a", 1, true, 0.3), new("music", "a", 1, false, 0.3)));
        Assert.Equal("silent", Key([Out("a", main: true), Out("b")], new SoundStream("game", "a", 1, false, 0)));
    }

    [Fact]
    public void A_virtual_output_is_fine_as_long_as_the_sound_comes_out_somewhere()
    {
        Assert.Equal("virtual", Key([Out("Mixer", main: true, made: true, level: 0.2), Out("Speakers")]));
        Assert.Equal("arrives", Key([Out("Mixer", main: true, made: true, level: 0.2), Out("Speakers", level: 0.2)]));
    }

    /// <summary>Quiet and tinny after sleep: the amplifier of the laptop had not started (superuser.com/questions/1914211).</summary>
    [Fact]
    public void A_sound_device_with_an_error_is_named()
    {
        SoundState With(params SoundOutput[] o) => new(true, o, []) { Broken = ["Speaker Amps"] };
        Assert.Equal(new SoundVerdict("broken", "", "Speaker Amps", "a"), SoundReport.Judge(With(Out("a", main: true, level: 0.3))));
        Assert.Equal("broken", SoundReport.Judge(With()).Key);
        Assert.Equal("muted", SoundReport.Judge(With(Out("a", main: true, muted: true))).Key); // the simpler reason first
        // Music that plays to another output is the better answer; the broken device may be one that nobody uses.
        Assert.Equal("elsewhere", SoundReport.Judge(new SoundState(true, [Out("a", main: true), Out("b", level: 0.2)], [new("player", "b", 1, false, 0.2)]) { Broken = ["HDMI"] }).Key);
    }

    /// <summary>Headphones that sound like a telephone: a program listens to their microphone (superuser.com/questions/1927257).</summary>
    [Fact]
    public void Bluetooth_headphones_in_the_mode_for_calls_are_told()
    {
        SoundState With(bool bluetooth, string user) => new(true, [Out("Buds", main: true, level: 0.3) with { Bluetooth = bluetooth }], []) { HeadsetUser = user };
        Assert.Equal(new SoundVerdict("handsfree", "Discord", "", "Buds"), SoundReport.Judge(With(true, "Discord")));
        Assert.Equal("arrives", SoundReport.Judge(With(true, "")).Key);
        Assert.Equal("arrives", SoundReport.Judge(With(false, "Discord")).Key); // played elsewhere
    }

    /// <summary>"How do I get rid of monitor audio devices" (superuser.com/questions/1478390): a new monitor becomes the output by itself.</summary>
    [Fact]
    public void A_monitor_that_has_taken_over_is_named_with_the_way_back()
    {
        var monitor = Out("LG", main: true, level: 0.3) with { Display = true };
        Assert.Equal(new SoundVerdict("monitor", "", "Speakers", "LG"), SoundReport.Judge(new(true, [monitor, Out("Speakers"), Out("Cable", made: true), Out("TV") with { Display = true }], [])));
        Assert.Equal("arrives", Key([monitor])); // there is nothing else to choose
        Assert.Equal("arrives", Key([Out("Speakers", main: true, level: 0.3), Out("LG") with { Display = true }]));
    }

    [Fact]
    public void Outputs_that_Windows_hides_are_told()
    {
        SoundState With(params SoundOutput[] o) => new(true, o, []) { SwitchedOff = ["Headphones"], Unplugged = ["Jack"] };
        Assert.Equal(new SoundVerdict("off", "", "Headphones"), SoundReport.Judge(With()));
        Assert.Equal(new SoundVerdict("unplugged", "", "Jack"), SoundReport.Judge(With() with { SwitchedOff = [] }));
        Assert.Equal("Headphones", SoundReport.Judge(With(Out("a", main: true, level: 0.3))).SwitchedOff);
        Assert.Equal("", SoundReport.Judge(With(Out("a", main: true, muted: true))).SwitchedOff); // the reason is another one
    }

    [Fact]
    public void A_program_that_has_the_output_for_itself_alone_is_named()
    {
        SoundState With(bool taken, params SoundStream[] s) => new(true, [Out("a", main: true)], s) { Taken = taken };
        Assert.Equal(new SoundVerdict("exclusive", "player", "", "a"), SoundReport.Judge(With(true, new SoundStream("player", "a", 1, false, 0))));
        Assert.Equal("exclusive", SoundReport.Judge(With(true)).Key); // Windows does not always tell who it is
        Assert.Equal("silent", SoundReport.Judge(With(false)).Key);
        // Its own sound does arrive; the one that is missed is that of all others.
        Assert.Equal("exclusive", SoundReport.Judge(new SoundState(true, [Out("a", main: true, level: 0.3)], []) { Taken = true }).Key);
    }

    /// <summary>Measured with a virtual cable that has two entrances: both meters move, and the second one is refused as "in use".</summary>
    [Fact]
    public void Two_outputs_of_one_device_are_told_apart_by_the_program()
    {
        var s = new SoundState(true, [Out("Speakers", main: true, made: true, level: 0.25), Out("Cable In", made: true, level: 0.25)], [new("player", "Cable In", 1, false, 0.25)]) { Taken = true };
        Assert.Equal(new SoundVerdict("elsewhere", "player", "Cable In", "Speakers"), SoundReport.Judge(s));
        // A mixer that passes the sound on to the speakers is no case of this.
        Assert.Equal("arrives", Key([Out("Mixer", main: true, made: true, level: 0.2), Out("Speakers", level: 0.2)], new("browser", "Mixer", 1, false, 0.2), new("mixer", "Speakers", 1, false, 0.2)));
    }

    [Theory]
    [InlineData("off")]
    [InlineData("unplugged")]
    [InlineData("exclusive")]
    [InlineData("monitor")]
    [InlineData("service")]
    [InlineData("none")]
    [InlineData("muted")]
    [InlineData("elsewhere")]
    [InlineData("programMuted")]
    [InlineData("virtual")]
    [InlineData("broken")]
    [InlineData("handsfree")]
    [InlineData("arrives")]
    [InlineData("silent")]
    public void Every_answer_has_its_words(string key)
    {
        Assert.NotEqual("trouble.nosound." + key, Loc.T("trouble.nosound." + key));
        Assert.NotEqual("trouble.nosound." + key + ".step", Loc.T("trouble.nosound." + key + ".step"));
    }
}
