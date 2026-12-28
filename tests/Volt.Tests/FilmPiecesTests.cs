using System.Buffers.Binary;
using System.Text;
using Volt.Windows.Recovery;

namespace Volt.Tests;

public class FilmPiecesTests
{
    private const int Cluster = 32 << 10;
    private static byte[] Box(string name, params byte[][] inside)
    {
        var d = new byte[8 + inside.Sum(i => i.Length)];
        BinaryPrimitives.WriteInt32BigEndian(d, d.Length);
        Encoding.ASCII.GetBytes(name).CopyTo(d, 4);
        int at = 8;
        foreach (var i in inside) { i.CopyTo(d, at); at += i.Length; }
        return d;
    }
    private static byte[] Numbers(params int[] n) { var d = new byte[n.Length * 4]; for (int i = 0; i < n.Length; i++) BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(i * 4), n[i]); return d; }

    /// <summary>A film as cameras write it: pictures of very different size, the index at the end.</summary>
    private static byte[] Film(int seed, int pictures, int size)
    {
        var random = new Random(seed);
        byte[] type = Box("ftyp", "avc1"u8.ToArray(), new byte[8]);
        var data = new List<byte[]>();
        var sizes = new int[pictures]; var places = new int[pictures];
        int at = type.Length + 8;
        for (int i = 0; i < pictures; i++)
        {
            var p = new byte[size / 2 + random.Next(size)];
            random.NextBytes(p);
            BinaryPrimitives.WriteInt32BigEndian(p, p.Length - 4);
            p[4] = 0x41;
            (sizes[i], places[i]) = (p.Length, at);
            at += p.Length;
            data.Add(p);
        }
        byte[] table = Box("stbl", Box("stsd", Numbers(0, 1, 16), "avc1"u8.ToArray(), new byte[8]), Box("stsz", Numbers([0, 0, pictures, .. sizes])), Box("stsc", Numbers(0, 1, 1, 1, 1)), Box("stco", Numbers([0, pictures, .. places])));
        return [.. type, .. Box("mdat", [.. data]), .. Box("moov", Box("trak", Box("mdia", Box("minf", table))))];
    }

    /// <summary>Both films grow at the same time, as on the card of a camera.</summary>
    private static (List<byte[]> Drive, int[] A, int[] B) Card(byte[] a, byte[] b, int blockA, int blockB)
    {
        var drive = new List<byte[]>();
        List<int> placesA = [], placesB = [];
        void Write(byte[] film, List<int> places, int clusters)
        {
            for (int i = 0; i < clusters && (long)places.Count * Cluster < film.Length; i++)
            {
                var c = new byte[Cluster];
                film.AsSpan(places.Count * Cluster, Math.Min(Cluster, film.Length - places.Count * Cluster)).CopyTo(c);
                places.Add(drive.Count);
                drive.Add(c);
            }
        }
        while ((long)placesA.Count * Cluster < a.Length || (long)placesB.Count * Cluster < b.Length) { Write(a, placesA, blockA); Write(b, placesB, blockB); }
        for (int i = 0; i < 40; i++) drive.Add(new byte[Cluster]);
        return (drive, [.. placesA], [.. placesB]);
    }

    private static int[]? Find(List<byte[]> drive, int start, long size, params int[] others) =>
        new FilmPieces((n, offset, to, _) => drive[start + n].AsSpan(offset, to.Length).CopyTo(to), drive.Count - start, Cluster, n => others.Contains(start + n)).Find(size, default)?.Select(n => n + start).ToArray();

    [Theory]
    [InlineData(32, 8)]
    [InlineData(128, 16)]
    public void Two_films_written_together_are_told_apart(int blockA, int blockB)
    {
        byte[] a = Film(1, 300, 90_000), b = Film(2, 300, 14_000);
        var (drive, placesA, placesB) = Card(a, b, blockA, blockB);
        Assert.Equal(placesA, Find(drive, placesA[0], a.Length, placesB[0]));
        var small = Find(drive, placesB[0], b.Length)!;
        // Its first cut is not marked by the beginning of another file; the few clusters between two pictures may be guessed wrong.
        Assert.True(small.Zip(placesB).Count(p => p.First != p.Second) <= placesB.Length / 50 + 1);
    }

    [Fact]
    public void Odd_blocks_cost_a_few_pictures_at_most()
    {
        byte[] a = Film(3, 400, 90_000), b = Film(4, 400, 14_000);
        var (drive, placesA, placesB) = Card(a, b, 100, 11);
        var found = Find(drive, placesA[0], a.Length, placesB[0])!;
        Assert.InRange(found.Zip(placesA).Count(p => p.First != p.Second), 0, placesA.Length / 50);
    }

    [Fact]
    public void What_cannot_be_told_is_left_as_it_was()
    {
        byte[] a = Film(5, 100, 60_000);
        var (whole, places, _) = Card(a, [], 1000, 1);
        Assert.Equal(places, Find(whole, 0, a.Length)); // one piece
        var (drive, _, _) = Card(a, Film(6, 100, 9_000), 16, 4);
        Assert.Null(Find(drive, 0, a.Length + 70 * Cluster)); // another size than the film has
        Assert.Null(Find([.. drive.Take(places.Length / 2)], 0, a.Length)); // the rest has been written over
        Assert.Null(Find(drive.Select(c => new byte[Cluster]).ToList(), 0, a.Length));
    }

    /// <summary>After formatting neither name nor length are known.</summary>
    [Fact]
    public void The_length_is_found_as_well()
    {
        byte[] a = Film(1, 300, 90_000), b = Film(2, 300, 14_000);
        var (drive, placesA, _) = Card(a, b, 32, 8);
        var film = new FilmPieces((n, offset, to, _) => drive[n].AsSpan(offset, to.Length).CopyTo(to), drive.Count, Cluster, n => n == 32);
        Assert.Equal(placesA, film.Find(0, default));
        Assert.Equal(a.Length, film.Size);
    }

    private sealed class Counting(byte[] data) : IBlockSource
    {
        public long Bytes;
        public long Length => data.Length;
        public long BadBytes => 0;
        public void Read(long offset, Span<byte> buffer) { Bytes += buffer.Length; new MemorySource(data).Read(offset, buffer); }
        public void Dispose() { }
    }

    /// <summary>Ten films of 2 GB whose index was gone took 77 seconds: each one read the same gigabytes again.</summary>
    [Fact]
    public void A_place_is_read_once_however_many_films_look_for_their_index()
    {
        var data = new byte[64 << 20];
        "moov"u8.CopyTo(data.AsSpan(40 << 20 | 104));
        var source = new Counting(data);
        var search = new FilmSearch(source, 0, Cluster, null, TimeSpan.FromMinutes(1));
        var places = Enumerable.Range(0, data.Length / Cluster).Select(i => (long)i * Cluster).ToList();
        Assert.Equal((40 << 20) / Cluster, search.Next(places, 1, 100));
        for (int i = 0; i < 50; i++) Assert.Equal(-1, search.Next(places, 1, 8 + i));
        Assert.Equal(data.Length, source.Bytes);
        // What the thorough search has found on its way is used without reading anything.
        var all = new List<long>();
        FilmSearch.Collect(data, 0, all);
        Assert.Equal((40 << 20) / Cluster, new FilmSearch(source, 0, Cluster, all, TimeSpan.FromMinutes(1)).Next(places, 1, 100));
        Assert.Equal(data.Length, source.Bytes);
        Assert.Equal(-1, new FilmSearch(source, 0, Cluster, null, TimeSpan.Zero).Next(places, 1, 100)); // out of time
    }

    /// <summary>
    /// Seen on a card with 60 films: Windows puts the later pieces far away and sometimes in front of the beginning, and another
    /// film has its index at the same place inside a cluster.
    /// </summary>
    [Theory]
    [InlineData(new[] { 5000, 100 })]        // further than three times the film
    [InlineData(new[] { 100, 5000 })]        // forward, then back in front of the beginning
    [InlineData(new[] { 100, 200 })]         // both in front
    [InlineData(new[] { 9000, 5000 })]       // ahead, then back, but still behind the beginning
    [InlineData(new[] { 5000, 3033 })]       // the last piece right behind the first one
    public void Pieces_lie_anywhere(int[] later)
    {
        byte[] a = Film(1, 120, 60_000), other = Film(9, 120, 60_000);
        const int start = 3000; int count = (a.Length + Cluster - 1) / Cluster;
        int[] cuts = [0, 32, 80, count], begin = [start, .. later];
        var random = new Random(3);
        var drive = Enumerable.Range(0, 12_000).Select(_ => Array.Empty<byte>()).ToArray();
        var expected = new int[count];
        for (int p = 0; p < 3; p++) for (int k = cuts[p]; k < cuts[p + 1]; k++)
        {
            expected[k] = begin[p] + k - cuts[p];
            var c = new byte[Cluster]; a.AsSpan(k * Cluster, Math.Min(Cluster, a.Length - k * Cluster)).CopyTo(c); drive[expected[k]] = c;
        }
        // The foreign index comes first on the way.
        int inside = a.AsSpan().LastIndexOf("moov"u8) - 4, from = other.AsSpan().LastIndexOf("moov"u8) - 4;
        var strange = new byte[Cluster]; other.AsSpan(from, Math.Min(other.Length - from, Cluster - inside % Cluster)).CopyTo(strange.AsSpan(inside % Cluster)); drive[start + 1000] = strange;
        var data = new byte[(long)drive.Length * Cluster];
        for (int i = 0; i < drive.Length; i++) drive[i].CopyTo(data, (long)i * Cluster);
        var source = new MemorySource(data);
        var places = Enumerable.Range(0, drive.Length).Select(i => (long)i * Cluster).ToList();
        foreach (bool known in new[] { false, true })
        {
            List<long>? all = null; if (known) FilmSearch.Collect(data, 0, all = []);
            var film = FilmPieces.On(source, places, start, Cluster, _ => false, new FilmSearch(source, 0, Cluster, all, TimeSpan.FromMinutes(5)));
            Assert.Equal(expected, film.Find(known ? 0 : a.Length, default)?.Select(n => (n + start) % places.Count));
            Assert.Equal(a.Length, film.Size);
        }
    }

    [Fact]
    public void Looking_for_indexes_can_be_stopped_and_tells_how_far_it_is()
    {
        var source = new MemorySource(new byte[32 << 20]);
        var places = Enumerable.Range(0, (32 << 20) / Cluster).Select(i => (long)i * Cluster).ToList();
        using var stop = new CancellationTokenSource();
        double told = -1;
        // Stopped after the first block that is read: the next one is not touched any more.
        var search = new FilmSearch(source, 0, Cluster, null, TimeSpan.FromMinutes(1), stop.Token, p => { told = p; stop.Cancel(); });
        Assert.Throws<OperationCanceledException>(() => search.Next(places, 1, 100));
        Assert.InRange(told, 0, 0.5);
    }

    [Fact]
    public void A_film_in_one_piece_is_recognised_without_a_search()
    {
        byte[] a = Film(5, 100, 60_000);
        var (whole, _, _) = Card(a, [], 1000, 1);
        var (apart, _, _) = Card(a, Film(6, 100, 9_000), 16, 4);
        foreach (var (drive, expected) in new[] { (whole, true), (apart, false) })
        {
            var source = new MemorySource([.. drive.SelectMany(c => c)]);
            Assert.Equal(expected, FilmPieces.On(source, Enumerable.Range(0, drive.Count).Select(i => (long)i * Cluster).ToList(), 0, Cluster, _ => false).Whole(a.Length));
        }
    }

    /// <summary>No camera writes like that; what counts is that nothing wrong is claimed.</summary>
    [Fact]
    public void Pieces_smaller_than_a_picture_are_given_up()
    {
        byte[] a = Film(1, 300, 90_000), b = Film(2, 300, 14_000);
        var (drive, placesA, placesB) = Card(a, b, 2, 2);
        Assert.Null(Find(drive, placesA[0], a.Length, placesB[0]));
    }

    [Fact]
    public void Damaged_films_never_throw()
    {
        var random = new Random(8);
        byte[] a = Film(7, 60, 30_000);
        var (drive, places, _) = Card(a, Film(8, 60, 9_000), 8, 4);
        for (int i = 0; i < 300; i++)
        {
            var bad = drive.Select(c => (byte[])c.Clone()).ToList();
            foreach (int k in new[] { 0, places[^1], random.Next(bad.Count) }) for (int j = 0; j < 6; j++) bad[k][random.Next(k == 0 ? 60 : Cluster)] = (byte)random.Next(256);
            _ = Find(bad, 0, a.Length);
        }
    }

    /// <summary>
    /// exFAT remembers the pieces of a deleted film. When a few of them had been overwritten, the same film was put together a second
    /// time from its content, which took five minutes and could not give anything better.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void A_film_whose_pieces_are_known_is_not_put_together_again(bool guessed, bool again)
    {
        byte[] a = Film(1, 300, 90_000), b = Film(2, 300, 14_000);
        var (drive, placesA, _) = Card(a, b, 32, 8);
        var data = drive.SelectMany(c => c).ToArray();
        var source = new MemorySource(data);
        var volume = new UnknownVolume(source);
        var sweep = FreeSweep.Run(volume, source, (_, _) => { }, default);
        long left = a.Length;
        var extents = new List<Extent>();
        foreach (int c in placesA) { extents.Add(new((long)c * Cluster, Math.Min(left, Cluster))); left -= Cluster; }
        var known = new LostFile { Name = "film.mp4", Size = a.Length, Source = LostSource.FileTable, State = LostState.Damaged, Guessed = guessed, Extents = extents, Blocks = source };
        var found = FileRecovery.Content(volume, source, sweep, [known], (_, _) => { }, default);
        Assert.Equal(again, found.Any(f => f.Extents[0].Offset == (long)placesA[0] * Cluster));
    }

    /// <summary>
    /// A film of packets seems to begin in every piece. Beside the one with its name, 15 scraps of it stood in the list. But another
    /// deleted film may lie over a part of it, and that one must not be hidden.
    /// </summary>
    [Theory]
    [InlineData(188, false)]
    [InlineData(192, false)]
    [InlineData(188, true)]
    [InlineData(192, true)]
    public void Pieces_of_a_film_that_is_listed_by_name_are_not_listed_again(int size, bool inStep)
    {
        byte[] Packets(int seed, int count)
        {
            var d = new byte[count * size];
            new Random(seed).NextBytes(d);
            for (int i = 0; i < count; i++) { int at = i * size + size - 188; (d[at], d[at + 1], d[at + 2], d[at + 3]) = (0x47, 0x40, (byte)(i == 0 ? 0 : 0x50), 0x10); } // a table comes first
            return d;
        }
        const int step = 4096, piece = 400;
        byte[] film = Packets(1, 5 * piece * step / size), other = Packets(2, 1000);
        var data = new byte[12 * piece * step];
        var extents = new List<Extent>();
        for (int p = 0; p * piece * step < film.Length; p++)
        {
            int from = p * piece * step, length = Math.Min(piece * step, film.Length - from), to = (p == 1 ? 9 : p * 2) * piece * step;
            film.AsSpan(from, length).CopyTo(data.AsSpan(to));
            extents.Add(new(to, length));
        }
        // Over the third piece; also where it is in step with it by chance.
        int behind = Enumerable.Range(100, 60).First(c => (2 * piece + c) * step % size == 0 == inStep), foreign = (4 * piece + behind) * step;
        other.CopyTo(data, foreign);
        var source = new MemorySource(data);
        var volume = new UnknownVolume(source);
        var sweep = FreeSweep.Run(volume, source, (_, _) => { }, default);
        List<long> Films(params LostFile[] known) => FileRecovery.Content(volume, source, sweep, [.. known], (_, _) => { }, default).Where(f => f.Extension is "ts" or "mts").Select(f => f.Extents[0].Offset).ToList();
        LostFile Known(bool guessed) => new() { Name = size == 188 ? "film.ts" : "film.m2ts", Size = film.Length, Source = LostSource.FileTable, State = LostState.Damaged, Guessed = guessed, Extents = extents, Blocks = source };
        Assert.True(Films().Count >= 5);
        Assert.True(Films(Known(guessed: true)).Count >= 5);
        Assert.Equal(foreign, Assert.Single(Films(Known(guessed: false))));
    }
}
