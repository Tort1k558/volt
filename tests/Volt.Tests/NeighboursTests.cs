using Volt.Windows.Recovery;

namespace Volt.Tests;

public class NeighboursTests
{
    private const int Cluster = 4096;
    private static readonly DateTime Day = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>A card whose pictures are written cluster by cluster, as on a real one.</summary>
    private sealed class Card(int clusters)
    {
        public byte[] Data { get; } = new byte[clusters * Cluster];
        public List<Neighbours.Lost> Files { get; } = [];
        public HashSet<uint> InUse { get; } = [];
        private readonly Random _random = new(4);

        public uint[] Write(uint[] places, int hour, string extension = "jpg")
        {
            var content = new byte[places.Length * Cluster - 1000 - hour * 16]; // every picture ends at another place inside its last cluster
            _random.NextBytes(content);
            if (extension == "jpg") { new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }.CopyTo(content, 0); new byte[] { 0xFF, 0xD9 }.CopyTo(content, content.Length - 2); }
            for (int i = 0; i < places.Length; i++) content.AsSpan(i * Cluster, Math.Min(Cluster, content.Length - i * Cluster)).CopyTo(Data.AsSpan((int)places[i] * Cluster));
            Files.Add(new(places[0], content.Length, extension, Day.AddHours(hour)));
            return places;
        }

        public Dictionary<(uint, long), List<uint>> Solve(TimeSpan? patience = null)
        {
            var n = new Neighbours(new MemorySource(Data), (uint)clusters, Cluster, c => c < clusters && !InUse.Contains(c), c => (long)c * Cluster, patience ?? TimeSpan.FromMinutes(1), default);
            n.FindWhole(Files);
            return n.GoAround();
        }
        public List<uint>? Of(Dictionary<(uint, long), List<uint>> found, int file) => found.GetValueOrDefault((Files[file].Start, Files[file].Size));
    }
    private static uint[] Row(uint from, int count) => [.. Enumerable.Range(0, count).Select(i => from + (uint)i)];

    /// <summary>On a card with 207 pictures none of the 29 in pieces came back.</summary>
    [Fact]
    public void Pictures_in_the_gaps_of_deleted_ones_go_around_those_that_stayed()
    {
        var card = new Card(200);
        for (uint i = 0; i < 6; i++) card.Write(Row(10 + i * 10, 10), (int)i); // 10..69
        // The second and the fourth are deleted; two new ones fill the gaps 20..29 and 40..49 and go on behind the last.
        var first = card.Write([.. Row(20, 10), .. Row(40, 3)], 20);
        var second = card.Write([.. Row(43, 7), .. Row(70, 8)], 21);
        var found = card.Solve();
        Assert.Equal(first, card.Of(found, 6));
        Assert.Equal(second, card.Of(found, 7));
        Assert.Equal(2, found.Count); // neither those in one piece nor those that are gone
    }

    [Fact]
    public void Existing_files_are_stepped_over_as_well()
    {
        var card = new Card(100);
        card.Write(Row(10, 5), 1); card.Write(Row(15, 5), 2);
        card.InUse.Add(8);
        var late = card.Write([6, 7, 9, 20, 21], 9);
        Assert.Equal(late, card.Of(card.Solve(), 2));
    }

    /// <summary>As Windows did it on a real FAT32: the largest gap first, and the rest at the edge of another one.</summary>
    [Fact]
    public void Windows_takes_the_largest_gap_and_puts_the_rest_elsewhere()
    {
        var card = new Card(200);
        for (uint i = 0; i < 8; i++) card.Write(Row(10 + i * 10, 10), (int)i); // 10..89, of which the second, fourth and seventh go
        var small = card.Write(Row(20, 4), 20);
        var first = card.Write([.. Row(70, 10), .. Row(24, 3)], 21); // behind the one before
        var second = card.Write([.. Row(40, 10), .. Row(27, 3)], 22); // and behind the first: known only when that is found
        var found = card.Solve();
        Assert.Equal(first, card.Of(found, 9));
        Assert.Equal(second, card.Of(found, 10));
        Assert.Null(card.Of(found, 8));
        Assert.Equal(small[0], card.Files[8].Start);
    }

    /// <summary>Raw pictures have no recognisable end: only their order in time counts.</summary>
    [Fact]
    public void Types_without_an_end_rely_on_the_time()
    {
        var card = new Card(100);
        card.Write(Row(10, 5), 5);
        var newer = card.Write([.. Row(7, 3), .. Row(15, 3)], 9, "bin");
        Assert.Equal(newer, card.Of(card.Solve(), 1));
        // The picture is newer than the other file, so it lies on top of it and nothing was gone around.
        var other = new Card(100);
        other.Write(Row(7, 6), 1, "bin");
        other.Write(Row(10, 5), 5);
        Assert.Empty(other.Solve());
    }

    [Fact]
    public void Without_certainty_nothing_changes()
    {
        var card = new Card(100);
        card.Write(Row(10, 5), 1);
        card.Write([.. Row(7, 3), .. Row(15, 3)], 9);
        card.Data.AsSpan(17 * Cluster + 2000, 1200).Clear(); // its end has been written over
        Assert.Empty(card.Solve());
        Assert.Empty(card.Solve(TimeSpan.Zero)); // no time
    }
}
