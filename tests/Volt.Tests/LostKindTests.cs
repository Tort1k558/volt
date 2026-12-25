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
}
