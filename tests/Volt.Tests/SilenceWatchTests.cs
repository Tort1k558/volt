using Volt.Windows.Frames;

namespace Volt.Tests;

public class SilenceWatchTests
{
    [Fact]
    public void Silence_is_tried_the_other_way_and_taken_back_when_that_does_not_help()
    {
        var w = new SilenceWatch();
        Assert.False(w.Switch(10, false)); // too early to tell
        Assert.False(w.Switch(100, true)); // it works
        Assert.True(w.Switch(16, false));
        Assert.True(w.Plain);
        Assert.False(w.Switch(500, true)); // it has helped and stays
        Assert.True(w.Switch(16, false)); // it has not
        Assert.False(w.Plain);
        Assert.False(w.Switch(60, false)); // a still screen must not cost a new start every few seconds
        Assert.True(w.Switch(121, false));
    }

    [Fact]
    public void A_way_that_worked_in_the_last_moment_is_kept()
    {
        var w = new SilenceWatch();
        Assert.True(w.Switch(16, false));
        Assert.True(w.Switch(16, false)); // too slow by a hair
        w.Keep();
        Assert.True(w.Plain);
        Assert.False(w.Switch(10, false)); // and it gets its time again
    }

    /// <summary>A stand-in for PresentMon that, as on Windows 11 26H2, only speaks when it need not follow frames to the screen.</summary>
    [Theory]
    [InlineData("--no_track_display", true)]
    [InlineData("--output_stdout", false)]
    public async Task Frames_arrive_although_presentmon_is_silent_at_first(string speaksWith, bool plain)
    {
        string work = Path.Combine(Path.GetTempPath(), "volt-silent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string script = Path.Combine(work, "pm.cmd");
            File.WriteAllText(script, $"""
                @echo off
                echo %* | find "--terminate_existing_session" >nul && exit /b 0
                echo %* | find "{speaksWith}" >nul && (echo Application,ProcessID,CPUStartQPCTimeInMs,FrameTime& echo game.exe,42,1000.5,16.6)
                ping -n 60 127.0.0.1 >nul
                """.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            using var capture = new PresentMonCapture { Find = () => script, SecondsPerSecond = 10 };
            var frame = new TaskCompletionSource<PresentFrame>();
            capture.FrameReceived += f => frame.TrySetResult(f);
            Assert.True(capture.Start());
            Assert.Equal(42, (await frame.Task.WaitAsync(TimeSpan.FromSeconds(60))).ProcessId);
            // A frame that comes in the moment of switching takes the switch back, which needs a moment itself.
            for (int i = 0; i < 100 && capture.Plain != plain; i++) await Task.Delay(100);
            Assert.Equal(plain, capture.Plain);
        }
        finally { await Task.Delay(300); try { Directory.Delete(work, true); } catch (IOException) { } }
    }
}
