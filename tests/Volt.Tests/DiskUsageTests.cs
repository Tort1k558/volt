using Volt.Windows.Inventory;

namespace Volt.Tests;

public sealed class DiskUsageTests
{
    private static void FileOfSize(string path, long size, DateTime date)
    {
        using (var stream = File.Create(path)) stream.SetLength(size);
        File.SetCreationTimeUtc(path, date);
        File.SetLastWriteTimeUtc(path, date);
        File.SetLastAccessTimeUtc(path, date);
    }

    [Fact]
    public void FoldersIncludeSmallAndNestedFilesWithoutCountingRootTwice()
    {
        using var temp = new TempDir();
        var folder = Directory.CreateDirectory(Path.Combine(temp.Path, "parent", "child")).FullName;
        var now = DateTime.UtcNow;
        FileOfSize(Path.Combine(folder, "a.bin"), 2 * DiskUsage.MiB, now);
        FileOfSize(Path.Combine(folder, "b.bin"), 512, now);
        FileOfSize(Path.Combine(temp.Path, "c.bin"), 4 * DiskUsage.MiB, now);
        var report = DiskUsage.Scan(temp.Path, default);
        Assert.Equal(3, report.Totals.Files);
        Assert.Equal(6 * DiskUsage.MiB + 512, report.Totals.Bytes);
        Assert.Equal(2, report.Largest(true, DiskUsage.MiB, 0).Count());
        Assert.All(report.Largest(true, DiskUsage.MiB, 0), e => Assert.Equal(2 * DiskUsage.MiB + 512, e.Bytes));
        Assert.Equal("c.bin", Path.GetFileName(report.Largest(false, DiskUsage.MiB, 0).First().Path));
        Assert.Single(report.Largest(false, 3 * DiskUsage.MiB, 0));
        Assert.Empty(report.Largest(true, 1, 30));
    }

    [Fact]
    public void ActivityFilterUsesAllDescendantsAndMostRecentTimestamp()
    {
        using var temp = new TempDir();
        var folder = Directory.CreateDirectory(Path.Combine(temp.Path, "archive")).FullName;
        var old = DateTime.UtcNow.AddDays(-185);
        var path = Path.Combine(folder, "old.bin");
        FileOfSize(path, 2 * DiskUsage.MiB, old);
        var report = DiskUsage.Scan(temp.Path, default);
        Assert.Single(report.Largest(false, 1, 180));
        Assert.Single(report.Largest(true, 1, 90));
        Assert.Empty(report.Largest(true, 1, 365));
        FileOfSize(Path.Combine(folder, "recent.txt"), 12, DateTime.UtcNow);
        Assert.Empty(DiskUsage.Scan(temp.Path, default).Largest(true, 1, 30));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        Assert.Empty(DiskUsage.Scan(temp.Path, default).Largest(false, 1, 30));
    }

    [Fact]
    public void CancellationDoesNotPublishPartialReport()
    {
        using var temp = new TempDir();
        Assert.Throws<OperationCanceledException>(() => DiskUsage.Scan(temp.Path, new CancellationToken(true)));
    }
}
