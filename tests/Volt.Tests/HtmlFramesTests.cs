using Volt.Core.Localization;
using Volt.Core.Testing;
using Volt.Storage.Export;

namespace Volt.Tests;

public class HtmlFramesTests
{
    [Fact]
    public void Html_report_contains_frame_statistics_when_frames_are_given()
    {
        var data = DemoData.Create(hot: false, durationSeconds: 120);
        var frames = DemoFrames.Create(hot: false, durationSeconds: 120).FrameMs;
        var loc = new Localizer("en");
        string with = HtmlReport.Build(data, loc, new ExportOptions { FrameTimesMs = frames, FramesApp = "demo-game" });
        string without = HtmlReport.Build(data, loc, new ExportOptions());
        Assert.Contains("1 % low", with);
        Assert.Contains("demo-game", with);
        Assert.DoesNotContain("1 % low", without);
        Assert.DoesNotContain("<script", with);
    }
}
