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
}
