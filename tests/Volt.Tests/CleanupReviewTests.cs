using Volt.Core.Localization;
using Volt.Windows.Cleanup;
using Volt.Windows.Inventory;
using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>Ways on which Cleanup or moving a folder could still reach something nobody has named.</summary>
public sealed class CleanupReviewTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "volt-review-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_home, "Temp");
    private string Other => Path.Combine(_home, "other");
    private CleanCategory Category => new("test", [Root], MinAgeHours: 24);
    private static string Raw(string path) => @"\\?\" + path;
    public CleanupReviewTests() { Directory.CreateDirectory(Root); Directory.CreateDirectory(Other); }
    public void Dispose() { foreach (string d in Directory.GetDirectories(_home, "*", SearchOption.AllDirectories).Where(FolderMover.IsLink).ToList()) Directory.Delete(d, false); Directory.Delete(Raw(_home), true); }

    private string Make(string path, bool old = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Raw(path))!);
        File.WriteAllBytes(Raw(path), new byte[100]);
        var at = DateTime.UtcNow.AddDays(old ? -5 : 0);
        File.SetCreationTimeUtc(Raw(path), at);
        File.SetLastWriteTimeUtc(Raw(path), at);
        return path;
    }

    /// <summary>Somebody exchanges the whole folder for a link after the list was made: the real place was asked only then, and was the wrong one.</summary>
    [Fact]
    public void A_root_that_becomes_a_link_leads_nowhere()
    {
        Make(Path.Combine(Root, "a.bin"));
        string stays = Make(Path.Combine(Other, "a.bin"));
        SystemCleaner.Clean([Category], () => { Directory.Move(Root, Root + "-away"); FolderMover.CreateJunction(Root, Other); });
        Assert.True(File.Exists(stays));
    }

    [Fact]
    public void Empty_folders_behind_a_new_link_stay()
    {
        Make(Path.Combine(Root, "app", "x.bin"));
        Directory.CreateDirectory(Path.Combine(Root, "app", "sub", "empty"));
        Directory.CreateDirectory(Path.Combine(Other, "empty"));
        foreach (string d in new[] { @"app", @"app\sub", @"app\sub\empty" }) Directory.SetCreationTimeUtc(Path.Combine(Root, d), DateTime.UtcNow.AddDays(-5));
        SystemCleaner.Clean([Category], () => { Directory.Move(Path.Combine(Root, "app", "sub"), Path.Combine(_home, "away")); FolderMover.CreateJunction(Path.Combine(Root, "app", "sub"), Other); });
        Assert.True(Directory.Exists(Path.Combine(Other, "empty")));
    }

    [Theory]
    [InlineData(@"C:\a\...", @"\\?\C:\a\...")]
    [InlineData(@"C:\a\..cache\b.", @"\\?\C:\a\..cache\b.")]
    [InlineData(@"C:\a\.. \b", @"\\?\C:\a\.. \b")]
    [InlineData(@"C:\a\.\b", @"\\?\C:\a\b")]
    [InlineData(@"C:\a\b\..", @"\\?\C:\a")]
    [InlineData("C:/a/b", @"\\?\C:\a\b")]
    [InlineData(@"C:\a\nul", @"\\?\C:\a\nul")]
    public void Dots_in_a_name_are_no_way_up(string path, string raw) => Assert.Equal(raw, RawPath.Of(path));

    /// <summary>Names only other systems can make: dots alone, a name of a device.</summary>
    [Theory]
    [InlineData(@"...\a.bin")]
    [InlineData(@".. \a.bin")]
    [InlineData("nul")]
    [InlineData("con.txt")]
    [InlineData(@"..cache\report.")]
    public void Strange_names_are_deleted_themselves_and_nothing_else(string name)
    {
        string gone = Make(Path.Combine(Root, name)), beside = Make(Path.Combine(Root, "new.bin"), old: false), outside = Make(Path.Combine(_home, "a.bin"));
        Assert.Equal(1, SystemCleaner.Clean([Category]).Deleted);
        Assert.False(File.Exists(Raw(gone)));
        Assert.True(File.Exists(beside) && File.Exists(outside));
    }

    [Fact]
    public void The_map_counts_a_folder_of_dots_once()
    {
        Make(Path.Combine(_home, "...", "x"));
        File.WriteAllBytes(Path.Combine(_home, "big.bin"), new byte[3 << 20]);
        Assert.Equal(3L << 20, DiskUsage.Scan(_home, default).Root.Children.Where(c => c.Name == "big.bin").Sum(c => c.Bytes));
        Assert.DoesNotContain(FolderReader.Read(Path.Combine(_home, "...")), e => e.Name == "Temp");
    }

    [Fact]
    public void Another_folder_than_the_chosen_one_is_not_moved()
    {
        string games = Make(Path.Combine(_home, "Games", "a.bin"));
        Make(Path.Combine(_home, "Games.", "b.bin"));
        foreach (string chosen in new[] { "Games.", "Games ", @"Games.\in" }) Assert.Equal("names", Assert.Throws<MoveException>(() => FolderMover.Move(Path.Combine(_home, chosen), Path.Combine(_home, "target"), default)).Key);
        Assert.True(File.Exists(games));
        Assert.Equal("names", FolderMover.Obstacle(Path.Combine(_home, "Games.")));
    }

    [Theory]
    [InlineData("en", "all drives")]
    [InlineData("ru", "всех дисков")]
    public void The_page_says_that_every_recycle_bin_is_emptied(string language, string words)
    {
        Assert.Contains(words, Localizer.Load(language)["clean.cat.recyclebin.desc"]);
        Assert.False(SystemCleaner.DefaultCategories().Single(c => c.IsRecycleBin).DefaultOn);
    }
}
