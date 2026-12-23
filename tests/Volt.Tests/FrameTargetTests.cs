using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Storage;

namespace Volt.Tests;

public class FrameTargetTests
{
    private const int Game = 1, Browser = 2, Other = 3, Volt_ = 9;
    private readonly HashSet<int> _alive = [Game, Browser, Other, Volt_];
    private FrameTarget New() => new(p => p == Browser, _alive.Contains);
    private static Dictionary<int, int> F(int game = 0, int browser = 0, int other = 0) => new() { [Game] = game, [Browser] = browser, [Other] = other };

    [Fact]
    public void A_video_does_not_beat_the_game_in_front()
    {
        var t = New();
        for (int i = 0; i < 5; i++) Assert.Equal(Game, t.Look(F(30, 60), Game, 1, true));
    }

    [Fact]
    public void Minimising_the_game_to_press_stop_changes_nothing()
    {
        var t = New();
        t.Look(F(120, 60), Game, 1, true);
        for (int i = 0; i < 20; i++) Assert.Equal(Game, t.Look(F(0, 60, 60), i < 10 ? Volt_ : Other, 1, true));
        _alive.Remove(Game); // it has ended; the recording is still about it
        Assert.Equal(Game, t.Look(F(0, 60, 60), Other, 1, true));
    }

    [Fact]
    public void A_recording_started_in_front_of_a_video_finds_the_game_later()
    {
        var t = New();
        Assert.Null(t.Look(F(0, 60), Volt_, 1, true)); // a video is never guessed
        t.Look(F(0, 60), Browser, 1, true);
        Assert.True(t.Open);
        t.Look(F(100, 60), Game, 1, true);
        t.Look(F(100, 60), Game, 1, true);
        Assert.Equal(Game, t.Look(F(100, 60), Game, 1, true));
        Assert.False(t.Open);
    }

    [Fact]
    public void A_guess_gives_way_to_what_is_in_front()
    {
        var t = New();
        Assert.Equal(Other, t.Look(F(0, 0, 60), Volt_, 1, true));
        for (int i = 0; i < 3; i++) t.Look(F(100, 0, 60), Game, 1, true);
        Assert.Equal(Game, t.Current);
    }

    [Fact]
    public void The_overlay_moves_on_to_the_next_game_and_forgets_a_closed_one()
    {
        var t = New();
        t.Look(F(100), Game, 1, false);
        for (int i = 0; i < 3; i++) t.Look(F(50, 0, 90), Other, 1, false);
        Assert.Equal(Other, t.Current);
        for (int i = 0; i < 5; i++) t.Look(F(0, 60, 90), Browser, 1, false);
        Assert.Equal(Other, t.Current); // a look into the browser while the game goes on
        _alive.Remove(Other);
        Assert.Null(t.Look(F(0, 60), Volt_, 1, false));
    }

    [Fact]
    public void A_blinking_cursor_is_no_game()
    {
        var t = New();
        Assert.Null(t.Look(F(0, 0, 3), Other, 1, true));
        Assert.Null(t.Look(F(0, 0, 60), Other, 5, true));
    }

    [Fact]
    public void Frames_of_the_wrong_program_leave_the_recording()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        using var recorder = new SessionRecorder(db);
        var start = DateTime.UtcNow;
        long id = recorder.Start(new SessionInfo { Name = "x", StartedUtc = start, PeriodMs = 1000 }, [new("g", DeviceKind.Other, "G")], [new("m", "g", "M", MetricKind.Other, "", "T")]);
        Frame At(int i) => new() { Utc = start.AddSeconds(i), OffsetMs = 5000 + i * 1000, Readings = [new(0, i, SampleStatus.Ok)] };
        recorder.OnFrame(At(0));
        for (int i = 0; i < 60; i++) recorder.OnPresentFrame(5000 + i * 16, 16, double.NaN, double.NaN); // the video
        recorder.FlushNow();
        recorder.ForgetFramesBefore(6000);
        for (int i = 0; i < 10; i++) recorder.OnPresentFrame(6000 + i * 8, 8, double.NaN, double.NaN);
        recorder.OnFrame(At(1));
        recorder.Stop();
        var frames = db.LoadPresentFrames(id);
        Assert.Equal((10, 8d), (frames.Count, frames.Average(f => f.FrameMs)));
        Assert.Equal(2, db.LoadSession(id)!.FrameOffsetsMs.Length);
    }
}
