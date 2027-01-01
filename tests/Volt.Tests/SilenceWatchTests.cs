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
}

/// <summary>The real capture with a stand-in for PresentMon. Time passes by hand, so each of them says to the second when something has to happen.</summary>
public class PresentMonWatchTests
{
    private const string Header = "echo Application,ProcessID,CPUStartQPCTimeInMs,FrameTime", Sleep = "ping -n 900 127.0.0.1 >nul"; // longer than any test waits: when it ends, it is started anew for that reason
    private const string Plainly = "--no_track_display";

    private sealed class Heard
    {
        private int _games, _own;
        public int Games => Volatile.Read(ref _games);
        /// <summary>Frames of the window of Volt: the stand-in runs, whatever it says of games.</summary>
        public int Own => Volatile.Read(ref _own);
        public Heard(PresentMonCapture capture) => capture.FrameReceived += f => Interlocked.Increment(ref f.ProcessId == Environment.ProcessId ? ref _own : ref _games);
    }

    /// <summary>A stand-in for PresentMon that, as on Windows 11 26H2, only speaks when it need not follow frames to the screen.</summary>
    [Fact]
    public async Task Frames_arrive_although_presentmon_is_silent_at_first()
    {
        using var pm = new StandIn($"""
            {Header}
            if defined plain echo game.exe,42,1000.5,16.6
            {Sleep}
            """);
        var clock = new HandClock();
        using var capture = pm.Capture(clock);
        var heard = new Heard(capture);
        Assert.True(capture.Start());
        clock.Pass(14);
        Assert.Equal(1, capture.Launched);
        clock.Pass(1);
        Assert.Equal(2, capture.Launched);
        await StandIn.Until(() => heard.Games > 0, "no frame has come");
        Assert.True(capture.Plain);
        Assert.Contains(Plainly, pm.Launches()[^1]);
    }

    [Fact]
    public async Task What_speaks_is_left_alone()
    {
        using var pm = new StandIn($"""
            {Header}
            echo game.exe,42,1000.5,16.6
            {Sleep}
            """);
        var clock = new HandClock();
        using var capture = pm.Capture(clock);
        var heard = new Heard(capture);
        Assert.True(capture.Start());
        await StandIn.Until(() => heard.Games > 0, "no frame has come");
        clock.Pass(59);
        Assert.Equal((false, 1), (capture.Plain, capture.Launched));
        Assert.DoesNotContain(Plainly, Assert.Single(pm.Launches()));
    }

    /// <summary>Seen on a server: the real PresentMon tells of the window of Volt and of no game until it need not follow frames to the screen.</summary>
    [Fact]
    public async Task The_window_of_volt_is_no_sign_that_games_are_heard()
    {
        using var pm = new StandIn($"""
            {Header}
            echo Volt.exe,{Environment.ProcessId},1000.5,16.6
            if defined plain echo game.exe,42,1000.5,16.6
            {Sleep}
            """);
        var clock = new HandClock();
        using var capture = pm.Capture(clock);
        var heard = new Heard(capture);
        Assert.True(capture.Start());
        await StandIn.Until(() => heard.Own > 0, "the stand-in does not speak");
        clock.Pass(15);
        await StandIn.Until(() => heard.Games > 0, "the game is never heard");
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
        using var pm = new StandIn($"""
            set deaf={(broken ? "1" : "")}
            if defined plain set deaf=
            {Header}
            :next
            echo Volt.exe,{Environment.ProcessId},1000.5,16.6
            if exist "%~dp0game.txt" if not defined deaf echo game.exe,42,1000.5,16.6
            ping -n 2 127.0.0.1 >nul
            goto next
            """);
        var clock = new HandClock();
        using var capture = pm.Capture(clock);
        var heard = new Heard(capture);
        Assert.True(capture.Start());
        await StandIn.Until(() => heard.Own > 0, "the stand-in does not speak");
        clock.Pass(15);
        Assert.Equal(2, capture.Launched);
        // The game begins while PresentMon does not follow frames to the screen.
        File.WriteAllText(pm.File("game.txt"), "");
        await StandIn.Until(() => heard.Games > 0, "the game is not heard without following");
        Assert.True(capture.Plain);
        var (games, own) = (heard.Games, heard.Own);
        clock.Pass(3);
        Assert.Equal(3, capture.Launched);
        if (broken)
        {
            await StandIn.Until(() => heard.Own > own, "the stand-in does not speak");
            clock.Pass(15);
            Assert.Equal(4, capture.Launched); // without for good where that was in vain
        }
        await StandIn.Until(() => heard.Games > games, "the game is not heard in the end");
        Assert.Equal(broken, capture.Plain);
        // More than every time after which anything is tried again.
        for (int i = 0; i < 5; i++)
        {
            int before = heard.Games;
            clock.Pass(15);
            await StandIn.Until(() => heard.Games > before, "it has stopped speaking");
        }
        Assert.Equal((broken, broken ? 4 : 3), (capture.Plain, capture.Launched));
        bool[] plainly = broken ? [false, true, false, true] : [false, true, false];
        Assert.Equal(plainly, pm.Launches().Select(l => l.Contains(Plainly, StringComparison.Ordinal)));
    }

    /// <summary>A stand-in that tells of a frame, goes on running and says nothing more.</summary>
    [Fact]
    public async Task Presentmon_that_has_gone_silent_is_started_anew()
    {
        using var pm = new StandIn($"""
            {Header}
            echo game.exe,42,1000.5,16.6
            {Sleep}
            """);
        var clock = new HandClock();
        using var capture = pm.Capture(clock);
        var heard = new Heard(capture);
        Assert.True(capture.Start());
        await StandIn.Until(() => heard.Games == 1, "no frame has come");
        clock.Pass(59);
        Assert.Equal(1, capture.Launched);
        clock.Pass(1);
        Assert.Equal(2, capture.Launched);
        await StandIn.Until(() => heard.Games == 2, "it was not started anew");
        Assert.False(capture.Plain);
        Assert.All(pm.Launches(), l => Assert.DoesNotContain(Plainly, l));
    }

    /// <summary>A stand-in that ends by itself, as PresentMon does when it crashes.</summary>
    [Fact]
    public async Task Presentmon_is_started_anew_when_it_has_ended_during_a_game()
    {
        using var pm = new StandIn($"""
            {Header}
            echo game.exe,42,1000.5,16.6
            exit /b 5
            """);
        var clock = new HandClock();
        using var capture = pm.Capture(clock);
        var heard = new Heard(capture);
        Assert.True(capture.Start());
        for (int start = 1; start <= 3; start++)
        {
            await StandIn.Until(() => heard.Games == start && !capture.Running, $"start {start} has not ended");
            Assert.Equal(start, capture.Launched);
            clock.Pass(29); // again, but not all the time
            Assert.Equal(start, capture.Launched);
            clock.Pass(1);
            Assert.Equal(start + 1, capture.Launched);
        }
    }

    [Fact]
    public async Task What_never_worked_is_not_tried_for_ever()
    {
        using var pm = new StandIn("exit /b 5");
        var clock = new HandClock();
        using var capture = pm.Capture(clock);
        Assert.True(capture.Start());
        await StandIn.Until(() => !capture.Running, "it has not ended");
        clock.Pass(900);
        Assert.Equal(1, capture.Launched);
    }
}

public class CoveringGameTests
{
    /// <summary>A game with the screen for itself is told from one that only looks like it.</summary>
    [Theory]
    [InlineData("Hardware: Legacy Flip", true)]
    [InlineData("Hardware: Independent Flip", false)]
    public async Task A_game_that_covers_everything_is_noticed(string mode, bool covers)
    {
        using var pm = new StandIn($"""
            echo Application,ProcessID,SwapChainAddress,PresentMode,CPUStartQPCTimeInMs,FrameTime
            :next
            echo game.exe,{Environment.ProcessId + 1},0x1,{mode},1000.5,16.6
            echo game.exe,{Environment.ProcessId + 1},0x1,{mode},1017.1,16.6
            ping -n 2 127.0.0.1 >nul
            goto next
            """);
        using var capture = pm.Capture(new HandClock());
        using var source = new FrameSource(capture) { FixedTarget = Environment.ProcessId + 1 };
        Assert.Null(source.Covers); // nothing runs yet
        int frames = 0;
        capture.FrameReceived += _ => Interlocked.Increment(ref frames);
        Assert.True(capture.Start());
        await StandIn.Until(() => Volatile.Read(ref frames) >= 2, "no frame has come");
        var sink = new Volt.Core.Sampling.ReadingSink();
        sink.Begin(0, source.Metrics.Count);
        source.Poll(0, sink);
        Assert.Equal(covers, source.Covers);
        source.Poll(1, sink); // a moment without frames, as while it is minimised, changes nothing
        Assert.Equal(covers, source.Covers);
    }
}
