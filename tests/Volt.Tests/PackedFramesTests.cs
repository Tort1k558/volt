using Microsoft.Data.Sqlite;
using Volt.Core.Model;
using Volt.Storage;

namespace Volt.Tests;

/// <summary>Old recordings take less room, and nobody may notice anything else.</summary>
public class PackedFramesTests
{
    private static List<VoltDatabase.PresentRow> Rows(int count, int seed = 1)
    {
        var random = new Random(seed);
        double t = 0;
        return Enumerable.Range(0, count).Select(i =>
        {
            double ms = i % 97 == 0 ? 180 : 6 + random.NextDouble();
            t += ms + (i % 500 == 0 ? 3000 : 0); // a break in between
            return new VoltDatabase.PresentRow(t, ms, i % 7 == 0 ? double.NaN : ms * 0.8, i < 50 ? double.NaN : ms * 2, i % 11 == 0 ? double.NaN : ms * 0.6);
        }).ToList();
    }

    private static long Session(VoltDatabase db, int frames, DateTime? started = null, int seed = 1)
    {
        long id = db.CreateSession(new SessionInfo { Name = "game", StartedUtc = started ?? DateTime.UtcNow.AddDays(-40) }, [], []);
        db.AppendPresentFrames(id, Rows(frames, seed));
        db.FinishSession(id, SessionStatus.Completed, 60_000);
        return id;
    }

    private static object? Raw(VoltDatabase db, string sql)
    {
        using var c = new SqliteConnection($"Data Source={db.FilePath};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    [Fact]
    public void Every_reader_gets_the_same_as_before()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long id = Session(db, 20_000);
        var (rows, timings, times, list) = (db.LoadPresentFrames(id), db.LoadFrameTimings(id), db.LoadFrameTimes(id), db.ListFrameSessions());
        string stats = System.Text.Json.JsonSerializer.Serialize(db.FrameStatsCached(id));
        Assert.Equal([id], db.SessionsToPack(DateTime.UtcNow.AddDays(-30)));
        Assert.True(db.PackFrames(id));
        Assert.Equal(0L, Raw(db, "SELECT COUNT(*) FROM present_frames"));
        Assert.True((long)Raw(db, "SELECT LENGTH(data) FROM packed_frames")! < 20_000 * 12);
        Assert.Equal(rows, db.LoadPresentFrames(id));
        Assert.Equal(timings, db.LoadFrameTimings(id));
        Assert.Equal(times, db.LoadFrameTimes(id));
        Assert.Equal(list, db.ListFrameSessions());
        Assert.Equal(stats, System.Text.Json.JsonSerializer.Serialize(db.FrameStatsCached(id)));
        Assert.Empty(db.SessionsToPack(DateTime.UtcNow.AddDays(-30)));
        Assert.False(db.PackFrames(id));
    }

    [Fact]
    public void Recent_recordings_stay_as_they_are()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        Session(db, 100, DateTime.UtcNow.AddDays(-3));
        Assert.Empty(db.SessionsToPack(DateTime.UtcNow.AddDays(-30)));
    }

    [Fact]
    public void An_end_in_the_middle_loses_nothing()
    {
        using var dir = new TempDir();
        List<VoltDatabase.PresentRow> before;
        long id;
        using (var db = VoltDatabase.Open(dir.Path))
        {
            id = Session(db, 20_000);
            before = db.LoadPresentFrames(id);
            db.PackFrames(id);
            // Some single rows are still there, as after a power cut.
            Raw(db, $"INSERT INTO present_frames(session_id, offset_us, frame_us) VALUES({id}, 5, 5), ({id}, 6, 6);");
        }
        using var again = VoltDatabase.Open(dir.Path);
        Assert.Equal(before, again.LoadPresentFrames(id));
        Assert.Equal(before.Count, again.LoadFrameTimings(id).Count);
        Assert.Equal([id], again.SessionsToPack(DateTime.UtcNow));
        Assert.True(again.PackFrames(id));
        Assert.Equal(0L, Raw(again, "SELECT COUNT(*) FROM present_frames"));
        Assert.Equal(before, again.LoadPresentFrames(id));
    }

    [Fact]
    public void A_cancelled_run_keeps_the_frames()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long id = Session(db, 3000);
        var before = db.LoadPresentFrames(id);
        Assert.Throws<OperationCanceledException>(() => db.PackFrames(id, new CancellationToken(true)));
        Assert.Equal(before, db.LoadPresentFrames(id));
    }

    [Fact]
    public void A_deleted_recording_takes_its_packed_frames_along()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long id = Session(db, 500);
        db.PackFrames(id);
        db.DeleteSession(id);
        Assert.Equal(0L, Raw(db, "SELECT COUNT(*) FROM packed_frames"));
    }

    /// <summary>An older build does not know the packed frames. It deletes the recording and gives its number to a new one.</summary>
    [Fact]
    public void Packed_frames_never_appear_in_another_recording()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long id = Session(db, 500);
        db.PackFrames(id);
        Raw(db, $"DELETE FROM sessions WHERE id={id};");
        long next = Session(db, 40, DateTime.UtcNow, seed: 9);
        Assert.Equal(id, next);
        Assert.Equal(40, db.LoadPresentFrames(next).Count);
        Assert.Equal(40, db.LoadFrameTimes(next).Count);
        Assert.True(db.PackFrames(next));
        Assert.Equal(40, db.LoadPresentFrames(next).Count);
    }

    [Fact]
    public void Extreme_values_survive_and_damage_is_noticed()
    {
        RawFrame[] rows = [new(0, 0, RawFrame.None, RawFrame.None, RawFrame.None), new(long.MaxValue / 4, 1, 0, -5, long.MaxValue / 4), new(7, 90_000_000, RawFrame.None, 3, 0)];
        byte[] data = FramePacker.Pack(rows);
        Assert.Equal(rows, FramePacker.Unpack(data, rows.Length));
        Assert.Empty(FramePacker.Unpack(FramePacker.Pack([]), 0));
        Assert.Throws<InvalidDataException>(() => FramePacker.Unpack(data, rows.Length + 1));
        Assert.Throws<InvalidDataException>(() => FramePacker.Unpack(data, rows.Length - 1));
        Assert.Throws<InvalidDataException>(() => FramePacker.Unpack([9, 1, 2], 1));
    }
}
