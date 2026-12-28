using Volt.Windows.Recovery;

namespace Volt.Tests;

public class FreeRoomTests
{
    private static UnknownVolume Empty(int clusters) => new(new MemorySource(new byte[clusters * 4096]));

    [Fact]
    public void Free_room_is_told_from_any_place_and_in_any_order()
    {
        var volume = Empty(1000);
        var room = new FreeRoom(volume, default);
        long all = volume.Clusters * volume.Cluster;
        foreach (long at in new long[] { 0, 500, 3, 999, 500 })
        {
            var e = Assert.Single(room.From(at, long.MaxValue / 2));
            Assert.Equal((volume.ClusterBase + at * volume.Cluster, all - at * volume.Cluster), (e.Offset, e.Length));
        }
        Assert.Empty(room.From(volume.Clusters, 1 << 20));
        Assert.Equal(3 * volume.Cluster, Assert.Single(room.From(10, 2 * volume.Cluster + 1)).Length);
    }

    [Fact]
    public void Every_kind_that_may_be_huge_is_looked_for() => Assert.All(new[] { "mp4", "mkv", "avi", "ts", "zip" }, f => { Assert.True(FileCheck.MayBeHuge(f)); Assert.Contains(f, FileCheck.Searchable); });
}
