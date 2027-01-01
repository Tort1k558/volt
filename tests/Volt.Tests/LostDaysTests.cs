using System.Globalization;
using System.IO;
using Volt.Desktop.ViewModels;
using Volt.Windows.Recovery;

namespace Volt.Tests;

public class LostDaysTests
{
    private static LostFile Photo(string name, DateTime? local) => new() { Name = name, Folder = "DCIM", Size = 1 << 20, State = LostState.Whole, Source = LostSource.FileTable, ModifiedUtc = local?.ToUniversalTime() };
    private static DateTime At(int year, int month, int day, int hour = 12) => new(year, month, day, hour, 0, 0, DateTimeKind.Local);

    [Fact]
    public void Few_days_are_listed_at_once_the_latest_first()
    {
        var (days, files) = LostDays.Open([Photo("b", At(2026, 7, 18, 23)), Photo("a", At(2026, 7, 18, 0)), Photo("c", At(2026, 9, 1)), Photo("x", null)], "");
        Assert.Equal(["2026-09-01", "2026-07-18", LostFolders.Unknown], days.Select(d => d.Path));
        Assert.Equal(["a", "b"], days[1].Files.Select(f => f.Name)); // the day of the user and not of Greenwich, by time
        Assert.Empty(files);
    }

    [Fact]
    public void Years_of_photos_begin_with_the_months()
    {
        var all = Enumerable.Range(0, 400).Select(i => Photo($"{i}", At(2025, 1, 1).AddDays(i))).Append(Photo("x", null)).ToList();
        var (months, _) = LostDays.Open(all, "");
        Assert.Equal(15, months.Count); // 14 months and those without a date
        Assert.Equal(all.Count, months.Sum(m => m.Files.Count));
        var (days, _) = LostDays.Open(all, "2025-07");
        Assert.Equal(31, days.Count);
        Assert.Equal("2025-07-31", days[0].Path);
        Assert.Single(LostDays.Open(all, "2025-07-18").Files);
        Assert.Equal("x", Assert.Single(LostDays.Open(all, LostFolders.Unknown).Files).Name);
        Assert.Empty(LostDays.Open(all, "2031-01-01").Files);
    }

    [Theory]
    [InlineData("ru", "2026-07", "июль 2026")]
    [InlineData("ru", "2026-07-18", "18 июл")]
    [InlineData("en", "2026-07-18", "Jul 18, 2026")]
    public void Days_are_called_as_people_call_them(string language, string path, string part) => Assert.Contains(part, LostDays.Title(path, CultureInfo.GetCultureInfo(language == "en" ? "en-US" : "ru-RU")));

    private static async Task Until(Func<bool> done) { for (int i = 0; i < 400 && !done(); i++) await Task.Delay(25); Assert.True(done()); }

    [Fact]
    public async Task A_day_is_opened_left_and_forgotten_in_another_order()
    {
        var page = new RecoveryViewModel(null!);
        await page.ShowListAsync("days", [Photo("a.jpg", At(2026, 7, 18)), Photo("b.jpg", At(2026, 7, 18, 13)), Photo("c.jpg", At(2026, 9, 1))]);
        Assert.Equal(2, page.Rows.Count);
        Assert.All(page.Rows, r => Assert.True(r is { IsFolder: true, IsPhoto: true })); // a photo of the day stands beside its date
        page.EnterCommand.Execute(page.Rows[1]);
        await Until(() => page.Rows is [{ IsFolder: false }, { IsFolder: false }]);
        Assert.True(page.CanGoUp && page.PathText.Contains("2026"));
        page.UpCommand.Execute(null);
        await Until(() => page.Rows is [{ IsFolder: true }, { IsFolder: true }]);
        page.EnterCommand.Execute(page.Rows[1]);
        await Until(() => !page.Rows[0].IsFolder);
        page.Order = 0; // by folder: the day is no folder
        await Until(() => page.Rows is [{ IsFolder: true, Name: "DCIM" }]);
        Assert.False(page.CanGoUp);
    }

    /// <summary>Found while the page was walked: nobody warned when unsaved documents were written over the deleted files.</summary>
    [Fact]
    public async Task Unsaved_documents_are_not_written_to_the_chosen_drive_without_a_question()
    {
        using var dir = new TempDir();
        string source = Path.Combine(dir.Path, "source.txt"), target = Directory.CreateDirectory(Path.Combine(dir.Path, "target")).FullName;
        File.WriteAllText(source, "text");
        var page = new RecoveryViewModel(null!) { Drive = new(Path.GetPathRoot(target)!, "", "NTFS", "hdd") };
        page.ShowDrafts([new Draft(source, "letter.txt", DateTime.UtcNow, 4)]);
        int asked = 0;
        page.Sure = _ => { asked++; return false; };
        await page.SaveDraftsAsync(target);
        Assert.Equal((1, 0), (asked, Directory.GetFiles(target).Length));
        page.Sure = _ => { asked++; return true; };
        await page.SaveDraftsAsync(target);
        Assert.Equal((2, 1), (asked, Directory.GetFiles(target).Length));
        // The copy of a drive in a file is nothing that could be overwritten by it.
        File.Delete(Path.Combine(target, "letter.txt"));
        page.Drive = new(source, "", "", "image");
        await page.SaveDraftsAsync(target);
        Assert.Equal((2, 1), (asked, Directory.GetFiles(target).Length));
    }
}
