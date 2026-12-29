using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>Tables of large drives: a plain array for 8 TB takes hundreds of megabytes, and with small clusters there is no such array at all.</summary>
public class ClusterTableTests
{
    [Fact]
    public void It_behaves_like_an_array_and_holds_only_what_is_used()
    {
        var random = new Random(4);
        var plain = new uint[200_000];
        var table = new ClusterTable(plain.Length);
        for (int i = 0; i < 5000; i++) { int at = random.Next(60_000, 90_000); plain[at] = table[at] = i % 7 == 0 ? 0 : (uint)random.Next(); }
        for (int i = 0; i < plain.Length; i++) Assert.Equal(plain[i], table[i]);
        Assert.InRange(table.Pages, 1, 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => table[plain.Length]);
        Assert.Throws<ArgumentOutOfRangeException>(() => table[-1] = 1);
        Assert.True(table.Uses(1000));
        Assert.False(new ClusterTable(500).Uses(1));
        var first = new ClusterTable(500) { [0] = 9, [1] = 9 };
        Assert.False(first.Uses(1)); // the first two are no clusters
    }

    [Fact]
    public void It_is_read_from_the_drive_as_it_lies_there()
    {
        const int count = 700_001;
        var drive = new byte[512 + count * 4 + 100];
        var random = new Random(8);
        for (int i = 0; i < count; i += random.Next(1, 40_000)) BitConverter.GetBytes((uint)(0xF0000000 | i)).CopyTo(drive, 512 + i * 4);
        BitConverter.GetBytes(77u).CopyTo(drive, 512 + (count - 1) * 4);
        BitConverter.GetBytes(99u).CopyTo(drive, 512 + count * 4); // no longer part of it
        var table = ClusterTable.Read(new MemorySource(drive), 512, count, 0x0FFFFFFF);
        for (int i = 0; i < count; i++) Assert.Equal(BitConverter.ToUInt32(drive, 512 + i * 4) & 0x0FFFFFFF, table[i]);
    }

    [Fact]
    public void Four_thousand_million_clusters_are_no_problem()
    {
        const long many = 4_200_000_000;
        var table = new ClusterTable(many) { [many - 1] = 5, [3_000_000_000] = 6 };
        var bits = new ClusterBits(many);
        bits[many - 1] = bits[3_000_000_000] = true;
        bits[many - 1] = false;
        bits[7] = false;
        Assert.Equal((5u, 6u, 0u), (table[many - 1], table[3_000_000_000], table[3_000_000_001]));
        Assert.Equal((false, true, false), (bits[many - 1], bits[3_000_000_000], bits[3_000_000_001]));
    }
}
