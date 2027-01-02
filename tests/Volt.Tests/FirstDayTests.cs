using Microsoft.Data.Sqlite;
using Volt.Core.Model;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Storage;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>The first start, and starts with damaged files.</summary>
public class FirstDayTests
{
    /// <summary>Windows asked for administrator rights before there was any window of Volt, and after a "no" again at every start.</summary>
    [Fact]
    public void Only_the_first_start_leaves_the_question_to_the_window()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "settings.json");
        var first = AppSettings.Load(file);
        Assert.Equal((true, false), (first.AskAdmin, first.WantsAdmin));
        first.Save(file);
        Assert.True(AppSettings.Load(file).AskAdmin); // not answered yet
        (first.AskAdmin, first.AlwaysAdmin) = (false, false);
        first.Save(file);
        Assert.Equal((false, false), (AppSettings.Load(file).AskAdmin, AppSettings.Load(file).WantsAdmin));
    }

    /// <summary>Two questions in a row stood before the problem somebody came with.</summary>
    [Fact]
    public void Updates_are_asked_about_on_a_later_day()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "settings.json");
        var now = DateTime.UtcNow;
        var first = AppSettings.Load(file);
        Assert.False(AppSettings.KnowsVolt(first.FirstUsedUtc, now));
        first.Save(file);
        Assert.Equal(first.FirstUsedUtc, AppSettings.Load(file).FirstUsedUtc); // the restart with more rights is no second day
        Assert.True(AppSettings.KnowsVolt(first.FirstUsedUtc, now.AddDays(1)));
        Assert.True(AppSettings.KnowsVolt(null, now)); // settings of older versions
        Assert.True(AppSettings.KnowsVolt(now.AddYears(1), now)); // the clock was wrong then
    }

    [Theory]
    [InlineData("en", "Yes:", "No:")]
    [InlineData("ru", "Да:", "Нет:")]
    public void Every_question_says_what_yes_gives_and_what_works_after_no(string language, string yes, string no)
    {
        var t = Volt.Core.Localization.Localizer.Load(language);
        foreach (string key in new[] { "admin.ask.text", "update.ask.text" }) Assert.Equal([yes, no], t[key].Split('\n').Select(l => l.Split(' ')[0]));
    }

    /// <summary>"Play for ten minutes, it records by itself" was said to people whose recording would have had no frames.</summary>
    [Fact]
    public void Nobody_is_sent_to_play_for_nothing()
    {
        var trouble = new TroubleViewModel(null!);
        trouble.ShowNoGame(auto: true, frames: false);
        Assert.Equal(Volt.Desktop.Infrastructure.Loc.T("trouble.game.rights.step"), trouble.Answer.Step);
        Assert.Equal(Volt.Desktop.Infrastructure.Loc.T("overview.restartAdmin"), trouble.Answer.Main!.Title);
        trouble.ShowNoGame(auto: true, frames: true);
        Assert.Equal(Volt.Desktop.Infrastructure.Loc.T("trouble.game.none.step"), trouble.Answer.Step);
    }

    [Fact]
    public void The_problem_stands_before_every_question()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        string home = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Volt.Desktop", "Views", "OverviewView.xaml"));
        int problem = home.IndexOf("trouble.title", StringComparison.Ordinal);
        Assert.True(problem > 0 && problem < home.IndexOf("admin.ask}", StringComparison.Ordinal) && problem < home.IndexOf("update.ask}", StringComparison.Ordinal));
    }

    [Fact]
    public void Nothing_changes_for_those_who_have_volt_already()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(file, """{"AlwaysAdmin":true,"BackgroundMinutes":45}""");
        Assert.Equal((false, true), (AppSettings.Load(file).AskAdmin, AppSettings.Load(file).WantsAdmin));
    }

    [Fact]
    public void Nothing_in_the_settings_is_null()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(file, """{"CustomAlerts":null,"Favorites":null,"GameProfiles":null,"PingHost":null,"DataDirectory":null,"OverlayItems":null,"BackgroundMinutes":-5,"PeriodMs":500}""");
        var s = AppSettings.Load(file);
        Assert.Empty(s.CustomAlerts);
        Assert.Empty(s.Favorites);
        Assert.Empty(s.GameProfiles);
        Assert.Equal(("", "", 30, 500), (s.PingHost, s.DataDirectory, s.BackgroundMinutes, s.PeriodMs));
        Assert.Null(s.OverlayItems); // here it has a meaning
    }

    /// <summary>Damaged pages, but Volt had ended properly: nobody looked, nothing was recorded, and nothing was said.</summary>
    [Fact]
    public void Damage_that_shows_up_while_running_is_repaired_at_the_next_start()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, VoltDatabase.FileName);
        using (var db = VoltDatabase.OpenOrRecover(dir.Path, out _))
            for (int i = 0; i < 40; i++) db.SaveRun("test", DateTime.UtcNow, new string('x', 3000), "{}");
        using (var s = new FileStream(file, FileMode.Open)) { s.Position = s.Length / 2; s.Write(new byte[s.Length - s.Position]); }
        using (var db = VoltDatabase.OpenOrRecover(dir.Path, out string? moved))
        {
            Assert.Null(moved); // as before: a file is not read through at every start
            db.CheckAtNextStart();
        }
        using (VoltDatabase.OpenOrRecover(dir.Path, out string? moved)) Assert.True(File.Exists(moved));
        using (VoltDatabase.OpenOrRecover(dir.Path, out string? moved)) Assert.Null(moved);
    }

    [Theory]
    [InlineData(11, true)]
    [InlineData(26, true)]
    [InlineData(5, false)] // busy
    [InlineData(13, false)] // full
    public void Only_damaged_pages_count_as_damage(int code, bool damage) => Assert.Equal(damage, VoltDatabase.IsDamage(new SqliteException("", code)));

    /// <summary>Found in a review: each of the two cards showed the notes of both.</summary>
    [Fact]
    public void Two_equal_graphics_cards_keep_their_own_notes()
    {
        List<GpuInfo> cards = [new() { Name = "Card", DeviceId = "a" }, new() { Name = "Other", DeviceId = "b" }, new() { Name = "Card", DeviceId = "c" }];
        Assert.Equal(["Card (1)", "Other", "Card (2)"], HealthCheck.CardNames(cards));
        var items = HealthCheck.CardLinks(cards, id => id switch { "a" => new(4, 4, 16, 16), "c" => new(4, 4, 4, 16), _ => null }).ToList();
        Assert.Equal(HealthLevel.Ok, Assert.Single(PartNotes.For("gpu:Card (1)", items)).Level);
        Assert.Equal(HealthLevel.Warning, Assert.Single(PartNotes.For("gpu:Card (2)", items)).Level);
        Assert.Empty(PartNotes.For("gpu:Other", items));
        // The number of the device may hold a serial number: it stays out of recordings and reports.
        Assert.DoesNotContain("DeviceId", System.Text.Json.JsonSerializer.Serialize(cards[0]), StringComparison.Ordinal);
    }

    /// <summary>Found in a review: with the background recording off, damage was never told and the file never set aside.</summary>
    [Fact]
    public void Damage_met_by_a_recording_is_looked_at_by_the_next_start()
    {
        using var dir = new TempDir();
        using (var db = VoltDatabase.OpenOrRecover(dir.Path, out _)) db.SaveRun("test", DateTime.UtcNow, "", "{}");
        Damage(Path.Combine(dir.Path, VoltDatabase.FileName), "sessions");
        using (var db = VoltDatabase.OpenOrRecover(dir.Path, out string? moved))
        {
            Assert.Null(moved);
            var watch = new DamageWatch(db.CheckAtNextStart);
            Assert.False(watch.Notice(new IOException()));
            var error = Assert.ThrowsAny<Exception>(() => db.CreateSession(new SessionInfo { Name = "x", StartedUtc = DateTime.UtcNow }, [], []));
            Assert.True(watch.Notice(error));
            Assert.False(watch.Notice(error)); // told once
            Assert.True(watch.Found);
        }
        using (VoltDatabase.OpenOrRecover(dir.Path, out string? moved)) Assert.True(File.Exists(moved));
    }

    /// <summary>Benchmarks, memory tests and others go on without their history when it cannot be stored, and said nothing.</summary>
    [Fact]
    public void Damage_met_by_storing_a_result_is_told()
    {
        using var dir = new TempDir();
        using (VoltDatabase.OpenOrRecover(dir.Path, out _)) { }
        Damage(Path.Combine(dir.Path, VoltDatabase.FileName), "test_runs");
        using var db = VoltDatabase.OpenOrRecover(dir.Path, out _);
        Exception? told = null;
        db.Damaged += ex => told = ex;
        Assert.ThrowsAny<SqliteException>(() => db.SaveRun("test", DateTime.UtcNow, "", "{}"));
        Assert.True(told is not null && VoltDatabase.IsDamage(told));
    }

    /// <summary>Overwrites the first page of a table.</summary>
    private static void Damage(string file, string table)
    {
        long page;
        using (var c = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);"; cmd.ExecuteNonQuery();
            cmd.CommandText = $"SELECT rootpage FROM sqlite_master WHERE name='{table}';"; page = (long)cmd.ExecuteScalar()!;
        }
        using var s = new FileStream(file, FileMode.Open);
        s.Position = (page - 1) * 4096;
        s.Write(Enumerable.Repeat((byte)0xFF, 4096).ToArray());
    }

    /// <summary>Found in a review: Volt said that the drive of the chosen folder was not connected, and recorded somewhere else.</summary>
    [Fact]
    public void Recordings_of_a_newer_volt_in_a_chosen_folder_are_not_a_missing_drive()
    {
        using var dir = new TempDir();
        using (VoltDatabase.Open(dir.Path)) { }
        using (var c = new SqliteConnection($"Data Source={Path.Combine(dir.Path, VoltDatabase.FileName)};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO schema_migrations(version, applied_utc) VALUES(9999, 'x'); PRAGMA user_version=9999;";
            cmd.ExecuteNonQuery();
        }
        var settings = new AppSettings { DataDirectory = dir.Path };
        Assert.Throws<NewerDatabaseException>(() => AppServices.OpenDatabase(settings));
        Assert.False(settings.FolderMissing);
    }
}
