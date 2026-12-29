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
        Assert.InRange(table.Held, 1, 3);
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
    public void Files_that_lie_in_one_run_take_no_memory()
    {
        const int count = 1_000_000;
        var raw = new byte[count * 4];
        for (int i = 2; i < count; i++) BitConverter.GetBytes(i % 300_000 == 0 ? uint.MaxValue : (uint)(i + 1)).CopyTo(raw, i * 4); // four files
        var table = ClusterTable.Read(new MemorySource(raw), 0, count, uint.MaxValue);
        for (int i = 0; i < count; i++) Assert.Equal(BitConverter.ToUInt32(raw, i * 4), table[i]);
        Assert.InRange(table.Held, 1, 5); // the first, the last and those where a file ends
        int before = table.Held;
        table[50_000] = 50_001;
        Assert.Equal(before, table.Held);
        table[50_000] = 7;
        Assert.Equal((49_999u + 1, 7u, 50_002u, before + 1), (table[49_999], table[50_000], table[50_001], table.Held));
        Assert.True(table.Uses(900_000));
    }

    [Fact]
    public void A_map_holds_only_pieces_that_are_mixed()
    {
        const int count = 3_000_001;
        var random = new Random(6);
        var plain = new bool[count];
        var raw = new byte[(count + 7) / 8];
        for (int i = 0; i < count; i++) if (plain[i] = i < 1_600_000 || i > 2_900_000 && random.Next(2) == 0) raw[i >> 3] |= (byte)(1 << (i & 7));
        var bits = ClusterBits.Read(new System.IO.MemoryStream(raw), count);
        for (int i = 0; i < count; i++) Assert.Equal(plain[i], bits[i]);
        Assert.InRange(bits.Held, 1, 3);
        bits[5] = false;
        Assert.False(bits[5]);
        Assert.True(bits[4] && bits[6]);

        var ranges = new ClusterBits(count);
        ranges.Set(100, 2_000_000);
        ranges.Set(2_500_000, 9_000_000); // no farther than the drive
        for (int i = 0; i < count; i++) Assert.Equal(i is >= 100 and < 2_000_000 or >= 2_500_000, ranges[i]);
        Assert.InRange(ranges.Held, 1, 4);

        var ordered = new ClusterBits(count);
        for (int i = 0; i < 1 << 20; i++) ordered[i] = true;
        Assert.Equal(0, ordered.Held);
        Assert.True(ordered[0] && ordered[(1 << 20) - 1] && !ordered[1 << 20]);
        // A map that ends too early: the rest counts as free.
        Assert.False(ClusterBits.Read(new System.IO.MemoryStream(new byte[] { 255 }), 5000)[8]);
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
