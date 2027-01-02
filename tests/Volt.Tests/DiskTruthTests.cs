using System.Runtime.InteropServices;
using Volt.Windows.Cleanup;
using Volt.Windows.Inventory;
using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>Wrong answers found by tools/dev/disk-truth.ps1, which compares Cleanup with what Windows says and with a list of all files.</summary>
public sealed class DiskTruthTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "volt-truth-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_home, "Temp");
    private CleanCategory Category => new("test", [Root], MinAgeHours: 24);
    private static string Raw(string path) => @"\\?\" + path;
    public DiskTruthTests() => Directory.CreateDirectory(Root);
    public void Dispose() => Directory.Delete(Raw(_home), true); // only so the names with a dot can be reached

    private string Make(string path, int bytes, bool old)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Raw(path))!);
        File.WriteAllBytes(Raw(path), new byte[bytes]);
        var at = DateTime.UtcNow.AddDays(old ? -5 : 0);
        File.SetCreationTimeUtc(Raw(path), at);
        File.SetLastWriteTimeUtc(Raw(path), at);
        return path;
    }

    /// <summary>The old one was named, and the new one beside it was deleted.</summary>
    [Theory]
    [InlineData("report.", "report")]
    [InlineData("list ", "list")]
    [InlineData(@"work.\a.bin", @"work\a.bin")]
    [InlineData(@"deep\work \a.bin", @"deep2\work\a.bin")]
    public void A_name_that_ends_in_a_dot_or_space_is_not_the_file_beside_it(string old, string fresh)
    {
        string gone = Make(Path.Combine(Root, old), 300, old: true), stays = Make(Path.Combine(Root, fresh), 200, old: false);
        var promised = SystemCleaner.Analyze([Category], elevated: false).Single();
        var result = SystemCleaner.Clean([Category]);
        Assert.True(File.Exists(Raw(stays)));
        Assert.False(File.Exists(Raw(gone)));
        Assert.Equal((300, 300, 1), (promised.Bytes, result.FreedBytes, result.Deleted));
    }

    [Fact]
    public void A_file_that_lives_on_under_another_name_frees_nothing()
    {
        string mine = Make(Path.Combine(_home, "movie.bin"), 3 << 20, old: true);
        Assert.True(CreateHardLink(Path.Combine(Root, "again.bin"), mine, IntPtr.Zero));
        string one = Make(Path.Combine(Root, "one.bin"), 2 << 20, old: true);
        Assert.True(CreateHardLink(Path.Combine(Root, "two.bin"), one, IntPtr.Zero));
        Assert.Equal(2 << 20, SystemCleaner.Analyze([Category], elevated: false).Single().Bytes);
        var result = SystemCleaner.Clean([Category]);
        Assert.Equal((2 << 20, 3), (result.FreedBytes, result.Deleted));
        Assert.True(File.Exists(mine));
    }

    [Fact]
    public void The_map_sees_a_folder_with_a_dot_for_what_it_is()
    {
        Make(Path.Combine(_home, "data.", "big.bin"), 3 << 20, old: false);
        Make(Path.Combine(_home, "data", "small.bin"), 2 << 20, old: false);
        var report = DiskUsage.Scan(_home, default);
        Assert.Equal([("data.", 3L << 20), ("data", 2L << 20)], report.Root.Children.Select(c => (c.Name, c.Bytes)));
    }

    [Fact]
    public void A_folder_with_such_names_is_not_moved()
    {
        string source = Path.Combine(_home, "models"), file = Make(Path.Combine(source, "a."), 100, old: false);
        Make(Path.Combine(source, "a"), 100, old: false);
        var ex = Assert.Throws<MoveException>(() => FolderMover.Move(source, Path.Combine(_home, "target"), default));
        Assert.Equal("names", ex.Key);
        Assert.True(File.Exists(Raw(file)));
    }

    /// <summary>Windows compares the size and does not answer when it is another one; the Recycle Bin then seemed empty.</summary>
    [Fact]
    public void Windows_is_asked_about_the_recycle_bin_in_its_own_form() => Assert.Equal(24, Marshal.SizeOf<SystemCleaner.SHQUERYRBINFO>());

    /// <summary>The helper is about the system drive, and the temporary folder may lie on another one.</summary>
    [Fact]
    public void Only_what_lies_on_the_drive_helps_the_drive() =>
        Assert.Equal([@"C:\Temp"], SystemCleaner.OnDrive([new("x", [@"C:\Temp", @"D:\Temp"])], @"c:\").Single().Roots);

    [Theory]
    [InlineData(@"C:\a\b.", @"\\?\C:\a\b.")]
    [InlineData(@"C:\a\..\b", @"\\?\C:\b")]
    [InlineData(@"\\server\share\x ", @"\\?\UNC\server\share\x ")]
    public void Raw_paths_keep_the_name(string path, string raw)
    {
        Assert.Equal(raw, RawPath.Of(path));
        Assert.Equal(raw, RawPath.Of(raw));
        Assert.Equal(path.Contains("..") ? @"C:\b" : path, RawPath.Plain(raw));
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string name, string existing, IntPtr security);
}
