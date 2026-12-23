using Volt.Core.Model;
using Volt.Storage;

namespace Volt.Tests;

/// <summary>The real thing, a drive without a free byte, is in tools/dev/fulldisk-test.ps1.</summary>
public class FullDriveTests
{
    private static readonly DateTime Start = new(2026, 12, 23, 18, 0, 0, DateTimeKind.Utc);
    private static Frame At(int i) => new() { Utc = Start.AddSeconds(i), OffsetMs = i * 1000, Readings = [new(0, i, SampleStatus.Ok)] };

    [Fact]
    public void A_last_minute_that_did_not_fit_is_added_at_the_next_start()
    {
        using var dir = new TempDir();
        long id;
        using (var db = VoltDatabase.Open(dir.Path))
        {
            id = db.CreateSession(new SessionInfo { Name = "r", StartedUtc = Start, PeriodMs = 1000 }, [new("g", DeviceKind.Other, "G")], [new("m", "g", "M", MetricKind.Other, "", "T")]);
            db.AppendFrames(id, 0, Enumerable.Range(0, 5).Select(At).ToList(), 0);
            using (var log = new CrashLog(CrashLog.PathFor(dir.Path, id))) log.Append(new(3, 0, Enumerable.Range(3, 6).Select(At).ToList(), [], []));
            db.FinishSession(id, SessionStatus.StoppedLowDisk, 4000);
        }
        using var next = VoltDatabase.Open(dir.Path);
        Assert.Equal(0, next.RecoverInterrupted());
        var s = next.LoadSession(id)!;
        Assert.Equal(Enumerable.Range(0, 9).Select(i => i * 1000L), s.FrameOffsetsMs);
        Assert.Equal((SessionStatus.StoppedLowDisk, 8000L), (s.Info.Status, s.Info.DurationMs));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.log"));
    }

    [Fact]
    public void Without_a_real_database_nothing_is_recorded()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.OpenInMemory(dir.Path);
        Assert.Empty(db.ListSessions());
        using var recorder = new SessionRecorder(db, () => long.MaxValue);
        Assert.Throws<IOException>(() => recorder.Start(new SessionInfo { Name = "r" }, [], []));
        Assert.Empty(Directory.GetFiles(dir.Path));
        // The last minute of an earlier recording waits for the real database.
        string log = CrashLog.PathFor(dir.Path, 7);
        File.WriteAllText(log, "x");
        db.RecoverInterrupted();
        Assert.Empty(db.BackgroundSessions());
        Assert.True(File.Exists(log));
    }

    [Fact]
    public void Free_space_is_that_of_the_nearest_existing_folder()
    {
        using var dir = new TempDir();
        Assert.InRange(SessionRecorder.FreeSpace(Path.Combine(dir.Path, "not", "yet", "volt.db")), 1, long.MaxValue - 1);
    }

    [Fact]
    public void A_missing_data_folder_is_not_forgotten()
    {
        var s = new Volt.Desktop.Services.AppSettings { DataDirectory = "X:\\Volt", FolderMissing = true };
        Assert.Equal((Volt.Desktop.Services.AppSettings.DefaultDirectory, "X:\\Volt"), (s.EffectiveDataDirectory, s.DataDirectory));
    }
}
