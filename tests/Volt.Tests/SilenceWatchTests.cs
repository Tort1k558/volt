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

// Each of the following mostly waits for its stand-in. In classes of their own they wait side by side.

public class PresentMonSilentTests
{
    internal const string Header = "echo Application,ProcessID,CPUStartQPCTimeInMs,FrameTime", Sleep = "ping -n 900 127.0.0.1 >nul"; // longer than any test waits: when it ends, it is started anew for that reason

    /// <summary>A stand-in for PresentMon that, as on Windows 11 26H2, only speaks when it need not follow frames to the screen.</summary>
    [Theory]
    [InlineData("if defined plain", true)]
    [InlineData("if not defined deaf", false)]
    public async Task Frames_arrive_although_presentmon_is_silent_at_first(string speaksWhen, bool plain)
    {
        using var pm = new StandIn($"""
            {Header}
            {speaksWhen} echo game.exe,42,1000.5,16.6
            {Sleep}
            """);
        using var capture = pm.Capture(speed: 5);
        int program = 0;
        capture.FrameReceived += f => Volatile.Write(ref program, f.ProcessId);
        Assert.True(capture.Start());
        await StandIn.Until(() => Volatile.Read(ref program) == 42, "no frame has come");
        // A frame that comes in the moment of switching takes the switch back, which needs a moment itself.
        await StandIn.Until(() => capture.Plain == plain, "it follows frames in the wrong way");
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
        using var capture = pm.Capture(speed: 5);
        int games = 0;
        capture.FrameReceived += f => { if (f.ProcessId == 42) Interlocked.Increment(ref games); };
        Assert.True(capture.Start());
        await StandIn.Until(() => Volatile.Read(ref games) > 0, "the game is never heard");
    }
}

public class LateGameTests
{
    /// <summary>
    /// Volt records first and the game comes later. The silence until then says nothing about PresentMon, so the full way has to come
    /// back; where it really stays silent, it is tried only this once.
    /// </summary>
    internal static async Task ComesLate(bool broken)
    {
        string game = "";
        using var pm = new StandIn($"""
            set deaf={(broken ? "1" : "")}
            if defined plain set deaf=
            {PresentMonSilentTests.Header}
            :next
            echo Volt.exe,{Environment.ProcessId},1000.5,16.6
            if exist "%~dp0game.txt" if not defined deaf echo game.exe,42,1000.5,16.6
            ping -n 2 127.0.0.1 >nul
            goto next
            """);
        game = pm.File("game.txt");
        using var capture = pm.Capture(speed: 3);
        int games = 0;
        capture.FrameReceived += f => { if (f.ProcessId == 42) Interlocked.Increment(ref games); };
        Assert.True(capture.Start());
        // The game begins while PresentMon does not follow frames to the screen.
        await StandIn.Until(() => pm.Launches() is [.., var last] && last.Contains("--no_track_display", StringComparison.Ordinal), "it is never tried without");
        File.WriteAllText(game, "");
        int expected = broken ? 4 : 3; // fully, without, fully again; and without for good where that was in vain
        await StandIn.Until(() => pm.Launches().Length >= expected, "it was not started often enough");
        await StandIn.Until(() => { int before = Volatile.Read(ref games); return before > 0 && capture.Plain == broken; }, "the game is not heard in the right way");
        int heard = Volatile.Read(ref games);
        await StandIn.Until(() => Volatile.Read(ref games) >= heard + 3, "it has stopped speaking");
        await Task.Delay(8_000); // 24 seconds of its time: looked at every three, silence counts after fifteen
        Assert.Equal(broken, capture.Plain);
        Assert.Equal(expected, pm.Launches().Length);
    }

    [Fact]
    public Task A_game_that_comes_late_does_not_lose_the_time_of_the_graphics_card() => ComesLate(broken: false);
}

public class LateGameDeafTests
{
    [Fact]
    public Task Where_presentmon_really_stays_silent_it_is_tried_only_once_more() => LateGameTests.ComesLate(broken: true);
}

public class PresentMonStalledTests
{
    /// <summary>A stand-in that tells of a frame, goes on running and says nothing more.</summary>
    [Fact]
    public async Task Presentmon_that_has_gone_silent_is_started_anew()
    {
        using var pm = new StandIn($"""
            {PresentMonSilentTests.Header}
            echo game.exe,42,1000.5,16.6
            {PresentMonSilentTests.Sleep}
            """);
        int frames = 0;
        using (var capture = pm.Capture(speed: 10))
        {
            capture.FrameReceived += _ => Interlocked.Increment(ref frames);
            Assert.True(capture.Start());
            await StandIn.Until(() => Volatile.Read(ref frames) >= 2, "it was not started anew");
            Assert.False(capture.Plain);
        }
        Assert.All(pm.Launches(), l => Assert.DoesNotContain("--no_track_display", l));
    }
}

public class PresentMonEndedTests
{
    /// <summary>A stand-in that ends by itself, as PresentMon does when it crashes, and may tell of a frame before.</summary>
    private static StandIn Ending(bool speaks) => new($"""
        {(speaks ? PresentMonSilentTests.Header : "rem silent")}
        {(speaks ? "echo game.exe,42,1000.5,16.6" : "rem silent")}
        exit /b 5
        """);

    [Fact]
    public async Task Presentmon_is_started_anew_when_it_has_ended_during_a_game()
    {
        using var pm = Ending(speaks: true);
        using var capture = pm.Capture(speed: 10);
        int frames = 0;
        capture.FrameReceived += _ => Interlocked.Increment(ref frames);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(capture.Start());
        await StandIn.Until(() => Volatile.Read(ref frames) >= 3, "it was not started anew");
        // Again, but not all the time: at most once in thirty seconds of its time.
        Assert.InRange(pm.Launches().Length, 3, 2 + (int)(clock.Elapsed.TotalSeconds * 10 / 30));
    }

    [Fact]
    public async Task What_never_worked_is_not_tried_for_ever()
    {
        using var pm = Ending(speaks: false);
        using var capture = pm.Capture(speed: 10);
        Assert.True(capture.Start());
        await StandIn.Until(() => pm.Launches().Length > 0, "it was never started");
        await Task.Delay(5000); // 50 seconds of its time; what has worked is tried again after thirty
        Assert.Single(pm.Launches());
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
        using var capture = pm.Capture(speed: 1);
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
