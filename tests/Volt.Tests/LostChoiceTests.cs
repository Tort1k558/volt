using System.IO;
using Volt.Desktop.ViewModels;
using Volt.Windows.Recovery;

namespace Volt.Tests;

public class LostChoiceTests
{
    /// <summary>What is chosen is counted along the way; choosing the same twice must not count twice.</summary>
    [Fact]
    public async Task Chosen_files_are_counted_once()
    {
        var page = new RecoveryViewModel(null!);
        string nothing = page.SaveText;
        var files = Enumerable.Range(1, 6).Select(i => new LostFile { Name = $"{i}.jpg", Folder = i < 4 ? "A" : "B", Size = i << 20, State = LostState.Whole, Source = LostSource.FileTable }).ToList();
        await page.ShowListAsync("", files);
        string At(params int[] numbers) => numbers.Length == 0 ? nothing : Core.Localization.ValueFormatter.Bytes(numbers.Sum(n => (long)n << 20), Desktop.Infrastructure.Loc.Instance.Localizer.Culture);
        page.Select(files[..3], true);
        page.Select(files[..3], true);
        page.Select([files[5]], true);
        Assert.Contains(At(1, 2, 3, 6), page.SaveText);
        Assert.Equal([true, null], page.Rows.Select(r => r.Selected));
        page.Select([files[0], files[4]], false);
        Assert.Contains(At(2, 3, 6), page.SaveText);
        page.Select(files, false);
        Assert.Equal(nothing, page.SaveText);
        Assert.All(page.Rows, r => Assert.False(r.Selected));
    }

    private static LostFile F(string name, LostState state = LostState.Whole) => new() { Name = name, Folder = "A", Size = 1 << 20, State = state, Source = LostSource.FileTable };

    /// <summary>"Nothing found" was the end of the page, and nobody was told about the way that finds files after formatting.</summary>
    [Fact]
    public async Task When_nothing_is_found_the_page_says_what_to_do()
    {
        var page = new RecoveryViewModel(null!);
        await page.ShowListAsync("empty");
        Assert.True(page is { NoneFound: true, DeeperHelps: true, DeeperAbove: false, ShowList: false, Nothing: false });
        Assert.Equal(Desktop.Infrastructure.Loc.T("rec.deeper.text"), page.NoneText);
        // No false hope and no false despair: on such a card, formatted by mistake, the thorough search found every photo.
        await page.ShowListAsync("trimmed");
        Assert.True(page is { NoneFound: true, DeeperHelps: true, DeeperAbove: false });
        Assert.StartsWith(Desktop.Infrastructure.Loc.T("rec.none.ssd"), page.NoneText);
        Assert.Contains(Desktop.Infrastructure.Loc.T("rec.deeper.text"), page.NoneText);
        await page.ShowListAsync("", [F("gone.jpg", LostState.Lost)]);
        Assert.True(page is { NoneFound: true, ShowList: true, Nothing: false }); // the names of what is lost can still be seen
        await page.ShowListAsync("", [F("there.jpg")]);
        Assert.True(page is { NoneFound: false, DeeperAbove: true, Nothing: false });
    }

    /// <summary>The thorough search takes hours. Whatever ends it early, the finds of the quick one are still there, and so is what was ticked.</summary>
    [Fact]
    public async Task A_thorough_search_that_fails_leaves_the_earlier_finds()
    {
        var page = new RecoveryViewModel(null!);
        var files = new List<LostFile> { F("1.jpg"), F("2.jpg") };
        await page.ShowListAsync("", files);
        page.Select([files[1]], true);
        string chosen = page.SaveText;
        await page.ScanAsync(Path.Combine(Path.GetTempPath(), "volt-no-such-drive-" + Guid.NewGuid().ToString("N")), thorough: true);
        Assert.True(page.HasResult && page.HasOutcome && !page.Running);
        Assert.Equal(chosen, page.SaveText);
        Assert.Single(page.Rows);
        Assert.True(page.CanDeepen);
    }

    [Fact]
    public async Task Photos_are_seen_in_the_list_but_not_read_from_a_failing_drive()
    {
        string path = Path.Combine(Path.GetTempPath(), $"volt-thumb-{Guid.NewGuid():N}.jpg");
        try
        {
            var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(800, 600, 96, 96, System.Windows.Media.PixelFormats.Gray8, null, new byte[800 * 600], 800)));
            using (var to = File.Create(path)) encoder.Save(to);
            LostFile Photo() => new() { Name = "a.jpg", Size = new FileInfo(path).Length, State = LostState.Whole, Source = LostSource.RecycleBin, LivePath = path };
            var page = new RecoveryViewModel(null!);
            await page.ShowListAsync("newest", [Photo(), F("text.txt")]);
            var photo = page.Rows.Single(r => r.IsPhoto);
            for (int i = 0; i < 600 && photo.Thumb is null; i++) await Task.Delay(50);
            Assert.Equal(132, photo.Thumb!.PixelWidth); // small: four hundred of them stay in memory
            Assert.Null(page.Rows.Single(r => !r.IsPhoto).Thumb);

            await page.ShowListAsync("newest", [Photo()], unreadable: 4096);
            Assert.Null(page.Rows[0].Thumb);
            await Task.Delay(700);
            Assert.Null(page.Rows[0].Thumb);
        }
        finally { File.Delete(path); }
    }
}
