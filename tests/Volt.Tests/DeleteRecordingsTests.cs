using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Core.Testing;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Storage;
using Volt.Windows.Frames;
using Volt.Windows.Sources;

namespace Volt.Tests;

/// <summary>Deleting cannot be undone: exactly what was shown goes, and everything else stays as it was, down to the last value.</summary>
public class DeleteRecordingsTests
{
    private static readonly DateTime Day = new(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>The real view model on a database of its own, without sensors and without a window.</summary>
    private sealed class Bench : IDisposable
    {
        private readonly TempDir _dir = new();
        private readonly AppServices _services;
        public Bench()
        {
            Database = VoltDatabase.Open(_dir.Path);
            var capture = new PresentMonCapture { Find = () => null };
            var settings = new AppSettings { DataDirectory = _dir.Path, AutoRecordIntroduced = true, AutoRecordGames = false, BackgroundRecording = false, CheckUpdates = false };
            _services = new AppServices(settings, Database, new SensorHub([]), new LhmSource(), capture, new FrameSource(capture));
            Main = new MainViewModel(_services);
        }
        public VoltDatabase Database { get; }
        public MainViewModel Main { get; }
        public SessionsViewModel List => Main.Sessions;
        public SessionRecorder Recorder => _services.Recorder;

        public long Add(string game, string name, int day, string note = "")
        {
            var data = DemoData.Create(hot: true, durationSeconds: 30, seed: day, startUtc: Day.AddDays(day));
            (data.Info.Name, data.Info.Note) = (name, note);
            data.Events.Add(MeasuredRuns.Marker(1, "Run 1", 5000, 20_000));
            data.Events.Add(new SessionEvent { Kind = EventKind.Rule, RuleId = "frame-stutter", StartMs = 9000, EndMs = 9000 });
            long id = Database.ImportSession(data);
            if (game.Length == 0) return id;
            Database.AppendPresentFrames(id, Enumerable.Range(0, 300).Select(i => new VoltDatabase.PresentRow(i * 16.0, 16, 9, 20, 5)).ToList());
            Database.AppendActivity(id, [new ActivitySample(200, 200, 40, 70, 0, 1000, 3, "other.exe", 2)]);
            Database.SetFramesApp(id, game);
            Database.FrameStatsCached(id); // counted now, so that the list has nothing left to write
            return id;
        }

        /// <summary>Every row of every table that belongs to a recording, by its number.</summary>
        public Dictionary<long, List<string>> Rows()
        {
            using var reader = Second();
            List<string> Names(string sql) { using var c = reader.CreateCommand(); c.CommandText = sql; using var r = c.ExecuteReader(); var l = new List<string>(); while (r.Read()) l.Add(r.GetString(0)); return l; }
            var rows = new Dictionary<long, List<string>>();
            foreach (string table in Names("SELECT name FROM sqlite_master WHERE type='table' ORDER BY name"))
            {
                bool own = table == "sessions";
                if (!own && !Names($"SELECT name FROM pragma_table_info('{table}')").Contains("session_id")) continue;
                using var c = reader.CreateCommand();
                c.CommandText = own ? "SELECT s.id, s.*, c.json AS snapshot FROM sessions s LEFT JOIN config_snapshots c ON c.id=s.snapshot_id" : $"SELECT session_id, * FROM {table}";
                using var r = c.ExecuteReader();
                while (r.Read())
                {
                    string text = table + ":" + string.Join("|", Enumerable.Range(1, r.FieldCount - 1).Select(i => r.IsDBNull(i) ? "" : r.GetValue(i) is byte[] b ? Convert.ToHexString(b) : Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)));
                    if (!rows.TryGetValue(r.GetInt64(0), out var list)) rows[r.GetInt64(0)] = list = [];
                    list.Add(text);
                }
            }
            foreach (var list in rows.Values) list.Sort(StringComparer.Ordinal);
            return rows;
        }

        public SqliteConnection Second()
        {
            var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database.FilePath, Pooling = false }.ToString());
            c.Open();
            return c;
        }

        public void Do(string sql) { using var c = Second(); using var q = c.CreateCommand(); q.CommandText = sql; q.ExecuteNonQuery(); }

        public void StartRecording(string name)
        {
            Recorder.Start(new SessionInfo { Name = name, StartedUtc = DateTime.UtcNow, PeriodMs = 1000, AppVersion = "test" }, [TestData.Cpu], [TestData.Load()]);
            for (int i = 0; i < 5; i++) Recorder.OnFrame(new Frame { Utc = DateTime.UtcNow, OffsetMs = i * 1000L, Readings = [new Reading(0, 50, SampleStatus.Ok)] });
            Recorder.FlushNow();
        }

        public void Dispose()
        {
            Main.Shutdown();
            _services.Dispose();
            _dir.Dispose();
        }
    }

    /// <summary>View models belong to the thread of a window; what they wait for comes back to it.</summary>
    private static void OnWindowThread(Func<Bench, Task> test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.InvokeAsync(async () =>
            {
                try { using var bench = new Bench(); await test(bench); }
                catch (Exception ex) { error = ex; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Send); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "The test hangs.");
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    private static void Same(Dictionary<long, List<string>> before, Dictionary<long, List<string>> after, params long[] gone)
    {
        Assert.Equal(before.Keys.Except(gone).Order(), after.Keys.Order());
        foreach (long id in after.Keys) Assert.Equal(before[id], after[id]);
    }

    /// <summary>Seven recordings; "cs2" with "evening" in it are the numbers one and four.</summary>
    private static long[] Fill(Bench b)
    {
        long[] ids =
        [
            b.Add("cs2", "cs2, evening one", 1, "new driver"), b.Add("cs2", "cs2, morning", 2), b.Add("dota2", "dota2, evening", 3), b.Add("CS2", "cs2, evening two", 4),
            b.Add("", "Desktop evening cs2", 5), b.Add("cs2x", "cs2x, evening", 6), b.Add("dota2", "dota2, morning", 7),
        ];
        b.List.Initialize();
        return ids;
    }

    private static void ShowEveningsOfCs2(Bench b)
    {
        b.List.Game = b.List.GameFilters.First(f => f.App?.Equals("cs2", StringComparison.OrdinalIgnoreCase) == true);
        b.List.Filter = "evening";
    }

    [Fact]
    public void Exactly_what_is_shown_goes() => OnWindowThread(async b =>
    {
        var ids = Fill(b);
        ShowEveningsOfCs2(b);
        var before = b.Rows();
        Assert.Contains(before[ids[0]], r => r.StartsWith("present_frames:", StringComparison.Ordinal));
        Assert.Contains(before[ids[0]], r => r.StartsWith("events:", StringComparison.Ordinal) && r.Contains("Run 1", StringComparison.Ordinal));
        string question = "";
        b.List.Ask = text => { question = text; return true; };
        await b.List.DeleteShownAsync();
        Same(before, b.Rows(), ids[0], ids[3]);
        Assert.Contains("2", question);
        Assert.Contains(Loc.F("sessions.deleteShownNoted", 1), question);
        Assert.Equal(Loc.F("sessions.deletedShown", 2), b.Main.Banner);
        Assert.False(b.Main.BannerIsError);
        Assert.Equal("", b.List.Filter); // nothing was left to show
    });

    [Fact]
    public void No_means_no_and_without_a_filter_nobody_is_asked() => OnWindowThread(async b =>
    {
        Fill(b);
        var before = b.Rows();
        int asked = 0;
        b.List.Ask = _ => { asked++; return false; };
        Assert.False(b.List.DeleteShownCommand.CanExecute(null));
        await b.List.DeleteShownAsync();
        Assert.Equal(0, asked);
        ShowEveningsOfCs2(b);
        Assert.True(b.List.DeleteShownCommand.CanExecute(null));
        await b.List.DeleteShownAsync();
        Assert.Equal(1, asked);
        Same(before, b.Rows());
        Assert.Equal("evening", b.List.Filter);
    });

    [Fact]
    public void The_recording_that_runs_stays() => OnWindowThread(async b =>
    {
        var ids = Fill(b);
        b.StartRecording("dota2, evening, running");
        b.List.Initialize();
        b.List.Filter = "evening";
        b.List.Ask = _ => true;
        await b.List.DeleteShownAsync();
        Assert.True(b.Recorder.IsRecording);
        var left = b.Database.ListSessions().Select(s => s.Id).Order();
        Assert.Equal(new[] { ids[1], ids[6], b.Recorder.SessionId }.Order(), left);
        // Neither as the selected one.
        b.List.Selected = b.List.Sessions.First(s => s.Id == b.Recorder.SessionId);
        Assert.False(b.List.DeleteCommand.CanExecute(null));
        await b.List.DeleteSelectedAsync();
        Assert.Contains(b.Database.ListSessions(), s => s.Id == b.Recorder.SessionId);
    });

    [Fact]
    public void What_happens_while_the_question_is_open_changes_nothing() => OnWindowThread(async b =>
    {
        var ids = Fill(b);
        ShowEveningsOfCs2(b);
        var before = b.Rows();
        long added = 0;
        Dictionary<long, List<string>> then = [];
        b.List.Ask = _ =>
        {
            // A game ends and another begins, and the list is read anew with other filters.
            added = b.Add("cs2", "cs2, evening three", 8);
            b.StartRecording("cs2, evening, running");
            b.List.Initialize();
            b.List.Game = b.List.GameFilters[0];
            b.List.Filter = "morning";
            b.List.Selected = b.List.Sessions[^1];
            then = b.Rows();
            return true;
        };
        await b.List.DeleteShownAsync();
        long running = b.Recorder.SessionId;
        var after = b.Rows();
        Assert.Contains(added, after.Keys);
        Assert.Contains(running, after.Keys);
        Same(then, after, ids[0], ids[3]);
        foreach (long id in before.Keys.Except([ids[0], ids[3]])) Assert.Equal(before[id], after[id]);
        Assert.Equal("morning", b.List.Filter); // what was set meanwhile stays
    });

    [Fact]
    public void A_number_that_was_given_out_again_is_another_recording() => OnWindowThread(async b =>
    {
        var ids = Fill(b);
        b.List.Filter = "dota2";
        b.List.Ask = _ =>
        {
            b.Database.DeleteSession(ids[6]);
            b.StartRecording("new");
            Assert.Equal(ids[6], b.Recorder.SessionId); // SQLite takes the number of the last one again
            return true;
        };
        await b.List.DeleteShownAsync();
        Assert.Contains(b.Database.ListSessions(), s => s.Id == ids[6] && s.Name == "new");
        Assert.DoesNotContain(b.Database.ListSessions(), s => s.Id == ids[2]);
        Assert.Equal(Loc.F("sessions.deleteSome", 1, 2), b.Main.Banner);
    });

    [Fact]
    public void An_error_in_the_middle_is_told_and_the_rest_is_whole() => OnWindowThread(async b =>
    {
        var ids = Fill(b);
        ShowEveningsOfCs2(b);
        // The newer one goes first. The older one fails at the very end, when its frames and events are deleted already.
        b.Do($"CREATE TRIGGER broken BEFORE DELETE ON sessions WHEN old.id={ids[0]} BEGIN SELECT RAISE(ABORT, 'broken page'); END;");
        var before = b.Rows();
        b.List.Ask = _ => true;
        await b.List.DeleteShownAsync();
        Same(before, b.Rows(), ids[3]);
        Assert.True(b.Main.BannerIsError);
        Assert.StartsWith(Loc.F("sessions.deletePartly", 1, 2, ""), b.Main.Banner);
        Assert.Contains("broken page", b.Main.Banner);
        // The filter still shows what is left, and it can be tried again.
        Assert.Equal("evening", b.List.Filter);
        b.Do("DROP TRIGGER broken;");
        b.List.Initialize();
        await b.List.DeleteShownAsync();
        Same(before, b.Rows(), ids[0], ids[3]);
    });

    [Fact]
    public void A_locked_database_loses_nothing_and_says_why() => OnWindowThread(async b =>
    {
        Fill(b);
        ShowEveningsOfCs2(b);
        var before = b.Rows();
        b.Database.PatienceSeconds = 1;
        b.List.Ask = _ => true;
        using (var other = b.Second())
        {
            using var hold = other.CreateCommand();
            hold.CommandText = "BEGIN IMMEDIATE;";
            hold.ExecuteNonQuery();
            await b.List.DeleteShownAsync();
        }
        Same(before, b.Rows());
        Assert.True(b.Main.BannerIsError);
        Assert.Equal(Loc.F("sessions.deletePartly", 0, 2, Loc.T("sessions.deleteBusy")), b.Main.Banner);
    });

    [Fact]
    public void The_selected_one_is_the_one_that_was_asked_about() => OnWindowThread(async b =>
    {
        var ids = Fill(b);
        b.List.Selected = b.List.Sessions.First(s => s.Id == ids[2]);
        var before = b.Rows();
        var questions = new List<string>();
        b.List.Ask = text => { questions.Add(text); return false; };
        await b.List.DeleteSelectedAsync();
        Same(before, b.Rows());
        b.List.Ask = text =>
        {
            questions.Add(text);
            b.List.SelectSession(ids[6]); // a game has ended, and its recording is opened behind the question
            return true;
        };
        await b.List.DeleteSelectedAsync();
        Same(before, b.Rows(), ids[2]);
        Assert.Equal(2, questions.Count);
        Assert.All(questions, q => Assert.Contains("dota2, evening", q));
    });

    [Fact]
    public void Nothing_of_a_deleted_recording_comes_back()
    {
        using var dir = new TempDir();
        using var db = VoltDatabase.Open(dir.Path);
        db.AppendPresentFrames(77, [new VoltDatabase.PresentRow(0, 16, 9, 20, 5)]);
        db.FrameStatsCached(77); // its recording was deleted while the frames were being counted
        using var c = new SqliteConnection($"Data Source={db.FilePath};Pooling=False");
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT COUNT(*) FROM frame_stats";
        Assert.Equal(0L, q.ExecuteScalar());
    }
}
