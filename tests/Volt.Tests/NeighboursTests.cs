using System.IO;
using Volt.Windows.Recovery;

namespace Volt.Tests;

public class NeighboursTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Cluster = 4096;
    private static readonly DateTime Day = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>A card whose pictures are written cluster by cluster, as on a real one.</summary>
    private sealed class Card(int clusters)
    {
        public byte[] Data { get; } = new byte[clusters * Cluster];
        public List<Neighbours.Lost> Files { get; } = [];
        public HashSet<uint> InUse { get; } = [];
        public HashSet<uint> Lists { get; } = [];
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
            var n = new Neighbours(new MemorySource(Data), (uint)clusters, Cluster, c => c < clusters && !InUse.Contains(c), c => (long)c * Cluster, patience ?? TimeSpan.FromMinutes(1), default, TimeSpan.FromMinutes(1)) { Lists = Lists };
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

    /// <summary>
    /// Music has no mark at its end; it counts as whole when the next file begins right behind it. Behind the last file of a folder
    /// lies the list of the next folder instead, and the space of that file was taken for free.
    /// </summary>
    [Fact]
    public void A_list_of_a_folder_ends_the_file_before_it()
    {
        var card = new Card(100);
        card.Write(Row(30, 10), 1, "dat");
        card.Lists.Add(40);
        var late = card.Write([.. Row(25, 5), .. Row(41, 5)], 9);
        Assert.Equal(late, card.Of(card.Solve(), 1));
    }

    /// <summary>
    /// Long ago a text lay where a photo is now. Texts have no mark at their beginning, so Volt believed it was still there; it cut the
    /// space of the photo in two, and 60 of 200 photos in pieces were not put together on a card that had been used for years.
    /// </summary>
    [Fact]
    public void A_text_that_was_written_over_is_in_nobodys_way()
    {
        var card = new Card(200);
        for (uint i = 0; i < 6; i++) card.Write(Row(10 + i * 10, 10), (int)i + 10); // 10..69, of which the second and the fourth go
        var late = card.Write([.. Row(40, 10), .. Row(20, 5)], 30); // the rest lies before the beginning
        // Both of these are older than the photo that lies on top of them.
        card.Files.Add(new(22, 9000, "txt", Day));
        card.Files.Add(new(45, 5000, "txt", Day));
        Assert.Equal(late, card.Of(card.Solve(), 6));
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

    private static byte[] Jpeg(int seed, int width, int height)
    {
        var r = new Random(seed);
        var pixels = new byte[width * height * 3];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(60 + i / width % 90 + r.Next(70));
        var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgr24, null, pixels, width * 3)));
        using var m = new MemoryStream();
        encoder.Save(m);
        return m.ToArray();
    }

    /// <summary>With only the end to go by, a picture in three pieces was put together with a foreign middle.</summary>
    [Fact]
    public void A_picture_is_followed_through_any_number_of_pieces()
    {
        const int clusters = 900;
        var data = new byte[clusters * Cluster];
        new Random(7).NextBytes(data);
        var files = new List<Neighbours.Lost>();
        List<uint> Put(byte[] content, uint[] at, int hour)
        {
            int need = (content.Length + Cluster - 1) / Cluster;
            var own = at.Take(need).ToList();
            Assert.Equal(need, own.Count);
            for (int i = 0; i < need; i++) content.AsSpan(i * Cluster, Math.Min(Cluster, content.Length - i * Cluster)).CopyTo(data.AsSpan((int)own[i] * Cluster));
            files.Add(new(own[0], content.Length, "jpg", Day.AddHours(hour)));
            return own;
        }
        // Whole pictures leave gaps of 12, 9 and more clusters; another one that lies in pieces is in the way.
        var neighbours = new List<uint>();
        uint place = 10;
        foreach (int gap in new[] { 12, 9, 20, 300 })
        {
            byte[] whole = Jpeg(gap, 200, 160);
            var own = Put(whole, Row(place, 100), 1);
            place = own[^1] + 1;
            neighbours.Add(place);
            place += (uint)gap;
        }
        byte[] large = Jpeg(50, 640, 560);
        int size = (large.Length + Cluster - 1) / Cluster;
        Assert.InRange(size, 24, 250);
        var cut = Put(large, [.. Row(neighbours[1], 9), .. Row(neighbours[0], 12), .. Row(neighbours[3], 300)], 9);
        var n = new Neighbours(new MemorySource(data), clusters, Cluster, c => c < clusters, c => (long)c * Cluster, TimeSpan.FromMinutes(1), default, TimeSpan.FromMinutes(1));
        // Something contiguous has to be disputed for the search to begin: the large one runs through its neighbours.
        n.FindWhole(files);
        Assert.Equal(cut, n.GoAround().GetValueOrDefault((files[^1].Start, files[^1].Size)));
    }

    [Fact]
    public void A_set_of_clusters_takes_one_bit_for_each()
    {
        var set = new ClusterSet(8_000_000);
        set.UnionWith([2, 9, 7_999_999]);
        var copy = set.Copy();
        set.Add(100);
        Assert.Equal([2u, 9, 100, 7_999_999], new uint[] { 2, 3, 9, 100, 101, 7_999_999, 8_000_000, uint.MaxValue }.Where(set.Contains));
        Assert.False(copy.Contains(100));
        Assert.True(copy.Contains(9));
    }

    [Fact]
    public void A_changed_byte_in_a_png_is_noticed()
    {
        var pixels = new byte[200 * 200 * 3];
        new Random(1).NextBytes(pixels);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(200, 200, 96, 96, System.Windows.Media.PixelFormats.Bgr24, null, pixels, 600)));
        using var m = new MemoryStream();
        encoder.Save(m);
        byte[] png = m.ToArray();
        Assert.True(FileCheck.Complete("png", new MemoryStream(png)));
        png[png.Length / 2] ^= 1;
        Assert.False(FileCheck.Complete("png", new MemoryStream(png)));
        Assert.False(FileCheck.Complete("png", new MemoryStream(png[..(png.Length / 2)])));
    }

    /// <summary>Documents of Office are archives with a checksum for each part.</summary>
    [Fact]
    public void A_document_in_three_pieces_is_told_by_its_checksums()
    {
        const int clusters = 400;
        var data = new byte[clusters * Cluster];
        var r = new Random(5);
        r.NextBytes(data);
        byte[] Document(int size)
        {
            using var m = new MemoryStream();
            using (var z = new System.IO.Compression.ZipArchive(m, System.IO.Compression.ZipArchiveMode.Create, true))
                foreach (string name in new[] { "[Content_Types].xml", "word/document.xml", "word/media/image1.png" })
                {
                    var part = new byte[size / 3];
                    r.NextBytes(part);
                    using var e = z.CreateEntry(name).Open();
                    e.Write(part);
                }
            return m.ToArray();
        }
        var files = new List<Neighbours.Lost>();
        List<uint> Put(byte[] content, IEnumerable<uint> at, int hour)
        {
            var own = at.Take((content.Length + Cluster - 1) / Cluster).ToList();
            for (int i = 0; i < own.Count; i++) content.AsSpan(i * Cluster, Math.Min(Cluster, content.Length - i * Cluster)).CopyTo(data.AsSpan((int)own[i] * Cluster));
            files.Add(new(own[0], content.Length, "docx", Day.AddHours(hour)));
            return own;
        }
        // Whole ones at 10, 40 and 70 with gaps of different size behind them; the late one takes the largest gap first.
        uint a = Put(Document(20 * Cluster), Row(10, 40), 1)[^1] + 1, b = Put(Document(20 * Cluster), Row(a + 9, 40), 1)[^1] + 1, c = Put(Document(20 * Cluster), Row(b + 14, 40), 1)[^1] + 1;
        var late = Put(Document(30 * Cluster), [.. Row(b, 14), .. Row(a, 9), .. Row(c, 60)], 9);
        Assert.InRange(late.Count, 24, 80);
        var n = new Neighbours(new MemorySource(data), clusters, Cluster, x => x < clusters, x => (long)x * Cluster, TimeSpan.FromMinutes(1), default, TimeSpan.FromMinutes(1));
        n.FindWhole(files);
        Assert.Equal(late, n.GoAround().GetValueOrDefault((files[^1].Start, files[^1].Size)));
    }

    [Fact]
    public void A_foreign_piece_gives_itself_away()
    {
        byte[] one = Jpeg(1, 300, 300), other = Jpeg(2, 500, 200);
        int half = one.Length / 2 / 512 * 512;
        JpegTrail.Outcome Follow(byte[] d)
        {
            var trail = new JpegTrail(new MemorySource(d), c => c * 512L, 512, [.. Row(0, (d.Length + 511) / 512)], d.Length);
            Assert.True(trail.Begin(out var state));
            return trail.Go(ref state, d.Length);
        }
        Assert.Equal(JpegTrail.Outcome.Finished, Follow(one));
        Assert.NotEqual(JpegTrail.Outcome.Finished, Follow([.. one[..half], .. other[half..]]));
        Assert.Equal(JpegTrail.Outcome.Reached, Follow(one[..half]));
        Assert.False(new JpegTrail(new MemorySource(new byte[4096]), c => c * 512L, 512, [.. Row(0, 8)], 4096).Begin(out _));
        var random = new Random(3);
        for (int i = 0; i < 300; i++) // damaged headers never throw
        {
            var bad = (byte[])one.Clone();
            for (int k = 0; k < 4; k++) bad[random.Next(700)] = (byte)random.Next(256);
            var trail = new JpegTrail(new MemorySource(bad), c => c * 512L, 512, [.. Row(0, (bad.Length + 511) / 512)], bad.Length);
            if (trail.Begin(out var state)) trail.Go(ref state, bad.Length);
        }
    }

    /// <summary>
    /// A drive that Windows has filled over and over: every third picture goes, new ones take the gaps, the largest first. Nearly half
    /// of what is left lies in pieces. What counts most is that no picture is put together wrongly.
    /// </summary>
    [Fact]
    public void On_a_very_broken_drive_answers_are_right_or_missing()
    {
        const int size = 512, clusters = 40_000;
        int two = 0, twoRight = 0, wrong = 0, whole = 0, cut = 0, right = 0;
        for (int seed = 1; seed <= 4; seed++)
        {
            var r = new Random(seed);
            var data = new byte[clusters * size];
            var owner = new int[clusters];
            Array.Fill(owner, -1);
            var files = new List<(Neighbours.Lost File, uint[] Own)>();
            uint hint = 5;
            List<(uint From, uint Length)> Free()
            {
                var l = new List<(uint, uint)>();
                uint s = 0;
                for (uint c = 2; c <= clusters; c++) { bool f = c < clusters && owner[c] < 0; if (f && s == 0) s = c; if (!f && s != 0) { l.Add((s, c - s)); s = 0; } }
                return l;
            }
            bool Write(int i)
            {
                byte[] b = Jpeg(seed * 10_000 + i, r.Next(160, 290), r.Next(160, 290));
                uint need = (uint)((b.Length + size - 1) / size);
                if (Free().Sum(x => x.Length) < need + 200) return false;
                var own = new List<uint>();
                while (own.Count < need)
                {
                    uint left = need - (uint)own.Count;
                    var free = Free();
                    var fit = free.Where(x => x.Length >= left).OrderBy(x => x.From >= hint ? 0 : 1).ThenBy(x => x.From).ToList();
                    var (from, length) = fit.Count > 0 ? (fit[0].From, left) : free.MaxBy(x => x.Length);
                    for (uint k = 0; k < length; k++) { own.Add(from + k); owner[from + k] = i; }
                    hint = from + length;
                }
                for (int k = 0; k < own.Count; k++) { data.AsSpan((int)own[k] * size, size).Clear(); b.AsSpan(k * size, Math.Min(size, b.Length - k * size)).CopyTo(data.AsSpan((int)own[k] * size)); }
                files.Add((new(own[0], b.Length, "jpg", Day.AddSeconds(i)), [.. own]));
                return true;
            }
            int n = 0;
            while (Write(n)) n++;
            var gone = new HashSet<int>();
            for (int i = 2; i < n; i += 3) { gone.Add(i); foreach (uint c in files[i].Own) owner[c] = -1; }
            while (Write(n)) n++;
            var s = new Neighbours(new MemorySource(data), clusters, size, c => c < clusters, c => (long)c * size, TimeSpan.FromMinutes(2), default, TimeSpan.FromMinutes(1));
            s.FindWhole(files.Select(f => f.File));
            var found = s.GoAround();
            for (int i = 0; i < n; i++)
            {
                if (gone.Contains(i)) continue;
                var (file, own) = files[i];
                int pieces = 1 + own.Zip(own.Skip(1)).Count(x => x.Second != x.First + 1);
                found.TryGetValue((file.Start, file.Size), out var got);
                if (pieces == 1) { if (got is not null) whole++; continue; }
                cut++;
                bool same = got is not null && got.SequenceEqual(own);
                if (same) right++; else if (got is not null) wrong++;
                if (pieces == 2) { two++; if (same) twoRight++; }
            }
        }
        string all = $"in pieces {cut}: right {right}, wrong {wrong}; of two pieces {twoRight} of {two}; whole ones changed {whole}";
        Assert.True(cut > 200 && whole == 0 && wrong <= cut / 50 && twoRight >= two * 0.95 && right >= cut * 0.8, all);
        output.WriteLine(all);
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
