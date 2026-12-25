using Volt.Windows.Recovery;

namespace Volt.Tests;

public class DriveKindTests
{
    private static double[] Times(double ms) => Enumerable.Range(0, 12).Select(i => i == 3 ? ms * 20 : ms).ToArray(); // one slow answer decides nothing

    [Theory]
    [InlineData(12, 120, true, 512)] // hard disk in a USB case
    [InlineData(0.5, 100, false, 48)] // usual stick
    [InlineData(1.5, 20, false, 28)] // slow card
    [InlineData(0.1, 20, false, 4)]
    [InlineData(3, 400, false, 128)]
    public void Sticks_are_told_from_hard_disks_by_their_answers(double ms, double megabytesPerSecond, bool jumps, int gapKB) =>
        Assert.Equal((jumps, gapKB << 10), VolumeSource.Judge(Times(ms), megabytesPerSecond * 1000));

    [Theory]
    [InlineData(3, "EXFAT   ", "exfat")]
    [InlineData(82, "FAT32   ", "fat")]
    [InlineData(54, "FAT16   ", "fat")]
    [InlineData(3, "NTFS    ", "")]
    public void The_file_system_decides_how_a_drive_is_read(int at, string mark, string kind)
    {
        var sector = new byte[512];
        System.Text.Encoding.ASCII.GetBytes(mark).CopyTo(sector, at);
        Assert.Equal(kind, VolumeSource.KindOf(sector));
    }
}
