using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Audio;

namespace Volt.Tests;

/// <summary>"Microphone not working" (superuser.com/questions/1291985, 1088734); the check of the sound looked at outputs only.</summary>
public class MicrophoneReportTests
{
    private static MicInput In(string id, double level, bool usual = false, bool calls = false, bool muted = false, double volume = 1, string refused = "") => new(id, id, usual, calls, volume, muted, level) { Refused = refused };
    private static MicState With(params MicInput[] inputs) => new(true, "", inputs, [], []);
    private static string Key(params MicInput[] inputs) => MicrophoneReport.Judge(With(inputs)).Key;

    [Fact]
    public void The_first_place_where_the_voice_ends_is_named()
    {
        Assert.Equal("service", MicrophoneReport.Judge(With() with { ServiceRuns = false }).Key);
        Assert.Equal(new MicVerdict("closed", Closed: "desktop"), MicrophoneReport.Judge(With() with { Closed = "desktop" }));
        Assert.Equal("none", Key());
        Assert.Equal("muted", Key(In("a", 0.3, usual: true, calls: true, muted: true)));
        Assert.Equal("muted", Key(In("a", 0, usual: true, calls: true, volume: 0)));
        Assert.Equal("closed", Key(In("a", double.NaN, usual: true, refused: "denied")));
        Assert.Equal("busy", Key(In("a", double.NaN, usual: true, refused: "busy")));
        Assert.Equal("failed", Key(In("a", double.NaN, usual: true, refused: "failed")));
        Assert.Equal("hears", Key(In("a", 0.2, usual: true, calls: true)));
    }

    [Fact]
    public void Silence_of_a_cut_wire_is_told_from_a_quiet_room()
    {
        Assert.Equal("zero", Key(In("a", 0, usual: true)));
        Assert.Equal("quiet", Key(In("a", 0.0004, usual: true)));
    }

    [Fact]
    public void A_voice_that_arrives_at_another_microphone_is_found()
    {
        Assert.Equal(new MicVerdict("other", "webcam", "headset"), MicrophoneReport.Judge(With(In("webcam", 0.001, usual: true, calls: true), In("headset", 0.2))));
        // A muted one shows a level all the same, but nobody would hear it.
        Assert.Equal("quiet", Key(In("webcam", 0.001, usual: true), In("headset", 0.2, muted: true)));
    }

    [Fact]
    public void A_program_that_listens_to_the_wrong_one_is_named()
    {
        var s = With(In("headset", 0.2, usual: true, calls: true), In("webcam", 0.001), In("mixer", double.NaN));
        Assert.Equal(new MicVerdict("elsewhere", "headset", "webcam", "Discord"), MicrophoneReport.Judge(s with { Listeners = [("Discord", "webcam")] }));
        Assert.Equal("hears", MicrophoneReport.Judge(s with { Listeners = [("Discord", "headset")] }).Key);
        Assert.Equal("hears", MicrophoneReport.Judge(s with { Listeners = [("Discord", "mixer")] }).Key); // it was not listened to, so nothing is claimed
    }

    [Fact]
    public void Windows_keeps_two_defaults_and_they_may_differ()
    {
        Assert.Equal(new MicVerdict("split", "headset", "webcam"), MicrophoneReport.Judge(With(In("webcam", 0, usual: true), In("headset", 0.2, calls: true))));
        Assert.Equal("hears", Key(In("webcam", 0.1, usual: true), In("headset", 0.2, calls: true)));
    }

    [Fact]
    public void A_disabled_microphone_is_named_only_when_there_is_no_other()
    {
        Assert.Equal(new MicVerdict("off", "headset"), MicrophoneReport.Judge(With() with { SwitchedOff = ["headset"] }));
        Assert.Equal("hears", MicrophoneReport.Judge(With(In("a", 0.2, usual: true)) with { SwitchedOff = ["headset"] }).Key);
    }

    [Theory]
    [InlineData("Deny", "Allow", "Allow", "device")]
    [InlineData("Allow", "Deny", "Deny", "apps")]
    [InlineData("Allow", "Allow", "Deny", "desktop")]
    [InlineData("Allow", "Allow", "Allow", "")]
    [InlineData(null, null, null, "")]
    public void The_outermost_closed_switch_is_named(string? device, string? apps, string? desktop, string closed) => Assert.Equal(closed, SoundCheck.ClosedBy(device, apps, desktop));

    [Fact]
    public void Refusals_of_Windows_are_told_apart()
    {
        Assert.Equal("", SoundCheck.Reason(0));
        Assert.Equal("denied", SoundCheck.Reason(unchecked((int)0x80070005)));
        Assert.Equal("busy", SoundCheck.Reason(unchecked((int)0x8889000A)));
        Assert.Equal("failed", SoundCheck.Reason(unchecked((int)0x88890004)));
    }

    [Theory]
    [InlineData("service")]
    [InlineData("none")]
    [InlineData("off")]
    [InlineData("muted")]
    [InlineData("busy")]
    [InlineData("failed")]
    [InlineData("elsewhere")]
    [InlineData("split")]
    [InlineData("hears")]
    [InlineData("other")]
    [InlineData("zero")]
    [InlineData("quiet")]
    public void Every_answer_has_its_words(string key)
    {
        Assert.NotEqual("trouble.mic." + key, Loc.T("trouble.mic." + key));
        Assert.NotEqual("trouble.mic." + key + ".text", Loc.T("trouble.mic." + key + ".text"));
    }

    [Theory]
    [InlineData("device")]
    [InlineData("apps")]
    [InlineData("desktop")]
    [InlineData("any")]
    public void Every_closed_switch_leads_to_its_settings(string closed)
    {
        var trouble = new TroubleViewModel(null!);
        trouble.ShowMicrophone(new("closed", Closed: closed));
        Assert.NotEqual("trouble.mic.closed." + closed, trouble.Text);
        Assert.Equal(Loc.T("trouble.mic.privacy"), Assert.Single(trouble.Actions, a => a.Main).Title);
    }
}
