using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Storage;

namespace Volt.Tests;

/// <summary>What is left of a recording when everything ends at once.</summary>
public class CrashLogTests
{
    private static readonly DateTime Start = new(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DeviceInfo[] Devices = [new("d", DeviceKind.Other, "D")];
    private static readonly MetricInfo[] Metrics = [new("a", "d", "A", MetricKind.Other, "", "T"), new("b", "d", "B", MetricKind.Other, "", "T")];
    private static Frame FrameAt(int i) => new() { Utc = Start.AddSeconds(i), OffsetMs = 5000 + i * 1000, Readings = [new Reading(0, i + 0.25, SampleStatus.Ok), new Reading(1, double.NaN, i % 3 == 0 ? SampleStatus.ReadError : SampleStatus.AccessDenied)] };

    private static (SessionRecorder Recorder, long Id) Record(VoltDatabase db, int seconds)
    {
        var recorder = new SessionRecorder(db);
        long id = recorder.Start(new SessionInfo { Name = "cut", StartedUtc = Start, PeriodMs = 1000 }, Devices, Metrics);
        Add(recorder, 0, seconds);
        return (recorder, id);
    }

    private static void Add(SessionRecorder recorder, int from, int count)
    {
        for (int i = from; i < from + count; i++)
        {
            recorder.OnFrame(FrameAt(i));
            for (int k = 0; k < 4; k++) recorder.OnPresentFrame(5000 + i * 1000 + k * 10, 10 + k, double.NaN, 20, 3);
            recorder.OnActivity(new ActivitySample(5000 + i * 1000, 1000, 40, 90, 3, 1L << 33, 5, "другая.exe", 4));
        }
    }

    /// <summary>The files as they are at this moment, like a drive after a power cut.</summary>
    private static void Copy(string from, string to, Func<string, bool>? only = null)
    {
        foreach (string file in Directory.GetFiles(from).Where(f => only is null || only(f)))
        {
            using var a = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var b = File.Create(Path.Combine(to, Path.GetFileName(file)));
            a.CopyTo(b);
        }
    }
    private static bool IsLog(string f) => f.EndsWith(".log", StringComparison.Ordinal);
    private static void WaitForLog(SessionRecorder r, int frames) => Assert.True(SpinWait.SpinUntil(() => r.SecuredFrames >= frames, TimeSpan.FromMinutes(1)));

    [Fact]
    public void Everything_secured_comes_back_after_a_cut()
    {
        using var live = new TempDir();
        using var cut = new TempDir();
        using var db = VoltDatabase.Open(live.Path);
        var (recorder, id) = Record(db, 25);
        WaitForLog(recorder, 25);
        Copy(live.Path, cut.Path);
        recorder.Stop();
        Assert.DoesNotContain(Directory.GetFiles(live.Path), IsLog);

        using var after = VoltDatabase.Open(cut.Path);
        Assert.Equal(1, after.RecoverInterrupted());
        Assert.DoesNotContain(Directory.GetFiles(cut.Path), IsLog);
        SessionData expected = db.LoadSession(id)!, got = after.LoadSession(id)!;
        Assert.Equal(SessionStatus.Interrupted, got.Info.Status);
        Assert.Equal(24_000, got.Info.DurationMs);
        Assert.Equal(expected.FrameUtcMs, got.FrameUtcMs);
        Assert.Equal(expected.FrameOffsetsMs, got.FrameOffsetsMs);
        for (int m = 0; m < 2; m++) { Assert.Equal(expected.Series[m].V, got.Series[m].V); Assert.Equal(expected.Series[m].S, got.Series[m].S); }
        Assert.Equal(db.LoadPresentFrames(id), after.LoadPresentFrames(id));
        Assert.Equal(100, after.LoadPresentFrames(id).Count);
        Assert.Equal(db.LoadActivity(id), after.LoadActivity(id));
    }

    [Fact]
    public void A_cut_right_after_storing_brings_nothing_twice()
    {
        using var live = new TempDir();
        using var cut = new TempDir();
        using var db = VoltDatabase.Open(live.Path);
        var (recorder, id) = Record(db, 12);
        WaitForLog(recorder, 12);
        Copy(live.Path, cut.Path, IsLog); // the log from before, the database from after
        recorder.FlushNow();
        Copy(live.Path, cut.Path, f => !IsLog(f));
        recorder.Stop();
        using var after = VoltDatabase.Open(cut.Path);
        after.RecoverInterrupted();
        Assert.Equal(12, after.LoadSession(id)!.FrameOffsetsMs.Length);
        Assert.Equal(48, after.LoadPresentFrames(id).Count);
        Assert.Equal(12, after.LoadActivity(id).Count);
    }

    [Fact]
    public void Leftovers_of_an_earlier_round_are_not_taken_for_new_data()
    {
        using var live = new TempDir();
        using var cut = new TempDir();
        using var db = VoltDatabase.Open(live.Path);
        var (recorder, id) = Record(db, 30);
        recorder.FlushNow();
        Add(recorder, 30, 2); // shorter than what the file still holds behind it
        WaitForLog(recorder, 32);
        Copy(live.Path, cut.Path);
        recorder.Stop();
        using var after = VoltDatabase.Open(cut.Path);
        after.RecoverInterrupted();
        Assert.Equal(Enumerable.Range(0, 32).Select(i => i * 1000L), after.LoadSession(id)!.FrameOffsetsMs);
    }

    [Fact]
    public void A_damaged_log_gives_what_came_before_the_damage()
    {
        using var live = new TempDir();
        using var db = VoltDatabase.Open(live.Path);
        var (recorder, id) = Record(db, 5);
        WaitForLog(recorder, 5);
        Add(recorder, 5, 5);
        WaitForLog(recorder, 10);
        using var image = new TempDir();
        Copy(live.Path, image.Path);
        recorder.Stop();
        string log = Directory.GetFiles(image.Path).Single(IsLog);
        byte[] whole = File.ReadAllBytes(log);
        int used = Array.FindLastIndex(whole, b => b != 0) + 1;
        for (int k = 0; k < 40; k++)
        {
            using var cut = new TempDir();
            Copy(image.Path, cut.Path);
            var broken = whole.ToArray();
            int at = used * k / 40;
            if (k % 2 == 0) broken[at] ^= 0x40; else broken = broken[..at];
            File.WriteAllBytes(Path.Combine(cut.Path, Path.GetFileName(log)), broken);
            using var after = VoltDatabase.Open(cut.Path);
            Assert.Equal(1, after.RecoverInterrupted());
            var offsets = after.LoadSession(id)!.FrameOffsetsMs;
            Assert.Equal(Enumerable.Range(0, offsets.Length).Select(i => i * 1000L), offsets);
        }
    }

    [Fact]
    public void A_recording_of_another_running_volt_is_left_alone()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        var (recorder, id) = Record(db, 3);
        WaitForLog(recorder, 3);
        using (var second = VoltDatabase.Open(dir.Path)) Assert.Equal(0, second.RecoverInterrupted());
        Assert.Equal(SessionStatus.Completed, recorder.Stop());
        Assert.Equal(3, db.LoadSession(id)!.FrameOffsetsMs.Length);
    }

    [Fact]
    public void Reading_a_running_recording_includes_the_newest_seconds()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        var (recorder, id) = Record(db, 7);
        Assert.Equal(7, db.LoadSession(id)!.FrameOffsetsMs.Length);
        Add(recorder, 7, 2);
        Assert.Equal(36, db.LoadPresentFrames(id).Count);
        recorder.Stop();
    }

    /// <summary>The minutes before a crash are looked at before ordinary recordings are closed; they must be complete by then.</summary>
    [Fact]
    public void The_background_recording_is_complete_when_it_is_looked_at()
    {
        using var live = new TempDir();
        using var cut = new TempDir();
        using var db = VoltDatabase.Open(live.Path);
        using var recorder = new SessionRecorder(db);
        long id = recorder.Start(new SessionInfo { Name = "Background", StartedUtc = Start, PeriodMs = 1000 }, Devices, Metrics, VoltDatabase.KindBackground);
        Add(recorder, 0, 15);
        WaitForLog(recorder, 15);
        Assert.Empty(db.BackgroundSessions()); // its own recording is still running
        Copy(live.Path, cut.Path);
        recorder.Stop();
        using var after = VoltDatabase.Open(cut.Path);
        Assert.Equal((id, SessionStatus.Recording), Assert.Single(after.BackgroundSessions()));
        Assert.Equal(15, after.LoadSession(id)!.FrameOffsetsMs.Length);
    }

    /// <summary>The PC goes down, starts, and goes down again while the first recording is being taken over.</summary>
    [Fact]
    public void A_second_cut_during_the_recovery_costs_nothing()
    {
        using var live = new TempDir();
        using var first = new TempDir();
        using var db = VoltDatabase.Open(live.Path);
        var (recorder, id) = Record(db, 20);
        WaitForLog(recorder, 20);
        Copy(live.Path, first.Path);
        recorder.Stop();
        using var second = new TempDir();
        using (var again = VoltDatabase.Open(first.Path))
        {
            Copy(first.Path, second.Path, IsLog);
            again.RecoverInterrupted();
            Copy(first.Path, second.Path, f => !IsLog(f)); // taken over already, but the log is still there
        }
        using var after = VoltDatabase.Open(second.Path);
        after.RecoverInterrupted();
        Assert.Equal(20, after.LoadSession(id)!.FrameOffsetsMs.Length);
        Assert.Equal(80, after.LoadPresentFrames(id).Count);
        Assert.DoesNotContain(Directory.GetFiles(second.Path), IsLog);
    }

    [Fact]
    public void A_damaged_database_takes_its_last_minute_along()
    {
        using var live = new TempDir();
        using var cut = new TempDir();
        using var db = VoltDatabase.Open(live.Path);
        var (recorder, id) = Record(db, 5);
        WaitForLog(recorder, 5);
        Copy(live.Path, cut.Path);
        recorder.Stop();
        byte[] log = File.ReadAllBytes(CrashLog.PathFor(cut.Path, id));
        foreach (string f in Directory.GetFiles(cut.Path, "volt.db*")) File.WriteAllBytes(f, new byte[8192]); // zeros, as after a power cut
        using var fresh = VoltDatabase.OpenOrRecover(cut.Path, out string? moved);
        fresh.RecoverInterrupted();
        Assert.NotNull(moved);
        Assert.Equal(log, File.ReadAllBytes($"{moved}.recording-{id}.log"));
        Assert.Empty(fresh.ListSessions());
    }
}
