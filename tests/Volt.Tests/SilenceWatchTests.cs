using Volt.Windows.Frames;

namespace Volt.Tests;

public class SilenceWatchTests
{
    /// <summary>Reads a file into which the stand-in may be writing at this moment; neither of the two may lock the other out.</summary>
    private static string ReadBeside(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }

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

    /// <summary>Seen on a server: the real PresentMon tells of the window of Volt and of no game until it need not follow frames to the screen.</summary>
    [Fact]
    public async Task The_window_of_volt_is_no_sign_that_games_are_heard()
    {
        string work = Path.Combine(Path.GetTempPath(), "volt-own-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string script = Path.Combine(work, "pm.cmd");
            File.WriteAllText(script, $"""
                @echo off
                echo %* | find "--terminate_existing_session" >nul && exit /b 0
                echo Application,ProcessID,CPUStartQPCTimeInMs,FrameTime
                echo Volt.exe,{Environment.ProcessId},1000.5,16.6
                echo %* | find "--no_track_display" >nul && echo game.exe,42,1000.5,16.6
                ping -n 60 127.0.0.1 >nul
                """.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            using var capture = new PresentMonCapture { Find = () => script, SecondsPerSecond = 10 };
            var game = new TaskCompletionSource();
            capture.FrameReceived += f => { if (f.ProcessId == 42) game.TrySetResult(); };
            Assert.True(capture.Start());
            await game.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally { await Task.Delay(300); try { Directory.Delete(work, true); } catch (IOException) { } }
    }

    /// <summary>
    /// Volt records first and the game comes later. The silence until then says nothing about PresentMon, so the full way has to come
    /// back; where it really stays silent, it is tried only this once.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_game_that_comes_late_does_not_lose_the_time_of_the_graphics_card(bool broken)
    {
        string work = Path.Combine(Path.GetTempPath(), "volt-late-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string script = Path.Combine(work, "pm.cmd"), game = Path.Combine(work, "game.txt"), starts = Path.Combine(work, "starts.txt");
            File.WriteAllText(script, $"""
                @echo off
                echo %* | find "--terminate_existing_session" >nul && exit /b 0
                echo %*>>"{starts}"
                set deaf={(broken ? "1" : "")}
                echo %* | find "--no_track_display" >nul && set deaf=
                echo Application,ProcessID,CPUStartQPCTimeInMs,FrameTime
                :next
                echo Volt.exe,{Environment.ProcessId},1000.5,16.6
                if exist "{game}" if not defined deaf echo game.exe,42,1000.5,16.6
                ping -n 2 127.0.0.1 >nul
                goto next
                """.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            using (var capture = new PresentMonCapture { Find = () => script, SecondsPerSecond = 5 })
            {
                var heard = new TaskCompletionSource();
                capture.FrameReceived += f => { if (f.ProcessId == 42) heard.TrySetResult(); };
                Assert.True(capture.Start());
                // The game begins while PresentMon does not follow frames to the screen.
                for (int i = 0; i < 300 && !(File.Exists(starts) && ReadBeside(starts).Contains("--no_track_display", StringComparison.Ordinal)); i++) await Task.Delay(100);
                File.WriteAllText(game, "");
                await heard.Task.WaitAsync(TimeSpan.FromSeconds(60));
                await Task.Delay(20_000); // 100 seconds of its time
                Assert.Equal(broken, capture.Plain);
            }
            Assert.Equal(broken ? 4 : 3, File.ReadAllLines(starts).Length);
        }
        finally { await Task.Delay(300); try { Directory.Delete(work, true); } catch (IOException) { } }
    }

    [Fact]
    public void Silence_after_frames_is_asked_about_less_and_less_often()
    {
        var w = new SilenceWatch();
        Assert.False(w.Stalled(59));
        Assert.True(w.Stalled(61));
        Assert.False(w.Stalled(61)); // counted from the new start
        Assert.True(w.Stalled(121));
        for (int i = 0; i < 10; i++) w.Stalled(10_000);
        Assert.False(w.Stalled(599));
        Assert.True(w.Stalled(601));
        w.Works();
        Assert.True(w.Stalled(61));
        Assert.False(w.Plain); // the way that has worked is kept
    }

    /// <summary>A stand-in that tells of a frame, goes on running and says nothing more.</summary>
    [Fact]
    public async Task Presentmon_that_has_gone_silent_is_started_anew()
    {
        string work = Path.Combine(Path.GetTempPath(), "volt-stalled-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string script = Path.Combine(work, "pm.cmd"), starts = Path.Combine(work, "starts.txt");
            File.WriteAllText(script, $"""
                @echo off
                echo %* | find "--terminate_existing_session" >nul && exit /b 0
                echo %*>>"{starts}"
                (echo Application,ProcessID,CPUStartQPCTimeInMs,FrameTime& echo game.exe,42,1000.5,16.6)
                ping -n 60 127.0.0.1 >nul
                """.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            int frames = 0;
            using (var capture = new PresentMonCapture { Find = () => script, SecondsPerSecond = 10 })
            {
                capture.FrameReceived += _ => Interlocked.Increment(ref frames);
                Assert.True(capture.Start());
                for (int i = 0; i < 300 && Volatile.Read(ref frames) < 2; i++) await Task.Delay(100);
                Assert.False(capture.Plain);
            }
            Assert.True(frames >= 2);
            Assert.All(File.ReadAllLines(starts), l => Assert.DoesNotContain("--no_track_display", l));
        }
        finally { await Task.Delay(300); try { Directory.Delete(work, true); } catch (IOException) { } }
    }

    /// <summary>A stand-in that ends by itself, as PresentMon does when it crashes: it counts its starts and may tell of a frame before.</summary>
    private static async Task<(int Starts, List<int> Programs)> EndsByItself(bool speaks, double seconds)
    {
        string work = Path.Combine(Path.GetTempPath(), "volt-ending-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string script = Path.Combine(work, "pm.cmd"), starts = Path.Combine(work, "starts.txt");
            File.WriteAllText(script, $"""
                @echo off
                echo %* | find "--terminate_existing_session" >nul && exit /b 0
                echo start>>"{starts}"
                {(speaks ? "(echo Application,ProcessID,CPUStartQPCTimeInMs,FrameTime& echo game.exe,42,1000.5,16.6)" : "rem silent")}
                exit /b 5
                """.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            var programs = new List<int>();
            using (var capture = new PresentMonCapture { Find = () => script, SecondsPerSecond = 10 })
            {
                capture.FrameReceived += f => { lock (programs) programs.Add(f.ProcessId); };
                Assert.True(capture.Start());
                await Task.Delay(TimeSpan.FromSeconds(seconds));
            }
            return (File.ReadAllLines(starts).Length, programs);
        }
        finally { await Task.Delay(300); try { Directory.Delete(work, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task Presentmon_is_started_anew_when_it_has_ended_during_a_game()
    {
        var (starts, programs) = await EndsByItself(speaks: true, seconds: 14); // 140 seconds of its time
        Assert.InRange(starts, 2, 6); // again, but not all the time
        Assert.InRange(programs.Count, 2, starts);
    }

    [Fact]
    public async Task What_never_worked_is_not_tried_for_ever()
    {
        var (starts, _) = await EndsByItself(speaks: false, seconds: 8);
        Assert.Equal(1, starts);
    }
}
