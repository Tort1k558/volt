using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Storage;

namespace Volt.Tests;

public class GameShiftTests
{
    private static readonly DateTime Start = new(2026, 11, 1, 18, 0, 0, DateTimeKind.Utc);
    private static GameRunPoint Run(int day, double fps, double low = 0, double seconds = 900) => new(day + 1, Start.AddDays(day), seconds, fps, low > 0 ? low : fps * 0.7);
    private static List<GameRunPoint> Runs(params double[] fps) => fps.Select((f, i) => Run(i, f)).ToList();

    [Fact]
    public void A_lasting_drop_is_found_with_its_date()
    {
        var s = GameShifts.Find(Runs(142, 150, 138, 145, 148, 110, 115, 108))!;
        Assert.True(s.Worse);
        Assert.Equal(("avg", 145d, 110d, Start.AddDays(5)), (s.Measure, s.Before, s.After, s.SinceUtc));
        Assert.Equal((5, 3), (s.RunsBefore.Count, s.RunsAfter.Count));
    }

    [Fact]
    public void An_improvement_is_found_as_well() => Assert.False(GameShifts.Find(Runs(100, 104, 98, 101, 140, 146, 138))!.Worse);

    [Fact]
    public void A_single_bad_run_or_two_are_not_enough()
    {
        Assert.Null(GameShifts.Find(Runs(142, 150, 138, 145, 148, 100)));
        Assert.Null(GameShifts.Find(Runs(142, 150, 138, 145, 148, 100, 98)));
        Assert.Null(GameShifts.Find(Runs(142, 150, 138, 100, 145, 148, 141, 147))); // one in between
    }

    [Fact]
    public void Short_runs_do_not_count() => Assert.Null(GameShifts.Find([.. Runs(142, 150, 138, 145), Run(5, 90, seconds: 60), Run(6, 92, seconds: 100), Run(7, 91, seconds: 30)]));

    [Fact]
    public void Stutters_alone_show_in_the_slowest_frames()
    {
        var runs = Enumerable.Range(0, 6).Select(i => Run(i, 140 + i, 100 + i)).Concat(Enumerable.Range(6, 4).Select(i => Run(i, 138 + i % 2, 52 + i % 3)));
        Assert.Equal("low1", GameShifts.Find(runs)!.Measure);
    }

    /// <summary>The promise behind the threshold: an unchanged game seldom raises an alarm, also over many runs.</summary>
    [Theory]
    [InlineData(0.05)]
    [InlineData(0.10)]
    [InlineData(0.20)]
    public void An_unchanged_game_seldom_raises_an_alarm(double scatter)
    {
        var random = new Random(7);
        double Normal() => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
        int alarms = 0;
        const int games = 400;
        for (int g = 0; g < games; g++)
        {
            var runs = Enumerable.Range(0, 20).Select(i => { double fps = 100 * Math.Exp(scatter * Normal()); return Run(i, fps, fps * 0.7 * Math.Exp(scatter * Normal())); }).ToList();
            if (Enumerable.Range(7, 14).Any(n => GameShifts.Find(runs.Take(n)) is not null)) alarms++;
        }
        Assert.True(alarms <= games * 0.08, $"{alarms} of {games}");
    }

    private static Dictionary<MetricRole, double> M(double load, double clock, double cpu = 4200, double commit = 60) =>
        new() { [MetricRole.GpuLoad] = load, [MetricRole.GpuFrequency] = clock, [MetricRole.CpuFrequency] = cpu, [MetricRole.CommitPercent] = commit };

    [Fact]
    public void The_measurements_tell_where_to_look()
    {
        Assert.Equal("gpuclock", GameShifts.Points(M(97, 2500), M(98, 1900)));
        Assert.Equal("cpuclock", GameShifts.Points(M(97, 2500), M(70, 2450, cpu: 3000)));
        Assert.Equal("gpuwaits", GameShifts.Points(M(97, 2500), M(60, 2480)));
        Assert.Equal("picture", GameShifts.Points(M(97, 2500), M(98, 2490)));
        Assert.Equal("memory", GameShifts.Points(M(97, 2500), M(60, 2500, commit: 98)));
        Assert.Equal("unknown", GameShifts.Points(new Dictionary<MetricRole, double>(), new Dictionary<MetricRole, double>()));
        Assert.Equal([MetricRole.GpuLoad, MetricRole.GpuFrequency], GameShifts.Differences(M(97, 2500), M(60, 1900)).Select(d => d.Role));
    }

    [Fact]
    public void What_changed_on_the_pc_is_listed_with_the_likely_things_first()
    {
        ConfigSnapshot Pc(string driver, int mts, int hz) => new()
        {
            Gpus = [new() { Name = "Card", DriverVersion = driver, DriverDate = "2026" }], RamModules = [new() { Slot = "A1", ConfiguredSpeed = mts }], Drivers = [$"Mouse|X|{driver}"],
            Conditions = new() { DisplayWidth = 2560, DisplayHeight = 1440, DisplayRefreshHz = hz, PowerPlan = "Balanced" },
        };
        Assert.Equal(["display", "gpudriver", "memory", "driver"], GameShifts.Changes(Pc("1", 3200, 144), Pc("2", 2133, 60)).Select(c => c.Category));
        Assert.Empty(GameShifts.Changes(Pc("1", 3200, 144), Pc("1", 3200, 144)));
        Assert.Empty(GameShifts.Changes(null, Pc("1", 3200, 144)));
    }

    [Fact]
    public void Averages_of_a_recording_are_read_without_loading_it()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        using var recorder = new SessionRecorder(db);
        long id = recorder.Start(new SessionInfo { Name = "x", StartedUtc = Start, PeriodMs = 1000 }, [new("g", DeviceKind.Other, "G"), new("h", DeviceKind.Other, "H")],
            [new("a", "g", "A", MetricKind.Other, "", "T", MetricRole.GpuLoad), new("b", "h", "B", MetricKind.Other, "", "T", MetricRole.GpuLoad), new("c", "g", "C", MetricKind.Other, "", "T")]);
        for (int i = 0; i < 4; i++)
            recorder.OnFrame(new Frame { Utc = Start.AddSeconds(i), OffsetMs = i * 1000, Readings = [new(0, 90 + i * 2, SampleStatus.Ok), new(1, i == 0 ? double.NaN : 5, i == 0 ? SampleStatus.ReadError : SampleStatus.Ok), new(2, 7, SampleStatus.Ok)] });
        recorder.Stop();
        // Of two graphics cards the busier one draws the game.
        Assert.Equal(93, db.RoleAverages(id)[MetricRole.GpuLoad]);
        Assert.Single(db.RoleAverages(id));
        Assert.Null(db.SnapshotOf(id));
    }

    /// <summary>From stored frames to what the page says.</summary>
    [Fact]
    public void Eight_recordings_with_a_new_driver_in_the_middle_give_the_whole_answer()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        for (int i = 0; i < 8; i++)
        {
            bool late = i >= 5;
            double ms = (late ? 52 : 40) + i % 3;
            using var recorder = new SessionRecorder(db);
            long id = recorder.Start(new SessionInfo { Name = $"run {i}", StartedUtc = Start.AddDays(i), PeriodMs = 1000, Snapshot = new() { Gpus = [new() { Name = "Card", DriverVersion = late ? "2.0" : "1.0", DriverDate = "x" }] } },
                [new("g", DeviceKind.Other, "G")], [new("a", "g", "A", MetricKind.Other, "", "T", MetricRole.GpuLoad), new("b", "g", "B", MetricKind.Other, "", "T", MetricRole.GpuFrequency)]);
            for (int k = 0; k < 3; k++) recorder.OnFrame(new Frame { Utc = Start.AddDays(i).AddSeconds(k), OffsetMs = k * 1000, Readings = [new(0, 97, SampleStatus.Ok), new(1, late ? 1900 : 2500, SampleStatus.Ok)] });
            recorder.Stop();
            db.AppendPresentFrames(id, Enumerable.Range(0, (int)(200_000 / ms)).Select(k => new VoltDatabase.PresentRow(k * ms, ms, double.NaN, double.NaN)).ToList());
            db.SetFramesApp(id, "game");
        }
        var points = db.ListFrameSessions().Select(s => (s, Stats: db.FrameStatsCached(s.Id)!.Value)).Select(x => new GameRunPoint(x.s.Id, x.s.StartedUtc, x.Stats.DurationSeconds, x.Stats.AverageFps, x.Stats.Low1Fps));
        var shift = GameShifts.Find(points)!;
        var card = Volt.Desktop.ViewModels.GameShiftCard.Read(db, shift);
        Assert.Equal((true, Start.AddDays(5)), (shift.Worse, shift.SinceUtc));
        Assert.Contains("1.0 (x) → 2.0 (x)", Assert.Single(card.Changes));
        Assert.Equal(Volt.Desktop.Infrastructure.Loc.T("games.shift.points.gpuclock"), card.Points);
        Assert.Contains("2500 → 1900", Assert.Single(card.Differences));
    }
}
