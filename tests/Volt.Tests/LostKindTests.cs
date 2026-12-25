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

    private static List<string> Open(string path, params string[] folders) =>
        LostFolders.Open(folders.Select(f => new LostFile { Name = "a", Folder = f, Source = LostSource.FileTable }), path).Folders.Select(f => $"{f.Name}={f.Path}").ToList();

    [Fact]
    public void Folders_with_nothing_but_one_folder_in_them_are_one_step()
    {
        Assert.Equal([@"Users\anna\Pictures=Users\anna\Pictures"], Open("", @"Users\anna\Pictures\Sea", @"users\Anna\Pictures\Snow", @"Users\anna\Pictures"));
        Assert.Equal([@"Sea\2025=Users\anna\Pictures\Sea\2025", @"Snow=Users\anna\Pictures\Snow"], Open(@"Users\anna\Pictures", @"Users\anna\Pictures\Sea\2025", @"Users\anna\Pictures\Snow"));
        Assert.Equal(["a=a"], Open("", "a", @"a\b\c")); // something lies directly in it
        Assert.Equal(["ab=ab", @"abc\d=abc\d"], Open("", "ab", @"abc\d"));
        Assert.Equal(["x=x"], Open("", @"x\one", @"x\on"));
    }

    [Fact]
    public void Photos_without_a_name_stand_before_little_pictures()
    {
        LostFile F(string name, long size, bool unknown = true) => new() { Name = name, Size = size, Folder = unknown ? "" : "Sea", FolderUnknown = unknown, Source = LostSource.Content };
        LostFile[] files = [F("jpg-0001.jpg", 3000), F("jpg-0002.jpg", 4_000_000), F("jpg-0003.jpg", 900), F("jpg-0004.jpg", 6_000_000), F("b.jpg", 1, false), F("a.jpg", 9, false)];
        Assert.Equal(["jpg-0004.jpg", "jpg-0002.jpg", "jpg-0001.jpg", "jpg-0003.jpg"], LostFolders.Open(files, LostFolders.Unknown).Files.Select(f => f.Name));
        Assert.Equal(["b.jpg", "a.jpg"], LostFolders.Open(files, "Sea").Files.Select(f => f.Name)); // a real folder keeps its order
    }

    [Fact]
    public void A_folder_knows_what_it_holds()
    {
        LostFile F(long size, LostState state) => new() { Name = "a.jpg", Folder = "Sea\\2026", Size = size, State = state, Source = LostSource.FileTable };
        var folder = Assert.Single(LostFolders.Open([F(1, LostState.Whole), F(20, LostState.Likely), F(300, LostState.Damaged), F(4000, LostState.Lost), F(50000, LostState.Lost)], "").Folders);
        Assert.Equal((5, 54321L, 1, 2), (folder.Files.Count, folder.Size, folder.Damaged, folder.Lost));
    }
}
