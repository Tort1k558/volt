using Volt.Windows.Recovery;

namespace Volt.Tests;

public class LostKindTests
{
    /// <summary>On the development PC 269,000 "videos" were found; nearly all were texts in TypeScript.</summary>
    [Theory]
    [InlineData("index.d.ts", 900, "other")]
    [InlineData("index.d.ts", 188, "other")]
    [InlineData("large.ts", 300_001, "other")]
    [InlineData("module.mts", 5000, "other")]
    [InlineData("segment.ts", 188 * 2000, "video")]
    [InlineData("camera.MTS", 192 * 3000, "video")]
    [InlineData("recording.ts", 700_000_001, "video")] // cut off somewhere
    [InlineData("clip.mp4", 100, "video")]
    [InlineData("mail.msg", 9000, "document")]
    public void Texts_in_typescript_are_no_films(string name, long size, string kind) =>
        Assert.Equal(kind, new LostFile { Name = name, Size = size, Source = LostSource.FileTable }.Kind);

    [Fact]
    public void What_was_found_by_its_content_is_what_it_is_called() => Assert.Equal("video", new LostFile { Name = "ts-0001.ts", Size = 40_000, Source = LostSource.Content }.Kind);

    [Theory]
    [InlineData(@"code\tool\Lib\site-packages\numpy", true)]
    [InlineData(@"code\tool\.venv\Scripts", true)]
    [InlineData(@"code\tool\src", false)]
    [InlineData(@"Photos\venv trip", false)]
    public void Ready_made_packages_are_not_personal(string folder, bool system) => Assert.Equal(system, LostVolume.IsSystem(folder, "a.py"));

    [Fact]
    public void The_folder_with_the_most_in_it_comes_first_when_a_kind_is_chosen()
    {
        LostFile F(string folder, long size, bool unknown = false) => new() { Name = "a.jpg", Folder = folder, Size = size, FolderUnknown = unknown, Source = LostSource.FileTable };
        LostFile[] files = [F("cache", 10), F("cache", 20), F("Sea", 5_000_000), F("album", 10), F("", 9_000_000, unknown: true), F("Brother", 10)];
        Assert.Equal(["album", "Brother", "cache", "Sea", ""], LostFolders.Open(files, "").Folders.Select(f => f.Name));
        Assert.Equal(["Sea", "cache", "album", "Brother", ""], LostFolders.Open(files, "", largestFirst: true).Folders.Select(f => f.Name));
    }

    [Fact]
    public void A_drawing_for_programs_is_no_photo() => Assert.Equal("other", LostFile.KindOf("svg", 5000));
}
