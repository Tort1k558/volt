using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Volt.Core.Model;

namespace Volt.Storage;

/// <summary>
/// SQLite store in the user's local profile. One connection, serialised by a lock: the recorder thread writes
/// batches, the UI thread reads sessions.
/// </summary>
public sealed class VoltDatabase : IDisposable
{
    public const string FileName = "volt.db";

    /// <summary>Ordered, append-only list. A released migration is never edited; new changes get a new number.</summary>
    private static readonly (int Version, string Sql)[] Migrations =
    [
        (1, """
            CREATE TABLE config_snapshots(
                id INTEGER PRIMARY KEY,
                taken_utc TEXT NOT NULL,
                json TEXT NOT NULL);
            CREATE TABLE sessions(
                id INTEGER PRIMARY KEY,
                name TEXT NOT NULL,
                started_utc TEXT NOT NULL,
                duration_ms INTEGER NOT NULL DEFAULT 0,
                period_ms INTEGER NOT NULL,
                note TEXT NOT NULL DEFAULT '',
                status INTEGER NOT NULL,
                app_version TEXT NOT NULL DEFAULT '',
                snapshot_id INTEGER REFERENCES config_snapshots(id),
                checks_json TEXT NOT NULL DEFAULT '[]');
            CREATE TABLE devices(
                session_id INTEGER NOT NULL,
                device_key TEXT NOT NULL,
                kind INTEGER NOT NULL,
                name TEXT NOT NULL,
                PRIMARY KEY(session_id, device_key)) WITHOUT ROWID;
            CREATE TABLE metrics(
                session_id INTEGER NOT NULL,
                ordinal INTEGER NOT NULL,
                metric_key TEXT NOT NULL,
                device_key TEXT NOT NULL,
                name TEXT NOT NULL,
                kind INTEGER NOT NULL,
                unit TEXT NOT NULL,
                source TEXT NOT NULL,
                role INTEGER NOT NULL,
                interval_s INTEGER NOT NULL,
                PRIMARY KEY(session_id, ordinal)) WITHOUT ROWID;
            CREATE TABLE frames(
                session_id INTEGER NOT NULL,
                seq INTEGER NOT NULL,
                utc_ms INTEGER NOT NULL,
                offset_ms INTEGER NOT NULL,
                PRIMARY KEY(session_id, seq)) WITHOUT ROWID;
            CREATE TABLE readings(
                session_id INTEGER NOT NULL,
                ordinal INTEGER NOT NULL,
                seq INTEGER NOT NULL,
                value REAL,
                status INTEGER NOT NULL,
                PRIMARY KEY(session_id, ordinal, seq)) WITHOUT ROWID;
            CREATE TABLE events(
                id INTEGER PRIMARY KEY,
                session_id INTEGER NOT NULL,
                kind INTEGER NOT NULL,
                rule_id TEXT NOT NULL,
                rule_version INTEGER NOT NULL,
                severity INTEGER NOT NULL,
                device_key TEXT,
                metric_key TEXT,
                start_ms INTEGER NOT NULL,
                end_ms INTEGER NOT NULL,
                facts_json TEXT NOT NULL DEFAULT '{}');
            CREATE INDEX ix_events_session ON events(session_id, start_ms);
            """),
        (2, """
            CREATE TABLE test_runs(
                id INTEGER PRIMARY KEY,
                kind TEXT NOT NULL,
                started_utc TEXT NOT NULL,
                summary TEXT NOT NULL DEFAULT '',
                json TEXT NOT NULL);
            CREATE INDEX ix_test_runs_kind ON test_runs(kind, started_utc);
            """),
        (3, """
            ALTER TABLE sessions ADD COLUMN kind TEXT NOT NULL DEFAULT 'manual';
            """),
        (4, """
            CREATE TABLE present_frames(
                session_id INTEGER NOT NULL,
                offset_us INTEGER NOT NULL,
                frame_us INTEGER NOT NULL,
                gpu_us INTEGER,
                latency_us INTEGER);
            CREATE INDEX ix_present_frames ON present_frames(session_id, offset_us);
            ALTER TABLE sessions ADD COLUMN frames_app TEXT NOT NULL DEFAULT '';
            """),
        (5, """
            CREATE TABLE config_history(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                captured_utc TEXT NOT NULL,
                fingerprint TEXT NOT NULL,
                json TEXT NOT NULL);
            """),
        (6, """
            CREATE TABLE frame_stats(
                session_id INTEGER PRIMARY KEY,
                frames INTEGER NOT NULL,
                json TEXT NOT NULL);
            """),
        (7, """
            ALTER TABLE present_frames ADD COLUMN cpu_us INTEGER;
            CREATE TABLE activity(
                session_id INTEGER NOT NULL,
                offset_ms REAL NOT NULL,
                span_ms REAL NOT NULL,
                game_cpu REAL NOT NULL,
                game_thread REAL NOT NULL,
                game_faults INTEGER NOT NULL,
                game_read INTEGER NOT NULL,
                other_cpu REAL NOT NULL,
                top_name TEXT NOT NULL,
                top_cpu REAL NOT NULL);
            CREATE INDEX ix_activity ON activity(session_id, offset_ms);
            """),
        (8, """
            CREATE TABLE freezes(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id INTEGER,
                utc_ms INTEGER NOT NULL,
                offset_ms REAL NOT NULL,
                json TEXT NOT NULL);
            CREATE INDEX ix_freezes ON freezes(session_id, offset_ms);
            """),
        (9, """
            CREATE TABLE IF NOT EXISTS gpu_users(
                session_id INTEGER NOT NULL,
                name TEXT NOT NULL,
                load REAL NOT NULL,
                memory_mb REAL NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_gpu_users ON gpu_users(session_id);
            """),
        // An older build that deletes a recording leaves its row here, and the number may be given to a new recording. The time
        // of the start tells whether the row still belongs to it.
        (10, """
            CREATE TABLE IF NOT EXISTS packed_frames(
                session_id INTEGER PRIMARY KEY,
                started_utc TEXT NOT NULL,
                frames INTEGER NOT NULL,
                data BLOB NOT NULL);
            """),
        // Highest value and average are what the lists ask for; so nobody has to unpack a year of recordings for them.
        (11, """
            CREATE TABLE IF NOT EXISTS packed_readings(
                session_id INTEGER NOT NULL,
                ordinal INTEGER NOT NULL,
                started_utc TEXT NOT NULL,
                readings INTEGER NOT NULL,
                highest REAL,
                average REAL,
                data BLOB NOT NULL,
                PRIMARY KEY(session_id, ordinal));
            """),
        (12, """
            CREATE TABLE IF NOT EXISTS wrong_cards(
                session_id INTEGER PRIMARY KEY,
                started_utc TEXT NOT NULL,
                used TEXT NOT NULL,
                idle TEXT NOT NULL);
            """),
    ];

    /// <summary>Session kinds: a normal recording, or the rolling background recording.</summary>
    public const string KindManual = "manual", KindBackground = "background";

    private readonly SqliteConnection _connection;
    private readonly object _lock = new();

    private VoltDatabase(SqliteConnection connection, string path)
    {
        _connection = connection;
        FilePath = path;
    }

    public string FilePath { get; }
    /// <summary>How long another process may hold the database before a change is given up; replaceable for tests.</summary>
    internal int PatienceSeconds { set => _connection.DefaultTimeout = value; }
    public static int LatestSchemaVersion => Migrations[^1].Version;

    /// <summary>
    /// The oldest schema whose builds can work with a database of the present one: everything added since then is a table of
    /// its own that they do not know and do not touch. Noted in the file (user_version), so that a build from 0.107 on opens a
    /// newer database it can live with. Raise it when a change is more than an addition. Additions must be written with
    /// IF NOT EXISTS: after a return to an older build they are applied a second time.
    /// </summary>
    public const int OldestReader = 8;

    /// <summary>
    /// Builds before 0.107 refuse a database with a higher number than they know. Before one of them comes back, the number is
    /// set to what it knows; the added tables stay, and the next update finds them again.
    /// </summary>
    public static void PrepareForOlderBuild(string directory)
    {
        string path = Path.Combine(directory, FileName);
        if (!File.Exists(path)) return;
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, Mode = SqliteOpenMode.ReadWrite }.ToString());
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"DELETE FROM schema_migrations WHERE version > {OldestReader};";
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Opens the database; if the file is damaged (not a database, corrupt pages), it is renamed to
    /// <c>volt-broken-…db</c> next to it — nothing is deleted — and a new empty database is created.
    /// <paramref name="movedTo"/> is the new name of the damaged file, or null when the database was fine.
    /// </summary>
    public static VoltDatabase OpenOrRecover(string directory, out string? movedTo)
    {
        movedTo = null;
        // Without any room SQLite cannot open even a sound database, or the first change fails. Volt has to start all the
        // same: it is what finds the large files. Nothing is touched, and nothing is kept.
        if (NoRoom(directory)) return OpenInMemory(directory);
        string marker = Path.Combine(directory, RunningMarker);
        // The marker survives only an abnormal end (crash, power loss): only then the slower page check runs.
        bool uncleanExit = MarkerIsStale(marker);
        try
        {
            var db = Open(directory);
            bool sound;
            try { sound = !uncleanExit || db.QuickCheck(); }
            catch (SqliteException) { db.Dispose(); throw; }
            if (sound) { db.MarkRunning(); return db; }
            db.Dispose();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26)
        {
            // 11 = SQLITE_CORRUPT, 26 = SQLITE_NOTADB.
        }
        SqliteConnection.ClearAllPools();
        string path = Path.Combine(directory, FileName);
        movedTo = Path.Combine(directory, $"volt-broken-{DateTime.Now:yyyyMMdd-HHmmss}.db");
        File.Move(path, movedTo);
        foreach (string suffix in new[] { "-wal", "-shm" })
            if (File.Exists(path + suffix)) File.Move(path + suffix, movedTo + suffix);
        // The last minute of its recordings belongs to it; the new database would take the files for leftovers and delete them.
        foreach (string log in Directory.GetFiles(directory, "recording-*.log").Where(CrashLog.IsOurs))
            try { File.Move(log, $"{movedTo}.{Path.GetFileName(log)}"); } catch (IOException) { /* in use by another Volt */ } catch (UnauthorizedAccessException) { }
        var fresh = Open(directory);
        fresh.MarkRunning();
        return fresh;
    }

    private static bool NoRoom(string directory) => SessionRecorder.FreeSpace(Path.Combine(directory, FileName)) < 4 << 20;

    /// <summary>True when the drive was full at the start or its folder could not be written: the database is empty and vanishes at the end.</summary>
    public bool InMemory { get; private init; }
    /// <summary>The reason was the folder and not the room.</summary>
    public bool FolderLocked { get; private init; }

    /// <summary>For a folder that cannot be written: a write-protected stick, missing rights, a guard against ransomware.</summary>
    public static VoltDatabase OpenWithoutSaving(string directory) => OpenInMemory(directory, folderLocked: true);

    /// <summary>Whether this error means that the folder cannot be written, and not that the database is damaged.</summary>
    public static bool CannotWrite(Exception ex) => ex is UnauthorizedAccessException or IOException or SqliteException { SqliteErrorCode: 8 or 14 }; // SQLITE_READONLY, SQLITE_CANTOPEN

    internal static VoltDatabase OpenInMemory(string directory, bool folderLocked = false)
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var db = new VoltDatabase(connection, Path.Combine(directory, FileName)) { InMemory = true, FolderLocked = folderLocked };
        db.Migrate();
        return db;
    }

    public const string RunningMarker = "volt.running";

    /// <summary>Whether this error means damaged pages: 11 = SQLITE_CORRUPT, 26 = SQLITE_NOTADB.</summary>
    public static bool IsDamage(Exception ex) => ex is SqliteException { SqliteErrorCode: 11 or 26 };

    /// <summary>
    /// Damage has shown up while Volt runs. After an orderly end nobody would look for it, and every start would fail in silence
    /// again; so the marker of an abnormal end stays, and the next start checks the file and sets it aside.
    /// </summary>
    public void CheckAtNextStart()
    {
        try { File.WriteAllText(Path.Combine(DirectoryPath, RunningMarker), "damaged"); _marker = null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* then the user is told all the same */ }
    }
    private string? _marker;

    /// <summary>A marker whose process no longer runs means the last session ended abnormally.</summary>
    private static bool MarkerIsStale(string marker)
    {
        if (!File.Exists(marker)) return false;
        try
        {
            if (!int.TryParse(File.ReadAllText(marker).Trim(), out int pid)) return true;
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return p.HasExited;
        }
        catch (ArgumentException) { return true; }       // no such process
        catch (IOException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; } // it runs, and belongs to another user
        catch (InvalidOperationException) { return true; }
    }

    private void MarkRunning()
    {
        try
        {
            _marker = Path.Combine(Path.GetDirectoryName(FilePath)!, RunningMarker);
            // A live owner keeps its marker; this process then neither writes nor removes it.
            if (File.Exists(_marker) && !MarkerIsStale(_marker)) { _marker = null; return; }
            File.WriteAllText(_marker, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (IOException) { _marker = null; }
        catch (UnauthorizedAccessException) { _marker = null; }
    }

    /// <summary>SQLite's structural check of the first pages; fast even on large files.</summary>
    public bool QuickCheck()
    {
        try
        {
            lock (_lock)
            {
                using var cmd = Command("PRAGMA quick_check(1);");
                return cmd.ExecuteScalar() as string == "ok";
            }
        }
        catch (SqliteException) when (!NoRoom(DirectoryPath)) { return false; }
    }

    public static VoltDatabase Open(string directory)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, FileName);
        bool isNew = !File.Exists(path);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        var db = new VoltDatabase(connection, path);
        try
        {
            // auto_vacuum only takes effect before the first table is created.
            if (isNew) db.Execute("PRAGMA auto_vacuum=INCREMENTAL;");
            db.Execute("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;");
            db.Migrate();
        }
        catch
        {
            connection.Dispose();
            throw;
        }
        return db;
    }

    private void Migrate()
    {
        Execute("CREATE TABLE IF NOT EXISTS schema_migrations(version INTEGER PRIMARY KEY, applied_utc TEXT NOT NULL);");
        int current = SchemaVersion();
        if (current > LatestSchemaVersion && ReaderNeeded() is var needed && needed > 0 && needed <= LatestSchemaVersion) return;
        if (current > LatestSchemaVersion)
            throw new NewerDatabaseException($"The database has schema {current}; this build understands up to {LatestSchemaVersion}.");
        foreach (var (version, sql) in Migrations)
        {
            if (version <= current) continue;
            using var tx = _connection.BeginTransaction();
            Execute(sql, tx);
            using var cmd = Command("INSERT INTO schema_migrations(version, applied_utc) VALUES($v, $t);", tx);
            cmd.Parameters.AddWithValue("$v", version);
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
        if (ReaderNeeded() != OldestReader) Execute($"PRAGMA user_version={OldestReader};");
    }

    private int ReaderNeeded()
    {
        using var cmd = Command("PRAGMA user_version;");
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public int SchemaVersion()
    {
        lock (_lock)
        {
            using var cmd = Command("SELECT COALESCE(MAX(version), 0) FROM schema_migrations;");
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }

    // ---- writing ------------------------------------------------------------------------------------------------

    public long CreateSession(SessionInfo info, IReadOnlyList<DeviceInfo> devices, IReadOnlyList<MetricInfo> metrics, string kind = KindManual)
    {
        lock (_lock)
        {
            using var tx = _connection.BeginTransaction();
            long? snapshotId = null;
            if (info.Snapshot is not null)
            {
                using var snap = Command("INSERT INTO config_snapshots(taken_utc, json) VALUES($t, $j); SELECT last_insert_rowid();", tx);
                snap.Parameters.AddWithValue("$t", info.Snapshot.TakenUtc.ToString("O", CultureInfo.InvariantCulture));
                snap.Parameters.AddWithValue("$j", JsonSerializer.Serialize(info.Snapshot));
                snapshotId = (long)snap.ExecuteScalar()!;
            }

            using (var cmd = Command("""
                INSERT INTO sessions(name, started_utc, duration_ms, period_ms, note, status, app_version, snapshot_id, kind)
                VALUES($n, $s, $d, $p, $note, $st, $v, $snap, $kind); SELECT last_insert_rowid();
                """, tx))
            {
                cmd.Parameters.AddWithValue("$n", info.Name);
                cmd.Parameters.AddWithValue("$s", info.StartedUtc.ToString("O", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$d", info.DurationMs);
                cmd.Parameters.AddWithValue("$p", info.PeriodMs);
                cmd.Parameters.AddWithValue("$note", info.Note);
                cmd.Parameters.AddWithValue("$st", (int)info.Status);
                cmd.Parameters.AddWithValue("$v", info.AppVersion);
                cmd.Parameters.AddWithValue("$snap", (object?)snapshotId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$kind", kind);
                info.Id = (long)cmd.ExecuteScalar()!;
            }

            using (var cmd = Command("INSERT INTO devices(session_id, device_key, kind, name) VALUES($s, $k, $kind, $n);", tx))
            {
                var s = cmd.Parameters.Add("$s", SqliteType.Integer);
                var k = cmd.Parameters.Add("$k", SqliteType.Text);
                var deviceKind = cmd.Parameters.Add("$kind", SqliteType.Integer);
                var n = cmd.Parameters.Add("$n", SqliteType.Text);
                foreach (var d in devices)
                {
                    s.Value = info.Id; k.Value = d.Key; deviceKind.Value = (int)d.Kind; n.Value = d.Name;
                    cmd.ExecuteNonQuery();
                }
            }

            using (var cmd = Command("""
                INSERT INTO metrics(session_id, ordinal, metric_key, device_key, name, kind, unit, source, role, interval_s)
                VALUES($s, $o, $k, $d, $n, $kind, $u, $src, $r, $i);
                """, tx))
            {
                // No declared type: each value is bound by its own CLR type.
                var p = new[] { "$s", "$o", "$k", "$d", "$n", "$kind", "$u", "$src", "$r", "$i" }.Select(name =>
                {
                    var parameter = cmd.CreateParameter();
                    parameter.ParameterName = name;
                    cmd.Parameters.Add(parameter);
                    return parameter;
                }).ToArray();
                for (int i = 0; i < metrics.Count; i++)
                {
                    var m = metrics[i];
                    p[0].Value = info.Id; p[1].Value = i; p[2].Value = m.Key; p[3].Value = m.DeviceKey; p[4].Value = m.Name;
                    p[5].Value = (int)m.Kind; p[6].Value = m.Unit; p[7].Value = m.Source; p[8].Value = (int)m.Role; p[9].Value = m.IntervalSeconds;
                    cmd.ExecuteNonQuery();
                }
            }
            tx.Commit();
            return info.Id;
        }
    }

    /// <summary>Writes a batch of frames in one transaction: either the whole batch is stored or none of it.</summary>
    /// <param name="offsetBaseMs">Subtracted from frame offsets so that the session starts at zero.</param>
    public void AppendFrames(long sessionId, int firstSeq, IReadOnlyList<Frame> frames, long offsetBaseMs = 0)
    {
        if (frames.Count == 0) return;
        lock (_lock)
        {
            using var tx = _connection.BeginTransaction();
            using var frameCmd = Command("INSERT INTO frames(session_id, seq, utc_ms, offset_ms) VALUES($s, $q, $u, $o);", tx);
            var fs = frameCmd.Parameters.Add("$s", SqliteType.Integer);
            var fq = frameCmd.Parameters.Add("$q", SqliteType.Integer);
            var fu = frameCmd.Parameters.Add("$u", SqliteType.Integer);
            var fo = frameCmd.Parameters.Add("$o", SqliteType.Integer);
            using var readCmd = Command("INSERT OR REPLACE INTO readings(session_id, ordinal, seq, value, status) VALUES($s, $o, $q, $v, $st);", tx);
            var rs = readCmd.Parameters.Add("$s", SqliteType.Integer);
            var ro = readCmd.Parameters.Add("$o", SqliteType.Integer);
            var rq = readCmd.Parameters.Add("$q", SqliteType.Integer);
            var rv = readCmd.Parameters.Add("$v", SqliteType.Real);
            var rst = readCmd.Parameters.Add("$st", SqliteType.Integer);

            for (int i = 0; i < frames.Count; i++)
            {
                var frame = frames[i];
                int seq = firstSeq + i;
                fs.Value = sessionId; fq.Value = seq;
                fu.Value = new DateTimeOffset(DateTime.SpecifyKind(frame.Utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
                fo.Value = frame.OffsetMs - offsetBaseMs;
                frameCmd.ExecuteNonQuery();
                foreach (var r in frame.Readings)
                {
                    rs.Value = sessionId; ro.Value = r.MetricIndex; rq.Value = seq;
                    // A reading without a value is stored as NULL with its status, never as zero.
                    rv.Value = r.IsOk ? r.Value : DBNull.Value;
                    rst.Value = (int)(r.IsOk ? SampleStatus.Ok : r.Status == SampleStatus.Ok ? SampleStatus.ReadError : r.Status);
                    readCmd.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }
    }

    /// <summary>Highest valid value of a metric over all recordings (for example the peak commit charge), or NaN.</summary>
    public double MaxValue(string metricKey)
    {
        lock (_lock)
        {
            using var cmd = Command("""
                SELECT MAX(v) FROM (
                    SELECT MAX(r.value) AS v FROM readings r JOIN metrics m ON m.session_id=r.session_id AND m.ordinal=r.ordinal
                    WHERE m.metric_key=$k AND r.status=0
                    UNION ALL
                    SELECT MAX(p.highest) FROM packed_readings p JOIN metrics m ON m.session_id=p.session_id AND m.ordinal=p.ordinal
                    JOIN sessions s ON s.id=p.session_id AND s.started_utc=p.started_utc WHERE m.metric_key=$k);
                """);
            cmd.Parameters.AddWithValue("$k", metricKey);
            return cmd.ExecuteScalar() is double v ? v : double.NaN;
        }
    }

    /// <summary>One presented frame of a recording; times in milliseconds, offset relative to the session start.</summary>
    public readonly record struct PresentRow(double OffsetMs, double FrameMs, double GpuMs, double LatencyMs, double CpuMs = double.NaN);

    public void AppendPresentFrames(long sessionId, IReadOnlyList<PresentRow> rows)
    {
        if (rows.Count == 0) return;
        lock (_lock)
        {
            using var tx = _connection.BeginTransaction();
            using var cmd = Command("INSERT INTO present_frames(session_id, offset_us, frame_us, gpu_us, latency_us, cpu_us) VALUES($s, $o, $f, $g, $l, $c);", tx);
            var s = cmd.Parameters.Add("$s", SqliteType.Integer);
            var o = cmd.Parameters.Add("$o", SqliteType.Integer);
            var fr = cmd.Parameters.Add("$f", SqliteType.Integer);
            var g = cmd.Parameters.Add("$g", SqliteType.Integer);
            var l = cmd.Parameters.Add("$l", SqliteType.Integer);
            var c = cmd.Parameters.Add("$c", SqliteType.Integer);
            foreach (var r in rows)
            {
                s.Value = sessionId;
                o.Value = (long)(r.OffsetMs * 1000);
                fr.Value = (long)(r.FrameMs * 1000);
                g.Value = double.IsFinite(r.GpuMs) ? (long)(r.GpuMs * 1000) : DBNull.Value;
                l.Value = double.IsFinite(r.LatencyMs) ? (long)(r.LatencyMs * 1000) : DBNull.Value;
                c.Value = double.IsFinite(r.CpuMs) ? (long)(r.CpuMs * 1000) : DBNull.Value;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ---- packed frames ----
    private const string PackedOf = "FROM packed_frames p JOIN sessions s ON s.id=p.session_id AND s.started_utc=p.started_utc WHERE p.session_id=$s";
    private static double Ms(long us) => us == RawFrame.None ? double.NaN : us / 1000.0;

    /// <summary>The frames of an old recording, or null when they are stored one by one.</summary>
    private RawFrame[]? Packed(long sessionId)
    {
        using var cmd = Command("SELECT p.frames, p.data " + PackedOf);
        cmd.Parameters.AddWithValue("$s", sessionId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? FramePacker.Unpack((byte[])r.GetValue(1), r.GetInt32(0)) : null;
    }

    private long PackedCount(long sessionId)
    {
        using var cmd = Command("SELECT p.frames " + PackedOf);
        cmd.Parameters.AddWithValue("$s", sessionId);
        return cmd.ExecuteScalar() is long n ? n : 0;
    }

    /// <summary>
    /// Stores the frames of a finished recording in a sixth of the room, without loss. The single rows go only after the packed
    /// ones have been read back and are the same. Meant for a background thread: the database is locked for moments only.
    /// </summary>
    /// <returns>False when there was nothing to do.</returns>
    public bool PackFrames(long sessionId, CancellationToken token = default)
    {
        if (InMemory) return false;
        bool done;
        lock (_lock) done = PackedCount(sessionId) > 0;
        if (!done)
        {
            var rows = new List<RawFrame>();
            // Its own connection: a long recording takes a while, and nobody has to wait for that.
            using (var own = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = FilePath, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString()))
            {
                own.Open();
                using var cmd = own.CreateCommand();
                cmd.CommandText = "SELECT offset_us, frame_us, gpu_us, latency_us, cpu_us FROM present_frames WHERE session_id=$s ORDER BY offset_us, rowid;";
                cmd.Parameters.AddWithValue("$s", sessionId);
                using var r = cmd.ExecuteReader();
                long Or(int i) => r.IsDBNull(i) ? RawFrame.None : r.GetInt64(i);
                while (r.Read()) rows.Add(new(r.GetInt64(0), r.GetInt64(1), Or(2), Or(3), Or(4)));
            }
            token.ThrowIfCancellationRequested();
            if (rows.Count == 0) return false;
            byte[] data = FramePacker.Pack(rows);
            if (!FramePacker.Unpack(data, rows.Count).AsSpan().SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(rows))) return false;
            Durable(() =>
            {
                using var cmd = Command("INSERT OR REPLACE INTO packed_frames(session_id, started_utc, frames, data) SELECT id, started_utc, $n, $d FROM sessions WHERE id=$s;");
                cmd.Parameters.AddWithValue("$s", sessionId);
                cmd.Parameters.AddWithValue("$n", rows.Count);
                cmd.Parameters.AddWithValue("$d", data);
                cmd.ExecuteNonQuery();
            });
        }
        // In small pieces. When it ends in between, the packed frames count and the rest goes the next time.
        for (bool any = false; ; any = true)
        {
            token.ThrowIfCancellationRequested();
            lock (_lock)
            {
                if (PackedCount(sessionId) == 0) return any; // deleted meanwhile
                using var cmd = Command("DELETE FROM present_frames WHERE rowid IN (SELECT rowid FROM present_frames WHERE session_id=$s LIMIT 2000);");
                cmd.Parameters.AddWithValue("$s", sessionId);
                if (cmd.ExecuteNonQuery() == 0 && !GiveBack()) return any || !done;
            }
            Thread.Sleep(5);
        }
    }

    private bool ReadingsPacked(long sessionId)
    {
        using var cmd = Command("SELECT EXISTS(SELECT 1 FROM packed_readings p JOIN sessions s ON s.id=p.session_id AND s.started_utc=p.started_utc WHERE p.session_id=$s);");
        cmd.Parameters.AddWithValue("$s", sessionId);
        return (long)cmd.ExecuteScalar()! != 0;
    }

    /// <summary>The same for the readings of the sensors, one packed row for each sensor.</summary>
    public bool PackReadings(long sessionId, CancellationToken token = default)
    {
        if (InMemory) return false;
        bool done;
        lock (_lock) done = ReadingsPacked(sessionId);
        if (!done)
        {
            var packed = new List<(int Ordinal, int Count, object Highest, object Average, byte[] Data)>();
            using (var own = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = FilePath, Pooling = false, Mode = SqliteOpenMode.ReadOnly }.ToString()))
            {
                own.Open();
                var ordinals = new List<(int, object, object)>();
                using (var cmd = own.CreateCommand())
                {
                    // Computed by the database itself, so that they are the same to the last digit.
                    cmd.CommandText = "SELECT ordinal, MAX(CASE WHEN status=0 THEN value END), AVG(CASE WHEN status=0 THEN value END) FROM readings WHERE session_id=$s GROUP BY ordinal;";
                    cmd.Parameters.AddWithValue("$s", sessionId);
                    using var r = cmd.ExecuteReader();
                    while (r.Read()) ordinals.Add((r.GetInt32(0), r.GetValue(1), r.GetValue(2)));
                }
                foreach (var (ordinal, highest, average) in ordinals)
                {
                    token.ThrowIfCancellationRequested();
                    var rows = new List<RawReading>();
                    using var cmd = own.CreateCommand();
                    cmd.CommandText = "SELECT seq, value, status FROM readings WHERE session_id=$s AND ordinal=$o ORDER BY seq;";
                    cmd.Parameters.AddWithValue("$s", sessionId);
                    cmd.Parameters.AddWithValue("$o", ordinal);
                    using (var r = cmd.ExecuteReader()) while (r.Read()) rows.Add(new(r.GetInt32(0), r.IsDBNull(1) ? null : r.GetDouble(1), r.GetInt32(2)));
                    byte[] data = ReadingPacker.Pack(rows);
                    if (!ReadingPacker.Unpack(data, rows.Count).AsSpan().SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(rows))) return false;
                    packed.Add((ordinal, rows.Count, highest, average, data));
                }
            }
            if (packed.Count == 0) return false;
            Durable(() =>
            {
                using var tx = _connection.BeginTransaction();
                // Left by an older build under the same number.
                using (var old = Command("DELETE FROM packed_readings WHERE session_id=$s;", tx)) { old.Parameters.AddWithValue("$s", sessionId); old.ExecuteNonQuery(); }
                foreach (var p in packed)
                {
                    using var cmd = Command("INSERT INTO packed_readings(session_id, ordinal, started_utc, readings, highest, average, data) SELECT id, $o, started_utc, $n, $h, $a, $d FROM sessions WHERE id=$s;", tx);
                    foreach (var (name, value) in new (string, object)[] { ("$s", sessionId), ("$o", p.Ordinal), ("$n", p.Count), ("$h", p.Highest), ("$a", p.Average), ("$d", p.Data) }) cmd.Parameters.AddWithValue(name, value);
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            });
        }
        for (bool any = false; ; any = true)
        {
            token.ThrowIfCancellationRequested();
            lock (_lock)
            {
                if (!ReadingsPacked(sessionId)) return any; // deleted meanwhile
                using var cmd = Command("""
                    DELETE FROM readings WHERE session_id=$s AND ordinal=(SELECT MIN(ordinal) FROM readings WHERE session_id=$s)
                    AND seq IN (SELECT seq FROM readings WHERE session_id=$s AND ordinal=(SELECT MIN(ordinal) FROM readings WHERE session_id=$s) LIMIT 2000);
                    """);
                cmd.Parameters.AddWithValue("$s", sessionId);
                if (cmd.ExecuteNonQuery() == 0 && !GiveBack()) return any || !done;
            }
            Thread.Sleep(5);
        }
    }

    /// <summary>Room in the file that deleted recordings have left behind.</summary>
    public long UnusedBytes()
    {
        lock (_lock)
        {
            long Number(string what) { using var cmd = Command($"PRAGMA {what};"); return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture); }
            return Number("freelist_count") * Number("page_size");
        }
    }

    /// <summary>A little of the free room goes back to the drive. False when there is nothing more to give.</summary>
    private bool GiveBack()
    {
        using var free = Command("PRAGMA freelist_count;");
        long pages = Convert.ToInt64(free.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (pages == 0) return false;
        Execute("PRAGMA incremental_vacuum(100);");
        // A database from before incremental freeing keeps its pages for later recordings.
        return Convert.ToInt64(free.ExecuteScalar(), CultureInfo.InvariantCulture) < pages;
    }

    /// <summary>Finished recordings from before this time whose frames or readings still are single rows.</summary>
    public List<long> SessionsToPack(DateTime olderThanUtc)
    {
        var old = SessionsOlderThan(olderThanUtc);
        lock (_lock)
        {
            using var cmd = Command("SELECT EXISTS(SELECT 1 FROM present_frames WHERE session_id=$s) OR EXISTS(SELECT 1 FROM readings WHERE session_id=$s);");
            var s = cmd.Parameters.Add("$s", SqliteType.Integer);
            return old.Where(id => { s.Value = id; return (long)cmd.ExecuteScalar()! != 0; }).ToList();
        }
    }

    public List<PresentRow> LoadPresentFrames(long sessionId)
    {
        Newest(sessionId);
        lock (_lock)
        {
            if (Packed(sessionId) is { } packed) return packed.Select(p => new PresentRow(p.Offset / 1000.0, p.Frame / 1000.0, Ms(p.Gpu), Ms(p.Latency), Ms(p.Cpu))).ToList();
            var list = new List<PresentRow>();
            using var cmd = Command("SELECT offset_us, frame_us, gpu_us, latency_us, cpu_us FROM present_frames WHERE session_id=$s ORDER BY offset_us;");
            cmd.Parameters.AddWithValue("$s", sessionId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                list.Add(new PresentRow(reader.GetInt64(0) / 1000.0, reader.GetInt64(1) / 1000.0,
                    reader.IsDBNull(2) ? double.NaN : reader.GetInt64(2) / 1000.0, reader.IsDBNull(3) ? double.NaN : reader.GetInt64(3) / 1000.0,
                    reader.IsDBNull(4) ? double.NaN : reader.GetInt64(4) / 1000.0));
            return list;
        }
    }

    /// <summary>The frames without what only the display side needs: a long game has millions of them.</summary>
    public List<Volt.Core.Analysis.FrameTiming> LoadFrameTimings(long sessionId)
    {
        Newest(sessionId);
        lock (_lock)
        {
            if (Packed(sessionId) is { } packed) return packed.Select(p => new Volt.Core.Analysis.FrameTiming(p.Offset / 1000.0, p.Frame / 1000.0, Ms(p.Cpu), Ms(p.Gpu))).ToList();
            int count;
            using (var how = Command("SELECT COUNT(*) FROM present_frames WHERE session_id=$s;"))
            {
                how.Parameters.AddWithValue("$s", sessionId);
                count = Convert.ToInt32(how.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            var list = new List<Volt.Core.Analysis.FrameTiming>(count); // growing step by step would need twice the memory
            using var cmd = Command("SELECT offset_us, frame_us, cpu_us, gpu_us FROM present_frames WHERE session_id=$s ORDER BY offset_us;");
            cmd.Parameters.AddWithValue("$s", sessionId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                list.Add(new(reader.GetInt64(0) / 1000.0, reader.GetInt64(1) / 1000.0, reader.IsDBNull(2) ? double.NaN : reader.GetInt64(2) / 1000.0, reader.IsDBNull(3) ? double.NaN : reader.GetInt64(3) / 1000.0));
            return list;
        }
    }

    public sealed record FreezeRow(long Id, DateTime AtUtc, double OffsetMs, Volt.Core.Analysis.FreezeFinding Finding);

    /// <summary>Stores an explained freeze with a recording, or on its own (<paramref name="sessionId"/> null) for an ordinary program.</summary>
    public void AddFreeze(long? sessionId, DateTime atUtc, double offsetMs, Volt.Core.Analysis.FreezeFinding finding)
    {
        lock (_lock)
        {
            using var cmd = Command("INSERT INTO freezes(session_id, utc_ms, offset_ms, json) VALUES($s, $u, $o, $j);");
            cmd.Parameters.AddWithValue("$s", (object?)sessionId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$u", new DateTimeOffset(atUtc, TimeSpan.Zero).ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$o", offsetMs);
            cmd.Parameters.AddWithValue("$j", System.Text.Json.JsonSerializer.Serialize(finding));
            cmd.ExecuteNonQuery();
            // Freezes of ordinary programs have no recording that would limit them.
            using var trim = Command("DELETE FROM freezes WHERE session_id IS NULL AND id NOT IN (SELECT id FROM freezes WHERE session_id IS NULL ORDER BY id DESC LIMIT 200);");
            trim.ExecuteNonQuery();
        }
    }

    /// <summary>Freezes of a recording in time order; for null those of ordinary programs, newest first.</summary>
    public List<FreezeRow> ListFreezes(long? sessionId)
    {
        lock (_lock)
        {
            var list = new List<FreezeRow>();
            using var cmd = Command(sessionId is null ? "SELECT id, utc_ms, offset_ms, json FROM freezes WHERE session_id IS NULL ORDER BY id DESC;"
                : "SELECT id, utc_ms, offset_ms, json FROM freezes WHERE session_id=$s ORDER BY offset_ms;");
            if (sessionId is { } id) cmd.Parameters.AddWithValue("$s", id);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                if (System.Text.Json.JsonSerializer.Deserialize<Volt.Core.Analysis.FreezeFinding>(r.GetString(3)) is { } f)
                    list.Add(new(r.GetInt64(0), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)).UtcDateTime, r.GetDouble(2), f));
            return list;
        }
    }

    /// <summary>Other programs that used the graphics card during a recording; replaces what was there.</summary>
    public void SaveGpuUsers(long sessionId, IReadOnlyList<Volt.Core.Analysis.GpuUser> users)
    {
        if (users.Count == 0) return;
        lock (_lock)
        {
            using var tx = _connection.BeginTransaction();
            using (var old = Command("DELETE FROM gpu_users WHERE session_id=$s;", tx)) { old.Parameters.AddWithValue("$s", sessionId); old.ExecuteNonQuery(); }
            foreach (var u in users)
            {
                using var cmd = Command("INSERT INTO gpu_users VALUES($s, $n, $l, $m);", tx);
                cmd.Parameters.AddWithValue("$s", sessionId);
                cmd.Parameters.AddWithValue("$n", u.Name);
                cmd.Parameters.AddWithValue("$l", u.Load);
                cmd.Parameters.AddWithValue("$m", u.MemoryMB);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Keeps that the game ran on the weak graphics card; null = it did not.</summary>
    public void SaveWrongCard(long sessionId, Volt.Core.Analysis.WrongCard? card)
    {
        lock (_lock)
        {
            using (var old = Command("DELETE FROM wrong_cards WHERE session_id=$s;")) { old.Parameters.AddWithValue("$s", sessionId); old.ExecuteNonQuery(); }
            if (card is null) return;
            using var cmd = Command("INSERT INTO wrong_cards SELECT id, started_utc, $u, $i FROM sessions WHERE id=$s;");
            cmd.Parameters.AddWithValue("$s", sessionId);
            cmd.Parameters.AddWithValue("$u", card.Used);
            cmd.Parameters.AddWithValue("$i", card.Idle);
            cmd.ExecuteNonQuery();
        }
    }

    public Volt.Core.Analysis.WrongCard? LoadWrongCard(long sessionId)
    {
        lock (_lock)
        {
            using var cmd = Command("SELECT w.used, w.idle FROM wrong_cards w JOIN sessions s ON s.id=w.session_id AND s.started_utc=w.started_utc WHERE w.session_id=$s;");
            cmd.Parameters.AddWithValue("$s", sessionId);
            using var r = cmd.ExecuteReader();
            return r.Read() ? new(r.GetString(0), r.GetString(1)) : null;
        }
    }

    public List<Volt.Core.Analysis.GpuUser> LoadGpuUsers(long sessionId)
    {
        lock (_lock)
        {
            var list = new List<Volt.Core.Analysis.GpuUser>();
            using var cmd = Command("SELECT name, load, memory_mb FROM gpu_users WHERE session_id=$s;");
            cmd.Parameters.AddWithValue("$s", sessionId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(new(r.GetString(0), r.GetDouble(1), r.GetDouble(2)));
            return list;
        }
    }

    /// <summary>What the game and other programs did during the recording, several samples per second.</summary>
    public void AppendActivity(long sessionId, IReadOnlyList<Volt.Core.Analysis.ActivitySample> rows)
    {
        if (rows.Count == 0) return;
        lock (_lock)
        {
            using var tx = _connection.BeginTransaction();
            foreach (var r in rows)
            {
                using var cmd = Command("INSERT INTO activity VALUES($s, $o, $p, $gc, $gt, $gf, $gr, $oc, $n, $tc);", tx);
                cmd.Parameters.AddWithValue("$s", sessionId);
                cmd.Parameters.AddWithValue("$o", r.OffsetMs);
                cmd.Parameters.AddWithValue("$p", r.SpanMs);
                cmd.Parameters.AddWithValue("$gc", r.GameCpu);
                cmd.Parameters.AddWithValue("$gt", r.GameThread);
                cmd.Parameters.AddWithValue("$gf", r.GameFaults);
                cmd.Parameters.AddWithValue("$gr", r.GameReadBytes);
                cmd.Parameters.AddWithValue("$oc", r.OtherCpu);
                cmd.Parameters.AddWithValue("$n", r.TopName);
                cmd.Parameters.AddWithValue("$tc", r.TopCpu);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public List<Volt.Core.Analysis.ActivitySample> LoadActivity(long sessionId)
    {
        Newest(sessionId);
        lock (_lock)
        {
            var list = new List<Volt.Core.Analysis.ActivitySample>();
            using var cmd = Command("SELECT offset_ms, span_ms, game_cpu, game_thread, game_faults, game_read, other_cpu, top_name, top_cpu FROM activity WHERE session_id=$s ORDER BY offset_ms;");
            cmd.Parameters.AddWithValue("$s", sessionId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new(r.GetDouble(0), r.GetDouble(1), r.GetDouble(2), r.GetDouble(3), r.GetInt64(4), r.GetInt64(5), r.GetDouble(6), r.GetString(7), r.GetDouble(8)));
            return list;
        }
    }

    /// <summary>
    /// Frame statistics of a session, computed once and cached. The cache is keyed by the number of stored frames, so
    /// a session that is still growing (or got new frames) is recomputed. Returns null when there are no frames.
    /// </summary>
    public Volt.Core.Analysis.FrameStatistics? FrameStatsCached(long sessionId)
    {
        long count;
        lock (_lock)
        {
            using (var c = Command("SELECT COUNT(*) FROM present_frames WHERE session_id=$s;"))
            {
                c.Parameters.AddWithValue("$s", sessionId);
                count = (long)c.ExecuteScalar()!;
            }
            if (PackedCount(sessionId) is > 0 and var packed) count = packed;
            if (count == 0) return null;
            using var q = Command("SELECT frames, json FROM frame_stats WHERE session_id=$s;");
            q.Parameters.AddWithValue("$s", sessionId);
            using var r = q.ExecuteReader();
            if (r.Read() && r.GetInt64(0) == count)
                return System.Text.Json.JsonSerializer.Deserialize<Volt.Core.Analysis.FrameStatistics>(r.GetString(1));
        }
        var stats = Volt.Core.Analysis.FrameStats.Compute(LoadFrameTimes(sessionId));
        lock (_lock)
        {
            // It may have been deleted while its frames were counted.
            using var w = Command("INSERT OR REPLACE INTO frame_stats(session_id, frames, json) SELECT $s, $n, $j WHERE EXISTS (SELECT 1 FROM sessions WHERE id=$s);");
            w.Parameters.AddWithValue("$s", sessionId);
            w.Parameters.AddWithValue("$n", count);
            w.Parameters.AddWithValue("$j", System.Text.Json.JsonSerializer.Serialize(stats));
            w.ExecuteNonQuery();
        }
        return stats;
    }

    /// <summary>Only the frame times (ms) of a session, in order — lighter than full present rows.</summary>
    public List<double> LoadFrameTimes(long sessionId)
    {
        lock (_lock)
        {
            if (Packed(sessionId) is { } packed) return packed.Select(p => p.Frame / 1000.0).ToList();
            var list = new List<double>();
            using var cmd = Command("SELECT frame_us FROM present_frames WHERE session_id=$s ORDER BY offset_us;");
            cmd.Parameters.AddWithValue("$s", sessionId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetInt64(0) / 1000.0);
            return list;
        }
    }

    public sealed record ConfigRecord(long Id, DateTime CapturedUtc, ConfigSnapshot Snapshot);

    /// <summary>
    /// Stores the snapshot only if it differs from the last stored one; returns true when it was stored. One in which whole parts of the
    /// PC are missing is not stored: Windows did not answer, and at the next start everything would seem to have been put back in.
    /// </summary>
    public bool AddConfigIfChanged(ConfigSnapshot snapshot)
    {
        string fingerprint = Volt.Core.Analysis.ConfigHistory.Fingerprint(snapshot);
        lock (_lock)
        {
            using (var q = Command("SELECT fingerprint FROM config_history ORDER BY id DESC LIMIT 1;"))
                if (q.ExecuteScalar() is string last && (last == fingerprint || Volt.Core.Analysis.ConfigHistory.Misses(last, fingerprint))) return false;
            using var cmd = Command("INSERT INTO config_history(captured_utc, fingerprint, json) VALUES($t, $f, $j);");
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$f", fingerprint);
            cmd.Parameters.AddWithValue("$j", System.Text.Json.JsonSerializer.Serialize(snapshot));
            cmd.ExecuteNonQuery();
            return true;
        }
    }

    /// <summary>All stored configurations, oldest first.</summary>
    public List<ConfigRecord> ConfigHistory()
    {
        lock (_lock)
        {
            var list = new List<ConfigRecord>();
            using var cmd = Command("SELECT id, captured_utc, json FROM config_history ORDER BY id;");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var s = System.Text.Json.JsonSerializer.Deserialize<ConfigSnapshot>(r.GetString(2));
                if (s is not null) list.Add(new ConfigRecord(r.GetInt64(0), DateTime.Parse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), s));
            }
            return list;
        }
    }

    public sealed record FrameSession(long Id, string Name, DateTime StartedUtc, long DurationMs, string App);

    /// <summary>Normal sessions that contain recorded frames, newest first.</summary>
    public List<FrameSession> ListFrameSessions()
    {
        lock (_lock)
        {
            var list = new List<FrameSession>();
            using var cmd = Command("""
                SELECT s.id, s.name, s.started_utc, s.duration_ms, s.frames_app FROM sessions s
                WHERE s.kind<>'background' AND (EXISTS (SELECT 1 FROM present_frames p WHERE p.session_id=s.id) OR EXISTS (SELECT 1 FROM packed_frames k WHERE k.session_id=s.id AND k.started_utc=s.started_utc))
                ORDER BY s.started_utc DESC;
                """);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new FrameSession(r.GetInt64(0), r.GetString(1), DateTime.Parse(r.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    r.GetInt64(3), r.GetString(4)));
            return list;
        }
    }

    /// <summary>
    /// Average of every metric that has a role. Of several graphics cards only the busiest counts, for all its roles; of other
    /// devices with the same role the highest value.
    /// </summary>
    public Dictionary<MetricRole, double> RoleAverages(long sessionId)
    {
        var rows = new List<(MetricRole Role, string Device, double Value)>();
        lock (_lock)
        {
            using var cmd = Command(ReadingsPacked(sessionId) ? """
                SELECT m.role, m.device_key, p.average FROM metrics m JOIN packed_readings p ON p.session_id=m.session_id AND p.ordinal=m.ordinal
                WHERE m.session_id=$s AND m.role<>0;
                """ : """
                SELECT m.role, m.device_key, AVG(r.value) FROM metrics m JOIN readings r ON r.session_id=m.session_id AND r.ordinal=m.ordinal
                WHERE m.session_id=$s AND m.role<>0 AND r.status=0 GROUP BY m.ordinal;
                """);
            cmd.Parameters.AddWithValue("$s", sessionId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) if (!reader.IsDBNull(2)) rows.Add(((MetricRole)reader.GetInt32(0), reader.GetString(1), reader.GetDouble(2)));
        }
        string? card = rows.Where(r => r.Role == MetricRole.GpuLoad).OrderByDescending(r => r.Value).Select(r => r.Device).FirstOrDefault();
        return rows.Where(r => card is null || !Volt.Core.Analysis.MainGpu.IsGpuRole(r.Role) || r.Device == card).GroupBy(r => r.Role).ToDictionary(g => g.Key, g => g.Max(r => r.Value));
    }

    /// <summary>The configuration of the PC when the recording was made.</summary>
    public ConfigSnapshot? SnapshotOf(long sessionId)
    {
        lock (_lock)
        {
            using var cmd = Command("SELECT c.json FROM sessions s JOIN config_snapshots c ON c.id=s.snapshot_id WHERE s.id=$s;");
            cmd.Parameters.AddWithValue("$s", sessionId);
            return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<ConfigSnapshot>(json) : null;
        }
    }

    /// <summary>Removes frames and activity from before a moment: they belonged to another program than the recorded game.</summary>
    internal void DeleteFramesBefore(long sessionId, double offsetMs)
    {
        lock (_lock)
        {
            foreach (string sql in new[] { "DELETE FROM present_frames WHERE session_id=$s AND offset_us < $t * 1000;", "DELETE FROM activity WHERE session_id=$s AND offset_ms < $t;" })
            {
                using var cmd = Command(sql);
                cmd.Parameters.AddWithValue("$s", sessionId);
                cmd.Parameters.AddWithValue("$t", offsetMs);
                cmd.ExecuteNonQuery();
            }
        }
    }

    public void SetFramesApp(long sessionId, string app)
    {
        lock (_lock)
        {
            using var cmd = Command("UPDATE sessions SET frames_app=$a WHERE id=$id;");
            cmd.Parameters.AddWithValue("$a", app);
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.ExecuteNonQuery();
        }
    }

    public string FramesApp(long sessionId)
    {
        lock (_lock)
        {
            using var cmd = Command("SELECT frames_app FROM sessions WHERE id=$id;");
            cmd.Parameters.AddWithValue("$id", sessionId);
            return cmd.ExecuteScalar() as string ?? "";
        }
    }

    public void FinishSession(long sessionId, SessionStatus status, long durationMs)
    {
        lock (_lock)
        {
            using var cmd = Command("UPDATE sessions SET status=$st, duration_ms=$d WHERE id=$id;");
            cmd.Parameters.AddWithValue("$st", (int)status);
            cmd.Parameters.AddWithValue("$d", durationMs);
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Runs an action whose result must be on the drive when it returns; ordinary commits may wait in the caches of Windows.</summary>
    internal void Durable(Action action)
    {
        lock (_lock)
        {
            Execute("PRAGMA synchronous=FULL;");
            try { action(); }
            finally { Execute("PRAGMA synchronous=NORMAL;"); }
        }
    }

    // ---- recordings under way ----
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, Action> _writers = new();
    internal string DirectoryPath => Path.GetDirectoryName(FilePath)!;
    /// <summary>A recording announces how to store what it still holds; readers then see it up to the present moment.</summary>
    internal void Attach(long session, Action flush) => _writers[session] = flush;
    internal void Detach(long session) => _writers.TryRemove(session, out _);
    private void Newest(long session) { if (_writers.TryGetValue(session, out var flush)) flush(); }

    private long Largest(string column, string table, long session)
    {
        using var cmd = Command($"SELECT COALESCE(MAX({column}), -1) FROM {table} WHERE session_id=$s;");
        cmd.Parameters.AddWithValue("$s", session);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Adds what the crash log holds beyond the database. False when the recording belongs to a running Volt.</summary>
    private bool Replay(long session)
    {
        string path = CrashLog.PathFor(DirectoryPath, session);
        if (!File.Exists(path) || !CrashLog.IsOurs(path)) return true;
        try
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                // The database may have stored a part, or everything, just before the end.
                long seq = Largest("seq", "frames", session), present = Largest("offset_us", "present_frames", session);
                long activity = Largest("CAST(offset_ms * 1000 AS INTEGER)", "activity", session);
                foreach (var b in CrashLog.Read(file))
                {
                    int skip = (int)Math.Clamp(seq + 1 - b.FirstSeq, 0, b.Frames.Count);
                    AppendPresentFrames(session, b.Presents.Where(p => (long)(p.OffsetMs * 1000) > present).ToList());
                    AppendActivity(session, b.Activity.Where(a => (long)(a.OffsetMs * 1000) > activity).ToList());
                    AppendFrames(session, b.FirstSeq + skip, b.Frames.Skip(skip).ToList(), b.OffsetBase);
                }
            }
            // A PC that went down once often does so again soon: only when this is really on the drive may the other copy go.
            // Not by "Durable" with some small change: SQLite notices that a value stays the same and writes nothing at all.
            Execute("PRAGMA wal_checkpoint(FULL);");
            File.Delete(path);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        return true;
    }

    /// <summary>
    /// Sessions still marked as recording belong to a run that never finished. Their stored batches are kept
    /// and the session is marked interrupted.
    /// </summary>
    public int RecoverInterrupted()
    {
        if (InMemory) return 0; // the logs on the drive belong to the real database, which will ask for them
        lock (_lock)
        {
            var open = new List<long>();
            using (var q = Command("SELECT id FROM sessions WHERE status=$recording;"))
            {
                q.Parameters.AddWithValue("$recording", (int)SessionStatus.Recording);
                using var reader = q.ExecuteReader();
                while (reader.Read()) open.Add(reader.GetInt64(0));
            }
            int interrupted = 0;
            foreach (long id in open.Where(Replay))
            {
                using var cmd = Command("UPDATE sessions SET status=$interrupted, duration_ms=COALESCE((SELECT MAX(offset_ms) FROM frames WHERE frames.session_id=sessions.id), 0) WHERE id=$id;");
                cmd.Parameters.AddWithValue("$interrupted", (int)SessionStatus.Interrupted);
                cmd.Parameters.AddWithValue("$id", id);
                interrupted += cmd.ExecuteNonQuery();
            }
            // A recording that stopped because it could not be stored any more: its last minute is still in the log.
            foreach (string log in Directory.EnumerateFiles(DirectoryPath, "recording-*.log").Where(CrashLog.IsOurs).ToList())
            {
                if (!long.TryParse(Path.GetFileNameWithoutExtension(log)["recording-".Length..], out long id) || open.Contains(id)) continue;
                using (var exists = Command("SELECT COUNT(*) FROM sessions WHERE id=$id;"))
                {
                    exists.Parameters.AddWithValue("$id", id);
                    if ((long)exists.ExecuteScalar()! == 0) continue;
                }
                if (!Replay(id)) continue;
                using var length = Command("UPDATE sessions SET duration_ms=MAX(duration_ms, COALESCE((SELECT MAX(offset_ms) FROM frames WHERE frames.session_id=sessions.id), 0)) WHERE id=$id;");
                length.Parameters.AddWithValue("$id", id);
                length.ExecuteNonQuery();
            }
            // Logs whose recording no longer exists; one in use cannot be deleted.
            foreach (string rest in Directory.EnumerateFiles(DirectoryPath, "recording-*.log").Where(CrashLog.IsOurs).ToList())
                try { File.Delete(rest); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return interrupted;
        }
    }

    /// <summary>
    /// Ids of background sessions and their status (for recovery after a crash). Abandoned ones are first completed from
    /// their crash log; the one of a Volt that is still running is left out.
    /// </summary>
    public List<(long Id, SessionStatus Status)> BackgroundSessions()
    {
        lock (_lock)
        {
            var list = new List<(long, SessionStatus)>();
            using (var cmd = Command("SELECT id, status FROM sessions WHERE kind='background';"))
            using (var reader = cmd.ExecuteReader())
                while (reader.Read()) list.Add((reader.GetInt64(0), (SessionStatus)reader.GetInt32(1)));
            list.RemoveAll(s => !Replay(s.Item1));
            return list;
        }
    }

    /// <summary>Turns a background session into a normal one, e.g. the minutes before a crash.</summary>
    public void PromoteToManual(long sessionId, string name)
    {
        lock (_lock)
        {
            using var cmd = Command("UPDATE sessions SET kind='manual', name=$n WHERE id=$id;");
            cmd.Parameters.AddWithValue("$n", name);
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Deletes frames and readings older than <paramref name="keepFromOffsetMs"/>; used by the rolling recording.</summary>
    public int TrimBefore(long sessionId, long keepFromOffsetMs)
    {
        lock (_lock)
        {
            using var tx = _connection.BeginTransaction();
            int maxSeq;
            using (var q = Command("SELECT COALESCE(MAX(seq), -1) FROM frames WHERE session_id=$s AND offset_ms < $o;", tx))
            {
                q.Parameters.AddWithValue("$s", sessionId);
                q.Parameters.AddWithValue("$o", keepFromOffsetMs);
                maxSeq = Convert.ToInt32(q.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            if (maxSeq < 0) { tx.Commit(); return 0; }
            int removed;
            using (var cmd = Command("DELETE FROM readings WHERE session_id=$s AND seq <= $q;", tx))
            {
                cmd.Parameters.AddWithValue("$s", sessionId);
                cmd.Parameters.AddWithValue("$q", maxSeq);
                cmd.ExecuteNonQuery();
            }
            using (var cmd = Command("DELETE FROM frames WHERE session_id=$s AND seq <= $q;", tx))
            {
                cmd.Parameters.AddWithValue("$s", sessionId);
                cmd.Parameters.AddWithValue("$q", maxSeq);
                removed = cmd.ExecuteNonQuery();
            }
            using (var cmd = Command("DELETE FROM events WHERE session_id=$s AND end_ms < $o;", tx))
            {
                cmd.Parameters.AddWithValue("$s", sessionId);
                cmd.Parameters.AddWithValue("$o", keepFromOffsetMs);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            return removed;
        }
    }

    public void AddEvent(long sessionId, SessionEvent ev)
    {
        lock (_lock)
        {
            using var tx = _connection.BeginTransaction();
            InsertEvent(sessionId, ev, tx);
            tx.Commit();
        }
    }

    /// <summary>Replaces rule and system events of a session; user markers are kept.</summary>
    public void SaveAnalysis(long sessionId, IEnumerable<SessionEvent> events, IEnumerable<RuleCheck> checks)
    {
        lock (_lock)
        {
            using var tx = _connection.BeginTransaction();
            using (var del = Command("DELETE FROM events WHERE session_id=$s AND kind<>$marker;", tx))
            {
                del.Parameters.AddWithValue("$s", sessionId);
                del.Parameters.AddWithValue("$marker", (int)EventKind.Marker);
                del.ExecuteNonQuery();
            }
            foreach (var ev in events.Where(e => e.Kind != EventKind.Marker)) InsertEvent(sessionId, ev, tx);
            using (var cmd = Command("UPDATE sessions SET checks_json=$c WHERE id=$s;", tx))
            {
                cmd.Parameters.AddWithValue("$c", JsonSerializer.Serialize(checks.ToList()));
                cmd.Parameters.AddWithValue("$s", sessionId);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    private void InsertEvent(long sessionId, SessionEvent ev, SqliteTransaction tx)
    {
        using var cmd = Command("""
            INSERT INTO events(session_id, kind, rule_id, rule_version, severity, device_key, metric_key, start_ms, end_ms, facts_json)
            VALUES($s, $k, $r, $rv, $sev, $d, $m, $a, $b, $f);
            """, tx);
        cmd.Parameters.AddWithValue("$s", sessionId);
        cmd.Parameters.AddWithValue("$k", (int)ev.Kind);
        cmd.Parameters.AddWithValue("$r", ev.RuleId);
        cmd.Parameters.AddWithValue("$rv", ev.RuleVersion);
        cmd.Parameters.AddWithValue("$sev", (int)ev.Severity);
        cmd.Parameters.AddWithValue("$d", (object?)ev.DeviceKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$m", (object?)ev.MetricKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$a", ev.StartMs);
        cmd.Parameters.AddWithValue("$b", ev.EndMs);
        cmd.Parameters.AddWithValue("$f", JsonSerializer.Serialize(ev.Facts));
        cmd.ExecuteNonQuery();
    }

    public void UpdateMeta(long sessionId, string name, string note)
    {
        lock (_lock)
        {
            using var cmd = Command("UPDATE sessions SET name=$n, note=$note WHERE id=$id;");
            cmd.Parameters.AddWithValue("$n", name);
            cmd.Parameters.AddWithValue("$note", note);
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Normal sessions that started before <paramref name="olderThanUtc"/> (background sessions are excluded).</summary>
    public List<long> SessionsOlderThan(DateTime olderThanUtc) =>
        ListSessions().Where(s => s.StartedUtc < olderThanUtc && s.Status != SessionStatus.Recording).Select(s => s.Id).ToList();

    /// <summary>Rebuilds the file to return free pages to the disk. Can take a while on a large database.</summary>
    public void Compact()
    {
        lock (_lock) Execute("VACUUM;");
    }

    public void DeleteSession(long sessionId)
    {
        lock (_lock)
        {
            using (var tx = _connection.BeginTransaction())
            {
                foreach (string table in new[] { "readings", "frames", "events", "metrics", "devices", "present_frames", "packed_frames", "packed_readings", "frame_stats", "activity", "freezes", "gpu_users", "wrong_cards" })
                {
                    using var cmd = Command($"DELETE FROM {table} WHERE session_id=$s;", tx);
                    cmd.Parameters.AddWithValue("$s", sessionId);
                    cmd.ExecuteNonQuery();
                }
                object? snapshotId;
                using (var cmd = Command("SELECT snapshot_id FROM sessions WHERE id=$s;", tx))
                {
                    cmd.Parameters.AddWithValue("$s", sessionId);
                    snapshotId = cmd.ExecuteScalar();
                }
                // The snapshot row is referenced by the session, so the session goes first.
                using (var cmd = Command("DELETE FROM sessions WHERE id=$s;", tx))
                {
                    cmd.Parameters.AddWithValue("$s", sessionId);
                    cmd.ExecuteNonQuery();
                }
                if (snapshotId is long snapshot)
                {
                    using var cmd = Command("DELETE FROM config_snapshots WHERE id=$id;", tx);
                    cmd.Parameters.AddWithValue("$id", snapshot);
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            Execute("PRAGMA incremental_vacuum;");
        }
    }

    /// <summary>Stores a complete session, for example an imported trace. Returns the new id.</summary>
    public long ImportSession(SessionData data)
    {
        var info = data.Info;
        long id = CreateSession(info, data.Devices, data.Series.Select(s => s.Metric).ToList());

        var cursor = new int[data.Series.Count];
        var batch = new List<Frame>(512);
        int firstSeq = 0;
        var readings = new List<Reading>();
        for (int f = 0; f < data.FrameOffsetsMs.Length; f++)
        {
            long t = data.FrameOffsetsMs[f];
            readings.Clear();
            for (int s = 0; s < data.Series.Count; s++)
            {
                var series = data.Series[s];
                while (cursor[s] < series.Count && series.T[cursor[s]] < t) cursor[s]++;
                if (cursor[s] < series.Count && series.T[cursor[s]] == t)
                    readings.Add(new Reading(s, series.V[cursor[s]], series.S[cursor[s]]));
            }
            batch.Add(new Frame
            {
                Utc = DateTimeOffset.FromUnixTimeMilliseconds(data.FrameUtcMs[f]).UtcDateTime,
                OffsetMs = t,
                Readings = readings.ToArray(),
            });
            if (batch.Count == 512)
            {
                AppendFrames(id, firstSeq, batch);
                firstSeq += batch.Count;
                batch.Clear();
            }
        }
        AppendFrames(id, firstSeq, batch);
        FinishSession(id, info.Status == SessionStatus.Recording ? SessionStatus.Completed : info.Status, info.DurationMs);
        foreach (var marker in data.Events.Where(e => e.Kind == EventKind.Marker)) AddEvent(id, marker);
        SaveAnalysis(id, data.Events, data.Checks);
        return id;
    }

    // ---- reading ------------------------------------------------------------------------------------------------

    public List<SessionInfo> ListSessions()
    {
        lock (_lock)
        {
            var list = new List<SessionInfo>();
            using var cmd = Command("""
                SELECT s.id, s.name, s.started_utc, s.duration_ms, s.period_ms, s.note, s.status, s.app_version, c.json,
                       (SELECT COUNT(*) FROM events e WHERE e.session_id=s.id AND e.kind<>1)
                FROM sessions s LEFT JOIN config_snapshots c ON c.id=s.snapshot_id
                WHERE s.kind<>'background'
                ORDER BY s.started_utc DESC, s.id DESC;
                """);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) list.Add(ReadInfo(reader));
            return list;
        }
    }

    private static SessionInfo ReadInfo(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        Name = reader.GetString(1),
        StartedUtc = DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        DurationMs = reader.GetInt64(3),
        PeriodMs = reader.GetInt32(4),
        Note = reader.GetString(5),
        Status = (SessionStatus)reader.GetInt32(6),
        AppVersion = reader.GetString(7),
        Snapshot = reader.IsDBNull(8) ? null : JsonSerializer.Deserialize<ConfigSnapshot>(reader.GetString(8)),
        EventCount = reader.GetInt32(9),
    };

    public SessionData? LoadSession(long sessionId)
    {
        Newest(sessionId);
        lock (_lock)
        {
            SessionInfo info;
            string checksJson;
            using (var cmd = Command("""
                SELECT s.id, s.name, s.started_utc, s.duration_ms, s.period_ms, s.note, s.status, s.app_version, c.json,
                       (SELECT COUNT(*) FROM events e WHERE e.session_id=s.id AND e.kind<>1), s.checks_json
                FROM sessions s LEFT JOIN config_snapshots c ON c.id=s.snapshot_id WHERE s.id=$id;
                """))
            {
                cmd.Parameters.AddWithValue("$id", sessionId);
                using var reader = cmd.ExecuteReader();
                if (!reader.Read()) return null;
                info = ReadInfo(reader);
                checksJson = reader.GetString(10);
            }

            var devices = new List<DeviceInfo>();
            using (var cmd = Command("SELECT device_key, kind, name FROM devices WHERE session_id=$id;"))
            {
                cmd.Parameters.AddWithValue("$id", sessionId);
                using var reader = cmd.ExecuteReader();
                while (reader.Read()) devices.Add(new DeviceInfo(reader.GetString(0), (DeviceKind)reader.GetInt32(1), reader.GetString(2)));
            }

            var metrics = new List<MetricInfo>();
            using (var cmd = Command("SELECT metric_key, device_key, name, kind, unit, source, role, interval_s FROM metrics WHERE session_id=$id ORDER BY ordinal;"))
            {
                cmd.Parameters.AddWithValue("$id", sessionId);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    metrics.Add(new MetricInfo(reader.GetString(0), reader.GetString(1), reader.GetString(2), (MetricKind)reader.GetInt32(3),
                        reader.GetString(4), reader.GetString(5), (MetricRole)reader.GetInt32(6), reader.GetInt32(7)));
            }
            // Devices are stored without order; show them in the order their metrics were registered.
            devices = devices.OrderBy(d => { int i = metrics.FindIndex(m => m.DeviceKey == d.Key); return i < 0 ? int.MaxValue : i; }).ToList();

            var offsets = new List<long>();
            var utc = new List<long>();
            var seqIndex = new Dictionary<int, int>();
            using (var cmd = Command("SELECT seq, utc_ms, offset_ms FROM frames WHERE session_id=$id ORDER BY seq;"))
            {
                cmd.Parameters.AddWithValue("$id", sessionId);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    seqIndex[reader.GetInt32(0)] = offsets.Count;
                    utc.Add(reader.GetInt64(1));
                    offsets.Add(reader.GetInt64(2));
                }
            }

            var t = metrics.Select(_ => new List<long>()).ToArray();
            var v = metrics.Select(_ => new List<double>()).ToArray();
            var st = metrics.Select(_ => new List<SampleStatus>()).ToArray();
            void Reading(int ordinal, int stored, double? value, SampleStatus status)
            {
                if ((uint)ordinal >= (uint)metrics.Count || !seqIndex.TryGetValue(stored, out int seq)) return;
                bool hasValue = value is not null && status == SampleStatus.Ok;
                t[ordinal].Add(offsets[seq]);
                v[ordinal].Add(hasValue ? value!.Value : double.NaN);
                st[ordinal].Add(hasValue ? SampleStatus.Ok : status == SampleStatus.Ok ? SampleStatus.ReadError : status);
            }
            bool packed = ReadingsPacked(sessionId);
            using (var cmd = Command(packed ? "SELECT ordinal, readings, data FROM packed_readings WHERE session_id=$id ORDER BY ordinal;" : "SELECT ordinal, seq, value, status FROM readings WHERE session_id=$id ORDER BY ordinal, seq;"))
            {
                cmd.Parameters.AddWithValue("$id", sessionId);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    int ordinal = reader.GetInt32(0);
                    if (packed) foreach (var r in ReadingPacker.Unpack((byte[])reader.GetValue(2), reader.GetInt32(1))) Reading(ordinal, r.Seq, r.Value, (SampleStatus)r.Status);
                    else Reading(ordinal, reader.GetInt32(1), reader.IsDBNull(2) ? null : reader.GetDouble(2), (SampleStatus)reader.GetInt32(3));
                }
            }

            var events = new List<SessionEvent>();
            using (var cmd = Command("SELECT kind, rule_id, rule_version, severity, device_key, metric_key, start_ms, end_ms, facts_json FROM events WHERE session_id=$id ORDER BY start_ms, id;"))
            {
                cmd.Parameters.AddWithValue("$id", sessionId);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    events.Add(new SessionEvent
                    {
                        Kind = (EventKind)reader.GetInt32(0), RuleId = reader.GetString(1), RuleVersion = reader.GetInt32(2),
                        Severity = (Severity)reader.GetInt32(3),
                        DeviceKey = reader.IsDBNull(4) ? null : reader.GetString(4),
                        MetricKey = reader.IsDBNull(5) ? null : reader.GetString(5),
                        StartMs = reader.GetInt64(6), EndMs = reader.GetInt64(7),
                        Facts = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(8)) ?? [],
                    });
                }
            }

            return new SessionData
            {
                Info = info,
                Devices = devices,
                Series = metrics.Select((m, i) => new Series { Metric = m, T = t[i].ToArray(), V = v[i].ToArray(), S = st[i].ToArray() }).ToList(),
                FrameOffsetsMs = offsets.ToArray(),
                FrameUtcMs = utc.ToArray(),
                Events = events,
                Checks = JsonSerializer.Deserialize<List<RuleCheck>>(checksJson) ?? [],
            };
        }
    }

    // ---- benchmark and stress results ---------------------------------------------------------------------------

    public sealed record TestRun(long Id, string Kind, DateTime StartedUtc, string Summary, string Json);

    /// <summary>The same, and on the drive when it returns.</summary>
    public void SaveRunDurable(string kind, DateTime startedUtc, string summary, string json) => Durable(() => SaveRun(kind, startedUtc, summary, json));

    /// <summary>Damaged pages were met while a result was stored. Most callers go on without their history, so it is told here.</summary>
    public event Action<Exception>? Damaged;

    public long SaveRun(string kind, DateTime startedUtc, string summary, string json)
    {
        try { return InsertRun(kind, startedUtc, summary, json); }
        catch (SqliteException ex) when (IsDamage(ex)) { Damaged?.Invoke(ex); throw; }
    }

    private long InsertRun(string kind, DateTime startedUtc, string summary, string json)
    {
        lock (_lock)
        {
            using var cmd = Command("INSERT INTO test_runs(kind, started_utc, summary, json) VALUES($k, $s, $sum, $j); SELECT last_insert_rowid();");
            cmd.Parameters.AddWithValue("$k", kind);
            cmd.Parameters.AddWithValue("$s", startedUtc.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$sum", summary);
            cmd.Parameters.AddWithValue("$j", json);
            return (long)cmd.ExecuteScalar()!;
        }
    }

    public List<TestRun> ListRuns(string kind)
    {
        lock (_lock)
        {
            var list = new List<TestRun>();
            using var cmd = Command("SELECT id, kind, started_utc, summary, json FROM test_runs WHERE kind=$k ORDER BY started_utc DESC, id DESC;");
            cmd.Parameters.AddWithValue("$k", kind);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                list.Add(new TestRun(reader.GetInt64(0), reader.GetString(1),
                    DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), reader.GetString(3), reader.GetString(4)));
            return list;
        }
    }

    public void DeleteRun(long id)
    {
        lock (_lock)
        {
            using var cmd = Command("DELETE FROM test_runs WHERE id=$id;");
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Size of the database with its write-ahead log, in bytes.</summary>
    public long SizeBytes()
    {
        long total = 0;
        foreach (string path in new[] { FilePath, FilePath + "-wal", FilePath + "-shm" })
        {
            try { if (File.Exists(path)) total += new FileInfo(path).Length; }
            catch (IOException) { /* being rotated */ }
        }
        return total;
    }

    // ---- helpers ------------------------------------------------------------------------------------------------

    private SqliteCommand Command(string sql, SqliteTransaction? tx = null)
    {
        var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        return cmd;
    }

    private void Execute(string sql, SqliteTransaction? tx = null)
    {
        using var cmd = Command(sql, tx);
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        // Only the process that wrote the marker removes it (a report run next to the app must not).
        if (_marker is not null)
        {
            try { if (File.ReadAllText(_marker).Trim() == Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)) File.Delete(_marker); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        lock (_lock)
        {
            try { Execute("PRAGMA wal_checkpoint(TRUNCATE);"); }
            catch (SqliteException) { /* closing anyway */ }
            _connection.Dispose();
        }
    }
}

/// <summary>The database was written by a version of Volt that this one is too old for.</summary>
public sealed class NewerDatabaseException(string message) : InvalidOperationException(message);
