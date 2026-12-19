using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Core.Testing;
using Volt.Storage;
using static Volt.Tests.TestData;

namespace Volt.Tests;

public class BackgroundRecordingTests
{
    private static Frame FrameAt(int second) => new()
    {
        Utc = Start.AddSeconds(second),
        OffsetMs = 1000L * second,
        Readings = [new Reading(0, second, SampleStatus.Ok)],
    };

    [Fact]
    public void Rolling_session_keeps_only_the_window_and_stays_hidden()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long id = db.CreateSession(new SessionInfo { Name = "bg", StartedUtc = Start, PeriodMs = 1000, Status = SessionStatus.Recording },
            [Cpu], [Load()], VoltDatabase.KindBackground);
        db.AppendFrames(id, 0, Enumerable.Range(0, 100).Select(FrameAt).ToList());

        Assert.Empty(db.ListSessions());
        Assert.Equal(60, db.TrimBefore(id, 60_000));

        var data = db.LoadSession(id)!;
        Assert.Equal(40, data.FrameOffsetsMs.Length);
        Assert.Equal(60_000, data.FrameOffsetsMs[0]);
        Assert.Equal(60, data.Series[0].V[0]);
        Assert.Equal(40, data.Series[0].Count);

        db.PromoteToManual(id, "Before the crash");
        Assert.Equal("Before the crash", db.ListSessions().Single().Name);
    }

    [Fact]
    public void Slice_rebases_offsets_and_keeps_events_in_range()
    {
        var data = DemoData.Create(hot: true, durationSeconds: 600);
        var slice = SessionSlicer.Slice(data, 300_000, 480_000, "slice");
        Assert.Equal(0, slice.FrameOffsetsMs[0]);
        Assert.True(slice.Info.DurationMs is >= 179_000 and <= 180_000);
        Assert.All(slice.Series, s => Assert.All(s.T, t => Assert.InRange(t, 0, slice.Info.DurationMs)));
        Assert.All(slice.Events, e => Assert.InRange(e.StartMs, 0, slice.Info.DurationMs));
        Assert.Contains(slice.Events, e => e.RuleId == "commit-high");
        Assert.Equal(data.Series.Count, slice.Series.Count);
    }

    [Fact]
    public void Recorder_trims_while_recording()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        using var recorder = new SessionRecorder(db);
        long id = recorder.Start(new SessionInfo { Name = "bg", StartedUtc = Start, PeriodMs = 1000 }, [Cpu], [Load()], VoltDatabase.KindBackground);
        for (int i = 0; i < 30; i++) recorder.OnFrame(FrameAt(i));
        recorder.Stop();
        Assert.Equal(30, db.LoadSession(id)!.FrameOffsetsMs.Length);
    }
}
