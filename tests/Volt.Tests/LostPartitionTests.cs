using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>The search on real disks is in tools/dev/partition-test.ps1.</summary>
public class LostPartitionTests
{
    private const long MB = 1 << 20;

    [Fact]
    public void Only_room_that_no_partition_covers_is_searched()
    {
        Assert.Equal([(0, 5000 * MB)], LostPartitions.Gaps(5000 * MB, []));
        // The usual layout has a megabyte in front and a little behind.
        Assert.Empty(LostPartitions.Gaps(5000 * MB, [(1 * MB, 100 * MB), (101 * MB, 4898 * MB)]));
        Assert.Equal([(1001 * MB, 3000 * MB), (4000 * MB, 5000 * MB)], LostPartitions.Gaps(5000 * MB, [(3000 * MB, 1000 * MB), (1 * MB, 1000 * MB), (0, 0)]));
    }

    [Fact]
    public void An_address_survives_the_way_through_the_page()
    {
        var p = new LostPartition(3, 1 * MB, 700 * MB, "NTFS");
        Assert.Equal((3, 1 * MB, 700 * MB), LostPartition.Parse(p.Address) is { } q ? (q.Disk, q.Start, q.Length) : default);
        foreach (string other in new[] { @"D:\", @"\\.\PhysicalDrive1", @"\\.\PhysicalDrive1|x|5", @"\\.\PhysicalDrive1|0|0", "photo.img" }) Assert.Null(LostPartition.Parse(other));
    }

    [Fact]
    public void A_part_of_a_disk_ends_where_it_ends()
    {
        var disk = new MemorySource([.. Enumerable.Range(0, 100).Select(i => (byte)i)]);
        var part = new PartSource(disk, 10, 20);
        var data = new byte[8];
        part.Read(16, data);
        Assert.Equal([26, 27, 28, 29, 0, 0, 0, 0], data);
        part.Read(20, data);
        Assert.Equal(new byte[8], data);
    }

    [Fact]
    public void An_empty_disk_and_noise_hold_no_partition()
    {
        var noise = new byte[70 * MB];
        new Random(1).NextBytes(noise);
        Assert.Empty(LostPartitions.Find(new MemorySource(new byte[70 * MB]), [(0, 70 * MB)]));
        Assert.Empty(LostPartitions.Find(new MemorySource(noise), [(0, 70 * MB)]));
    }
}
