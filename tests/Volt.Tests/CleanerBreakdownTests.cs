using Volt.Windows.Cleanup;

namespace Volt.Tests;

public class CleanerBreakdownTests
{
    [Fact]
    public void Files_are_grouped_by_first_folder_below_the_root()
    {
        string root = @"C:\Users\x\AppData\Local\Temp";
        Assert.Equal("utooximk", SystemCleaner.TopFolder([root], root + @"\utooximk\a\b.cab"));
        Assert.Equal("", SystemCleaner.TopFolder([root + "\\"], root + @"\file.tmp"));
        Assert.Equal("", SystemCleaner.TopFolder([@"D:\other"], root + @"\x\y"));
    }

    [Fact]
    public void Analysis_reports_largest_folders()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, "big"));
        Directory.CreateDirectory(Path.Combine(dir.Path, "small"));
        File.WriteAllBytes(Path.Combine(dir.Path, "big", "a.bin"), new byte[300_000]);
        File.WriteAllBytes(Path.Combine(dir.Path, "small", "b.bin"), new byte[1_000]);
        var e = SystemCleaner.Analyze([new CleanCategory("t", [dir.Path])], elevated: false).Single();
        Assert.Equal("big", e.Largest[0].Name);
        Assert.Equal(300_000, e.Largest[0].Bytes);
    }
}
