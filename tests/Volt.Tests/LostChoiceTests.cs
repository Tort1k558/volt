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
}
