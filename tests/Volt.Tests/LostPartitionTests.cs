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

    /// <summary>A partition often gets lost because its disk is dying; then the copy must know which places are missing in it.</summary>
    [Fact]
    public void Dead_places_of_the_disk_are_told_from_the_beginning_of_the_partition()
    {
        var disk = new Dying();
        ICopySource part = new PartSource(disk, 1000, 500);
        Assert.Equal([(0, 50), (100, 200), (400, 500)], part.Dead);
        part.Assume([(10, 20)]);
        Assert.Equal((1010, 1020), Assert.Single(disk.Assumed));
        part.Closely = true;
        Assert.True(disk.Closely);
    }

    private sealed class Dying : ICopySource
    {
        public List<(long, long)> Assumed = [];
        public long Length => 5000;
        public long BadBytes => 0;
        public bool Closely { get; set; }
        public IReadOnlyList<(long From, long To)> Dead => [(10, 20), (900, 1050), (1100, 1200), (1400, 1600), (3000, 3100)];
        public IReadOnlyList<(long From, long To)> Skipped => [];
        public void Assume(IEnumerable<(long From, long To)> dead) => Assumed.AddRange(dead);
        public IReadOnlyList<(long From, long To)> TakeBack() => [];
        public void MakeSure() { }
        public void Read(long offset, Span<byte> buffer) => buffer.Clear();
        public void Dispose() { }
    }

    [Theory]
    [InlineData(1, "NTFS", 400, "Holiday\\2026", "1 - NTFS 400 MB\\Holiday\\2026")]
    [InlineData(2, "exFAT", 1536, "", "2 - exFAT 1.5 GB")]
    public void Files_of_several_partitions_are_kept_apart(int number, string system, long size, string folder, string expected) =>
        Assert.Equal(expected, FileRecovery.Apart(number, new LostPartition(0, 0, size * MB, system), folder));

    // ---- BitLocker ----
    private static byte[] Encrypted(bool stick, long sectors = 0)
    {
        var b = new byte[512];
        System.Text.Encoding.ASCII.GetBytes(stick ? "MSWIN4.1" : "-FVE-FS-").CopyTo(b, 3);
        // A stick looks like FAT32 to everybody who does not look closer.
        (b[12], b[13], b[14], b[16], b[34], b[36], b[44], b[510], b[511]) = (2, 8, 32, 2, 1, 1, 2, 0x55, 0xAA);
        BitConverter.GetBytes(sectors).CopyTo(b, 40);
        if (stick) new Guid("4967d63b-2e29-4ad8-8399-f6a339e3d001").ToByteArray().CopyTo(b, 424);
        return b;
    }

    /// <summary>Until now such room was "without a partition", and Volt read noise for hours.</summary>
    [Theory]
    [InlineData(false, 0, 99)]
    [InlineData(false, 40, 40)]
    [InlineData(true, 0, 99)]
    public void An_encrypted_partition_is_recognised(bool stick, int told, int expected)
    {
        var data = new byte[100 * MB];
        Encrypted(stick, told * MB / 512).CopyTo(data, 1 * MB);
        var p = Assert.Single(LostPartitions.Find(new MemorySource(data), [(0, 100 * MB)]));
        Assert.Equal(("BitLocker", 1 * MB, expected * MB), (p.FileSystem, p.Start, p.Length));
    }

    /// <summary>A large disk with something at a few places and nothing in between.</summary>
    private sealed class Sparse(long length, params (long At, byte[] Data)[] pieces) : IBlockSource
    {
        public long Length => length;
        public long BadBytes => 0;
        public void Read(long offset, Span<byte> buffer)
        {
            buffer.Clear();
            foreach (var (at, data) in pieces)
                for (long i = Math.Max(at, offset); i < Math.Min(at + data.Length, offset + buffer.Length); i++) buffer[(int)(i - offset)] = data[i - at];
        }
        public void Dispose() { }
    }

    [Fact]
    public void Room_behind_a_partition_that_was_found_is_not_passed_over_in_silence()
    {
        // The second one begins too far away to be noticed on the way.
        var disk = new Sparse(5000 * MB, (1 * MB, Encrypted(false, 512 * MB / 512)), (3000 * MB, Encrypted(false, 500 * MB / 512)));
        var found = LostPartitions.Find(disk, [(0, 5000 * MB)]);
        Assert.Equal([("BitLocker", 1 * MB, 512 * MB), ("", 513 * MB, 4487 * MB)], found.Select(p => (p.FileSystem, p.Start, p.Length)));
        // A little room is always left over and no reason to search.
        Assert.Single(LostPartitions.Find(new Sparse(1400 * MB, (1 * MB, Encrypted(false, 512 * MB / 512))), [(0, 1400 * MB)]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_locked_drive_is_locked_and_not_broken(bool stick)
    {
        var data = new byte[20 * MB];
        Encrypted(stick).CopyTo(data, 0);
        Assert.Throws<LockedVolumeException>(() => LostVolume.Open(new MemorySource(data)));
    }

    [Fact]
    public void An_ordinary_stick_is_not_taken_for_an_encrypted_one()
    {
        var b = Encrypted(stick: true);
        b[430]++;
        Assert.False(LockedVolumeException.Begins(b));
    }
}
