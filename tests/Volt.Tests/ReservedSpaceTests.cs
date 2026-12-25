using Volt.Windows.Space;

namespace Volt.Tests;

public class ReservedSpaceTests
{
    /// <summary>The layout of the answer is checked against numbers known from another source.</summary>
    [Fact]
    public void The_answer_of_windows_is_read_at_the_right_places()
    {
        string root = Path.GetPathRoot(Environment.SystemDirectory)!;
        Assert.True(ReservedSpace.GetDiskSpaceInformation(root, out var s) >= 0);
        Assert.Equal(new DriveInfo(root).TotalSize, (long)(s.Total * s.SectorsPerUnit * s.BytesPerSector));
        Assert.InRange(ReservedSpace.Of(root), 0, new DriveInfo(root).TotalSize / 2);
        Assert.Equal(0, ReservedSpace.Of(@"?:\"));
    }
}
