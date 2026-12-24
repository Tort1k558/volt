using Volt.Core.Analysis;
using Microsoft.Data.Sqlite;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Core.Testing;
using Volt.Storage;
using Volt.Storage.Export;
using static Volt.Tests.TestData;

namespace Volt.Tests;

/// <summary>A throw-away directory for one test.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "volt-tests-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a leftover temp directory is harmless */ }
    }
}

public class DatabaseTests
{
    [Fact]
    public void Session_round_trips_with_statuses_events_and_snapshot()
    {
        using var dir = new TempDir();
        var original = DemoData.Create(hot: true, durationSeconds: 180);
        original.Info.Note = "side panel removed";
        long id;
        using (var db = VoltDatabase.Open(dir.Path))
            id = db.ImportSession(original);

        // Reopen: nothing may depend on in-memory state.
        using var reopened = VoltDatabase.Open(dir.Path);
        var loaded = reopened.LoadSession(id)!;

        Assert.Equal(original.Info.Name, loaded.Info.Name);
        Assert.Equal("side panel removed", loaded.Info.Note);
        Assert.Equal(original.Info.StartedUtc, loaded.Info.StartedUtc);
        Assert.Equal(SessionStatus.Completed, loaded.Info.Status);
        Assert.Equal(original.FrameOffsetsMs, loaded.FrameOffsetsMs);
        Assert.Equal(original.FrameUtcMs, loaded.FrameUtcMs);
        Assert.Equal(original.Devices, loaded.Devices);
        Assert.Equal(original.Series.Count, loaded.Series.Count);
        for (int i = 0; i < original.Series.Count; i++)
        {
            Assert.Equal(original.Series[i].Metric, loaded.Series[i].Metric);
            Assert.Equal(original.Series[i].T, loaded.Series[i].T);
            Assert.Equal(original.Series[i].V, loaded.Series[i].V);
            Assert.Equal(original.Series[i].S, loaded.Series[i].S);
        }
        Assert.Equal(original.Events.Select(e => (e.RuleId, e.StartMs, e.EndMs, e.Severity)), loaded.Events.Select(e => (e.RuleId, e.StartMs, e.EndMs, e.Severity)));
        Assert.Equal(original.Events[0].Facts, loaded.Events[0].Facts);
        Assert.Equal(original.Checks.Select(c => (c.RuleId, c.State)), loaded.Checks.Select(c => (c.RuleId, c.State)));
        Assert.Equal("Demo CPU 8-Core", loaded.Info.Snapshot!.Cpu.Name);
        Assert.Equal(original.Events.Count, reopened.ListSessions().Single().EventCount);
    }

    [Fact]
    public void Reading_without_value_is_stored_as_null_never_as_zero()
    {
        using var dir = new TempDir();
        var data = Session([Temp()], Regular(4), [Values(50, null, 52, null)], missingStatus: SampleStatus.AccessDenied);
        using var db = VoltDatabase.Open(dir.Path);
        long id = db.ImportSession(data);
        var series = db.LoadSession(id)!.Series.Single();

        Assert.Equal([SampleStatus.Ok, SampleStatus.AccessDenied, SampleStatus.Ok, SampleStatus.AccessDenied], series.S);
        Assert.True(double.IsNaN(series.V[1]) && double.IsNaN(series.V[3]));

        using var raw = new SqliteConnection($"Data Source={db.FilePath};Pooling=False");
        raw.Open();
        using var cmd = raw.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM readings WHERE value IS NULL AND status=2";
        Assert.Equal(2L, cmd.ExecuteScalar());
    }

    [Fact]
    public void Migrations_apply_once_and_reopen_is_idempotent()
    {
        using var dir = new TempDir();
        using (var db = VoltDatabase.Open(dir.Path))
            Assert.Equal(VoltDatabase.LatestSchemaVersion, db.SchemaVersion());
        using (var db = VoltDatabase.Open(dir.Path))
        {
            Assert.Equal(VoltDatabase.LatestSchemaVersion, db.SchemaVersion());
            Assert.Empty(db.ListSessions());
        }
    }

    [Fact]
    public void Database_from_a_newer_build_is_refused_instead_of_being_damaged()
    {
        using var dir = new TempDir();
        using (var db = VoltDatabase.Open(dir.Path)) { }
        using (var raw = new SqliteConnection($"Data Source={Path.Combine(dir.Path, VoltDatabase.FileName)};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = "INSERT INTO schema_migrations(version, applied_utc) VALUES(9999, 'x'); PRAGMA user_version=9999;";
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<InvalidOperationException>(() => VoltDatabase.Open(dir.Path));
    }

    [Fact]
    public void What_the_analysis_returns_is_what_it_has_stored()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long id = db.ImportSession(DemoData.Create(hot: true, durationSeconds: 120));
        for (int round = 0; round < 2; round++) // the second one replaces the first
        {
            var said = SessionAnalyzer.Analyze(db, id, _ => [new SessionEvent { Kind = EventKind.System, RuleId = "winlog.resume", StartMs = 1, EndMs = 1 }])!;
            var stored = db.LoadSession(id)!;
            static IEnumerable<string> Texts(SessionData d) => d.Events.Select(e => $"{e.Kind} {e.RuleId} {e.StartMs} {e.EndMs} {string.Join(",", e.Facts.OrderBy(f => f.Key))}").Order();
            Assert.Equal(Texts(stored), Texts(said));
            Assert.Equal(stored.Info.EventCount, said.Info.EventCount);
            Assert.Equal(stored.Checks.Select(c => (c.RuleId, c.State)), said.Checks.Select(c => (c.RuleId, c.State)));
        }
    }

    [Fact]
    public void Frames_read_for_the_calculation_are_the_same_frames()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long id = db.ImportSession(DemoData.Create(hot: false, durationSeconds: 60));
        var random = new Random(2);
        double at = 0;
        db.AppendPresentFrames(id, Enumerable.Range(0, 3000).Select(i => { double ms = 8 + random.NextDouble() * 4 + (i % 700 == 699 ? 90 : 0); at += ms; return new VoltDatabase.PresentRow(at, ms, i % 50 == 0 ? double.NaN : ms / 2, ms * 2, i % 70 == 0 ? double.NaN : ms / 3); }).ToList());
        var rows = db.LoadPresentFrames(id);
        var timings = db.LoadFrameTimings(id);
        Assert.Equal(rows.Select(r => (r.OffsetMs, r.FrameMs, r.CpuMs, r.GpuMs)), timings.Select(t => (t.OffsetMs, t.FrameMs, t.CpuMs, t.GpuMs)));
        var opened = Volt.Desktop.ViewModels.SessionsViewModel.Open(db, id);
        Assert.Equal(FrameStats.Compute(rows.Select(r => r.FrameMs).ToList()), opened.Stats);
        Assert.Equal(4, opened.Stutters.Stutters.Count);
        Assert.Equal(rows.Select(r => (long)r.OffsetMs), opened.FrameAt);
        Assert.NotNull(opened.Limits);
        // A recording without frames has no answer about them.
        Assert.Null(Volt.Desktop.ViewModels.SessionsViewModel.Open(db, db.ImportSession(DemoData.Create(hot: false, durationSeconds: 60))).Limits);
    }

    private static long Raw(string directory, string sql)
    {
        using var raw = new SqliteConnection($"Data Source={Path.Combine(directory, VoltDatabase.FileName)};Pooling=False");
        raw.Open();
        using var cmd = raw.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    [Fact]
    public void A_newer_database_that_says_it_can_be_read_is_opened()
    {
        using var dir = new TempDir();
        long id;
        using (var db = VoltDatabase.Open(dir.Path)) id = db.ImportSession(DemoData.Create(hot: true, durationSeconds: 60));
        Raw(dir.Path, "INSERT INTO schema_migrations(version, applied_utc) VALUES(9999, 'x'); CREATE TABLE of_the_future(x);");
        using (var db = VoltDatabase.Open(dir.Path)) Assert.NotNull(db.LoadSession(id));
        // One that says it cannot stays closed.
        Raw(dir.Path, "PRAGMA user_version=9999;");
        Assert.Throws<InvalidOperationException>(() => VoltDatabase.Open(dir.Path));
    }

    [Fact]
    public void Going_back_to_an_older_build_and_forward_again_keeps_everything()
    {
        using var dir = new TempDir();
        long id;
        using (var db = VoltDatabase.Open(dir.Path)) id = db.ImportSession(DemoData.Create(hot: true, durationSeconds: 60));
        Raw(dir.Path, $"INSERT INTO gpu_users VALUES({id}, 'x.exe', 5, 100);");
        VoltDatabase.PrepareForOlderBuild(dir.Path);
        Assert.Equal(VoltDatabase.OldestReader, Raw(dir.Path, "SELECT MAX(version) FROM schema_migrations;"));
        using (var db = VoltDatabase.Open(dir.Path))
        {
            Assert.Equal(VoltDatabase.LatestSchemaVersion, db.SchemaVersion());
            Assert.NotNull(db.LoadSession(id));
        }
        Assert.Equal(1, Raw(dir.Path, "SELECT COUNT(*) FROM gpu_users;"));
    }

    [Theory]
    [InlineData("0.76.0-alpha.1+abc", true)]
    [InlineData("0.91.0-alpha.1", true)]
    [InlineData("0.92.0-alpha.1", false)]
    [InlineData("0.106.0-alpha.1", false)]
    [InlineData(null, false)]
    public void Only_builds_that_would_refuse_the_database_get_it_prepared(string? version, bool prepare) =>
        Assert.Equal(prepare, Volt.Desktop.ViewModels.UpdateViewModel.NeedsOlderDatabase(version));

    [Fact]
    public void Deleting_one_session_leaves_the_others_intact()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long a = db.ImportSession(DemoData.Create(hot: true, durationSeconds: 60));
        long b = db.ImportSession(DemoData.Create(hot: false, durationSeconds: 60));
        var before = db.LoadSession(b)!;

        db.DeleteSession(a);

        Assert.Null(db.LoadSession(a));
        Assert.Equal(b, db.ListSessions().Single().Id);
        var after = db.LoadSession(b)!;
        Assert.Equal(before.FrameOffsetsMs, after.FrameOffsetsMs);
        Assert.Equal(before.Series[1].V, after.Series[1].V);
        Assert.NotNull(after.Info.Snapshot);
    }

    [Fact]
    public void Name_and_note_can_be_edited()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long id = db.ImportSession(DemoData.Create(hot: false, durationSeconds: 30));
        db.UpdateMeta(id, "After repaste", "ambient 24 °C; O'Brien \"quoted\"");
        var info = db.ListSessions().Single();
        Assert.Equal("After repaste", info.Name);
        Assert.Equal("ambient 24 °C; O'Brien \"quoted\"", info.Note);
    }
}

public class RecorderTests
{
    private static readonly List<DeviceInfo> Devices = [Cpu];
    private static readonly List<MetricInfo> Metrics = [Load(), Temp()];

    private static Frame FrameAt(int second, double load = 50, double? temp = 60) => new()
    {
        Utc = Start.AddSeconds(second),
        OffsetMs = 500_000 + second * 1000L,   // the sampler has been running for a while before recording starts
        Readings =
        [
            new Reading(0, load, SampleStatus.Ok),
            temp is null ? new Reading(1, double.NaN, SampleStatus.AccessDenied) : new Reading(1, temp.Value, SampleStatus.Ok),
        ],
    };

    private static SessionInfo NewInfo(string name) => new() { Name = name, StartedUtc = Start, PeriodMs = 1000, AppVersion = "test" };

    [Fact]
    public void Records_frames_and_finishes_with_offsets_starting_at_zero()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        using var recorder = new SessionRecorder(db);
        long id = recorder.Start(NewInfo("run"), Devices, Metrics);
        for (int i = 0; i < 10; i++) recorder.OnFrame(FrameAt(i, temp: i == 4 ? null : 60 + i));
        recorder.AddMarker("stutter here");
        Assert.Equal(SessionStatus.Completed, recorder.Stop());

        var data = db.LoadSession(id)!;
        Assert.Equal(SessionStatus.Completed, data.Info.Status);
        Assert.Equal(9000, data.Info.DurationMs);
        Assert.Equal(Regular(10), data.FrameOffsetsMs);
        Assert.Equal(10, data.Series[0].Count);
        Assert.Equal(SampleStatus.AccessDenied, data.Series[1].S[4]);
        Assert.True(double.IsNaN(data.Series[1].V[4]));
        var marker = Assert.Single(data.Events);
        Assert.Equal(EventKind.Marker, marker.Kind);
        Assert.Equal("stutter here", marker.Facts["label"]);
        Assert.Equal(9000, marker.StartMs);
    }

    [Fact]
    public void Crash_keeps_written_batches_and_marks_the_session_interrupted()
    {
        using var dir = new TempDir();
        // The first connection is never finished or closed cleanly: for the store this is a process that died.
        using var dead = VoltDatabase.Open(dir.Path);
        long id = dead.CreateSession(new SessionInfo { Name = "crashed", StartedUtc = Start, PeriodMs = 1000, Status = SessionStatus.Recording }, Devices, Metrics);
        dead.AppendFrames(id, 0, Enumerable.Range(0, 5).Select(i => FrameAt(i)).ToList(), 500_000);
        dead.AppendFrames(id, 5, Enumerable.Range(5, 5).Select(i => FrameAt(i)).ToList(), 500_000);

        using var reopened = VoltDatabase.Open(dir.Path);
        Assert.Equal(SessionStatus.Recording, reopened.ListSessions().Single().Status);
        Assert.Equal(1, reopened.RecoverInterrupted());
        var data = reopened.LoadSession(id)!;
        Assert.Equal(SessionStatus.Interrupted, data.Info.Status);
        Assert.Equal(10, data.FrameOffsetsMs.Length);
        Assert.Equal(9000, data.Info.DurationMs);
        Assert.Equal(0, reopened.RecoverInterrupted());
    }

    [Fact]
    public void Full_disk_stops_recording_with_a_notice_and_keeps_earlier_sessions()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        long earlier = db.ImportSession(DemoData.Create(hot: false, durationSeconds: 30));

        long free = 10L * 1024 * 1024 * 1024;
        using var recorder = new SessionRecorder(db, () => free);
        SessionStatus? notified = null;
        using var signal = new ManualResetEventSlim();
        recorder.AutoStopped += status => { notified = status; signal.Set(); };

        long id = recorder.Start(NewInfo("fills the disk"), Devices, Metrics);
        recorder.OnFrame(FrameAt(0));
        free = 1024;   // the disk fills up while recording
        recorder.OnFrame(FrameAt(1));
        Assert.True(signal.Wait(TimeSpan.FromSeconds(15)), "the recorder did not stop by itself");

        Assert.Equal(SessionStatus.StoppedLowDisk, notified);
        Assert.False(recorder.IsRecording);
        Assert.Equal(SessionStatus.StoppedLowDisk, recorder.Stop());
        Assert.Equal(SessionStatus.StoppedLowDisk, db.LoadSession(id)!.Info.Status);
        var kept = db.LoadSession(earlier)!;
        Assert.Equal(31, kept.FrameOffsetsMs.Length);
        Assert.Equal(2, db.ListSessions().Count);
    }

    [Fact]
    public void Recording_does_not_start_without_free_space()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        using var recorder = new SessionRecorder(db, () => 1024);
        Assert.Throws<IOException>(() => recorder.Start(NewInfo("x"), Devices, Metrics));
        Assert.Empty(db.ListSessions());
    }

    [Fact]
    public void Analysis_saves_rule_results_and_keeps_markers()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        var hot = DemoData.Create(hot: true, durationSeconds: 300);
        var withoutAnalysis = new SessionData
        {
            Info = hot.Info, Devices = hot.Devices, Series = hot.Series, FrameOffsetsMs = hot.FrameOffsetsMs, FrameUtcMs = hot.FrameUtcMs,
            Events = [new SessionEvent { Kind = EventKind.Marker, RuleId = "marker", StartMs = 5000, EndMs = 5000 }],
        };
        long id = db.ImportSession(withoutAnalysis);

        var analyzed = SessionAnalyzer.Analyze(db, id, _ => [new SessionEvent { Kind = EventKind.System, RuleId = "winlog.resume", StartMs = 1, EndMs = 1 }])!;
        Assert.Contains(analyzed.Events, e => e.Kind == EventKind.Marker);
        Assert.Contains(analyzed.Events, e => e.Kind == EventKind.System);
        Assert.Contains(analyzed.Events, e => e.RuleId == "thermal-throttle");
        Assert.Equal(Volt.Core.Diagnostics.RuleEngine.DefaultRules.Count, analyzed.Checks.Count);

        // Running it again must not duplicate anything.
        var again = SessionAnalyzer.Analyze(db, id)!;
        Assert.Equal(analyzed.Events.Count(e => e.Kind == EventKind.Rule), again.Events.Count(e => e.Kind == EventKind.Rule));
        Assert.Single(again.Events, e => e.Kind == EventKind.Marker);
    }
}

public class ExportTests
{
    private static SessionData Sample()
    {
        var data = DemoData.Create(hot: true, durationSeconds: 240);
        data.Info.Note = "my private note";
        return data;
    }

    [Fact]
    public void Json_has_schema_version_and_round_trips()
    {
        var data = Sample();
        string json = JsonExporter.Export(data, new ExportOptions { AppVersion = "0.1.0", IncludeNote = true });
        Assert.Contains("\"schemaVersion\":1", json);
        Assert.Contains("\"format\":\"volt-session\"", json);

        var back = JsonExporter.Import(json);
        Assert.Equal(data.Info.Name, back.Info.Name);
        Assert.Equal(data.Info.Note, back.Info.Note);
        Assert.Equal(data.FrameOffsetsMs, back.FrameOffsetsMs);
        Assert.Equal(data.Devices, back.Devices);
        for (int i = 0; i < data.Series.Count; i++)
        {
            Assert.Equal(data.Series[i].Metric, back.Series[i].Metric);
            Assert.Equal(data.Series[i].T, back.Series[i].T);
            Assert.Equal(data.Series[i].V, back.Series[i].V);
            Assert.Equal(data.Series[i].S, back.Series[i].S);
        }
        Assert.Equal(data.Events.Count, back.Events.Count);
        Assert.Equal(data.Info.Snapshot!.Gpus[0].DriverVersion, back.Info.Snapshot!.Gpus[0].DriverVersion);
    }

    [Fact]
    public void Missing_values_are_null_in_json_not_zero()
    {
        var data = Session([Temp()], Regular(3), [Values(50, null, 52)], missingStatus: SampleStatus.AccessDenied);
        string json = JsonExporter.Export(data, new ExportOptions());
        Assert.Contains("\"v\":[50,null,52]", json);
        Assert.Contains("\"s\":[0,2,0]", json);
    }

    [Fact]
    public void Notes_and_marker_labels_are_excluded_by_default()
    {
        var data = Sample();
        data.Events.Add(new SessionEvent { Kind = EventKind.Marker, RuleId = "marker", StartMs = 1000, EndMs = 1000, Facts = { ["label"] = "secret label" } });
        var loc = new Localizer("en");

        string json = JsonExporter.Export(data, new ExportOptions());
        string html = HtmlReport.Build(data, loc, new ExportOptions());
        Assert.DoesNotContain("my private note", json);
        Assert.DoesNotContain("secret label", json);
        Assert.DoesNotContain("my private note", html);
        Assert.DoesNotContain("secret label", html);

        var with = new ExportOptions { IncludeNote = true };
        Assert.Contains("my private note", JsonExporter.Export(data, with));
        Assert.Contains("my private note", HtmlReport.Build(data, loc, with));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void Html_is_self_contained_without_scripts_or_external_resources(string lang)
    {
        string html = HtmlReport.Build(Sample(), new Localizer(lang), new ExportOptions { AppVersion = "0.1.0" });
        string lower = html.ToLowerInvariant();
        foreach (string forbidden in new[] { "<script", "http:", "https:", "//", "src=", "href=", "@import", "url(http", "<link", "<iframe", "<img", "javascript:", " onload=", " onclick=" })
            Assert.DoesNotContain(forbidden, lower);
        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("<svg", html);
        Assert.Contains("<path class=\"series\"", html);
        Assert.Contains("class=\"band\"", html);
    }

    [Fact]
    public void Html_escapes_text_that_comes_from_data()
    {
        var data = Sample();
        data.Info.Name = "<script>alert(1)</script> & \"quotes\"";
        data.Info.Note = "<img src=x onerror=alert(2)>";
        var devices = data.Devices.Select(d => d.Key == "cpu" ? d with { Name = "CPU <b>bold</b>" } : d).ToList();
        var hostile = new SessionData
        {
            Info = data.Info, Devices = devices, Series = data.Series, FrameOffsetsMs = data.FrameOffsetsMs, FrameUtcMs = data.FrameUtcMs,
            Events = data.Events, Checks = data.Checks,
        };
        string html = HtmlReport.Build(hostile, new Localizer("en"), new ExportOptions { IncludeNote = true });

        Assert.DoesNotContain("<script>alert", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<b>bold", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt; &amp; &quot;quotes&quot;", html);
        Assert.Contains("CPU &lt;b&gt;bold&lt;/b&gt;", html);

        string json = JsonExporter.Export(hostile, new ExportOptions { IncludeNote = true });
        Assert.DoesNotContain("<script>", json);
        Assert.Equal(hostile.Info.Name, JsonExporter.Import(json).Info.Name);
    }

    [Fact]
    public void Exports_carry_no_machine_or_account_identifiers()
    {
        // The model has no field for them; this guards against one being added to exports by accident.
        var data = Sample();
        string json = JsonExporter.Export(data, new ExportOptions { IncludeNote = true });
        string html = HtmlReport.Build(data, new Localizer("en"), new ExportOptions { IncludeNote = true });
        foreach (string text in new[] { json, html })
        {
            if (Environment.MachineName.Length >= 6) Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
            if (Environment.UserName.Length >= 4) Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
        }
        foreach (string key in new[] { "serial", "macAddress", "ipAddress", "computerName", "userName", "productKey", "commandLine" })
            Assert.DoesNotContain(key, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Report_states_conditions_limits_coverage_events_and_aggregates()
    {
        var loc = new Localizer("en");
        string html = HtmlReport.Build(Sample(), loc, new ExportOptions());
        foreach (string key in new[] { "report.conditions", "report.limits", "report.coverage", "report.events", "report.aggregates", "report.checks" })
            Assert.Contains(System.Net.WebUtility.HtmlEncode(loc[key]), html);
        Assert.Contains("Balanced", html);
        Assert.Contains("1.2.3.4", html);

        string calm = HtmlReport.Build(DemoData.Create(hot: false, durationSeconds: 120), loc, new ExportOptions());
        Assert.Contains(loc["report.noevents"], calm);
    }

    [Fact]
    public void Unknown_schema_or_foreign_file_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => JsonExporter.Import("{\"format\":\"volt-session\",\"schemaVersion\":99}"));
        Assert.Throws<InvalidDataException>(() => JsonExporter.Import("{\"format\":\"something-else\",\"schemaVersion\":1}"));
    }

    [Fact]
    public void Imported_trace_can_be_stored_and_replayed()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        var data = Sample();
        var imported = JsonExporter.Import(JsonExporter.Export(data, new ExportOptions()));
        long id = db.ImportSession(imported);
        var stored = db.LoadSession(id)!;
        Assert.Equal(data.FrameOffsetsMs, stored.FrameOffsetsMs);
        Assert.Equal(data.Series[1].V, stored.Series[1].V);

        using var source = new TraceSource(stored, loop: false);
        Assert.Equal(data.Series.Count, source.Metrics.Count);
        Assert.Equal(data.FrameOffsetsMs.Length, source.FrameCount);
    }
}
