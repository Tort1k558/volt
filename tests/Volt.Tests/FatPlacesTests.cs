using System.Buffers.Binary;
using System.Text;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>
/// FAT32 forgets half of the place when a file is deleted. On a real drive with 200 000 small files the search had not ended after seven
/// minutes, because every file cost a read for each place it might be at. Counted here on a card that exists only as numbers.
/// </summary>
public class FatPlacesTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private sealed class Card : IBlockSource
    {
        private const int Cluster = 4096, Sector = 512, Reserved = 32, PerFolder = 126;
        private const long Total = 8L << 30;
        private readonly long _fat, _base;
        private readonly int[] _owner; // number of the file that begins in a cluster, or -1 for the inside of one
        private readonly Dictionary<long, byte[]> _blocks = [];
        public readonly Dictionary<int, uint> Places = [];
        public long Reads;

        public Card(int files, Func<int, int> clusters, Func<int, long> tick)
        {
            long total = Total / Sector;
            for (int i = 0; i < 4; i++) _fat = (((total - Reserved - 2 * _fat) / 8 + 2) * 4 + 511) / 512;
            _fat = (_fat + 3) / 4 * 4; // so that clusters begin at a multiple of 4096
            _base = (Reserved + 2 * _fat) * Sector;
            _owner = new int[(Total - _base) / Cluster + 2];
            int folders = (files + PerFolder - 1) / PerFolder, rootClusters = (folders * 32 + Cluster - 1) / Cluster;
            var boot = new byte[4096];
            boot[0] = 0xEB; boot[2] = 0x90;
            Encoding.ASCII.GetBytes("MSDOS5.0").CopyTo(boot, 3);
            (boot[12], boot[13], boot[14], boot[16], boot[21], boot[44], boot[48], boot[50], boot[66], boot[510], boot[511]) = (2, 8, Reserved, 2, 0xF8, 2, 1, 6, 0x29, 0x55, 0xAA);
            BinaryPrimitives.WriteUInt32LittleEndian(boot.AsSpan(32), (uint)total);
            BinaryPrimitives.WriteUInt32LittleEndian(boot.AsSpan(36), (uint)_fat);
            Encoding.ASCII.GetBytes("FAT32   ").CopyTo(boot, 82);
            _blocks[0] = boot;
            Link(0, 0x0FFFFFF8); Link(1, 0x0FFFFFFF);
            for (uint c = 0; c < rootClusters; c++) Link(2 + c, c + 1 < rootClusters ? 3 + c : 0x0FFFFFFF);
            uint next = (uint)(2 + rootClusters + folders);
            for (int f = 0; f < folders; f++)
            {
                uint own = (uint)(2 + rootClusters + f);
                Link(own, 0x0FFFFFFF);
                Entry(2, f, $"ALBUM{f:000}".PadRight(8)[..8] + "   ", true, own, 0, 0, false);
                Entry(own, 0, ".          ", true, own, 0, 0, false);
                Entry(own, 1, "..         ", true, 0, 0, 0, false);
            }
            for (int i = 0; i < files; i++)
            {
                int n = clusters(i);
                Places[i] = next;
                _owner[next] = i + 1;
                for (int k = 1; k < n; k++) _owner[next + k] = -1;
                Entry((uint)(2 + rootClusters + i / PerFolder), 2 + i % PerFolder, $"P{i:0000000}PNG", false, next, n * Cluster - 100, tick(i), true);
                next += (uint)n;
            }
        }

        private byte[] Block(long offset) => _blocks.TryGetValue(offset / 4096, out var b) ? b : _blocks[offset / 4096] = new byte[4096];
        private void Link(uint cluster, uint value)
        {
            foreach (long at in new[] { Reserved * 512L + cluster * 4L, (Reserved + _fat) * 512 + cluster * 4L }) BinaryPrimitives.WriteUInt32LittleEndian(Block(at).AsSpan((int)(at % 4096)), value);
        }
        /// <param name="tick">Hundredths of a second since the first of May.</param>
        private void Entry(uint folder, int index, string name, bool isFolder, uint start, int size, long tick, bool deleted)
        {
            var e = Block(_base + (folder - 2L + index / 128) * Cluster).AsSpan(index % 128 * 32, 32);
            Encoding.ASCII.GetBytes(name).CopyTo(e);
            e[11] = (byte)(isFolder ? 0x10 : 0x20);
            var t = new DateTime(2026, 5, 1).AddMilliseconds(tick * 10);
            ushort date = (ushort)((t.Year - 1980) << 9 | t.Month << 5 | t.Day), time = (ushort)(t.Hour << 11 | t.Minute << 5 | t.Second / 2);
            e[13] = (byte)(t.Second % 2 * 100 + t.Millisecond / 10);
            foreach (int at in new[] { 14, 22 }) { BinaryPrimitives.WriteUInt16LittleEndian(e[at..], time); BinaryPrimitives.WriteUInt16LittleEndian(e[(at + 2)..], date); }
            BinaryPrimitives.WriteUInt16LittleEndian(e[26..], (ushort)start);
            BinaryPrimitives.WriteInt32LittleEndian(e[28..], size);
            if (deleted) e[0] = 0xE5; else BinaryPrimitives.WriteUInt16LittleEndian(e[20..], (ushort)(start >> 16));
        }

        public long Length => Total;
        public long BadBytes => 0;
        public long OffsetOf(uint cluster) => _base + (cluster - 2L) * Cluster;
        public void Read(long offset, Span<byte> buffer)
        {
            if (offset >= _base) Interlocked.Increment(ref Reads);
            buffer.Clear();
            for (long at = offset; at < offset + buffer.Length;)
            {
                int inside = (int)(at % 4096), n = (int)Math.Min(4096 - inside, offset + buffer.Length - at);
                var to = buffer.Slice((int)(at - offset), n);
                if (_blocks.TryGetValue(at / 4096, out var block)) block.AsSpan(inside, n).CopyTo(to);
                else if (at >= _base && (at - _base) / Cluster + 2 is var c && c < _owner.Length && _owner[c] != 0)
                {
                    to.Fill(0x5A);
                    // The clusters begin at a multiple of 512, so a block of 4096 may hold the end of one and the beginning of the next.
                    int into = (int)((at - _base) % Cluster);
                    if (into == 0 && _owner[c] > 0) ((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10])[..Math.Min(8, n)].CopyTo(to);
                }
                at += n;
                // Never across the edge of a cluster in one step.
                if (at > _base && (at - _base) % Cluster is var over && over > 0 && over < n && !_blocks.ContainsKey((at - 1) / 4096))
                {
                    long edge = at - over;
                    var rest = buffer.Slice((int)(edge - offset), (int)over);
                    long d = (edge - _base) / Cluster + 2;
                    rest.Clear();
                    if (d < _owner.Length && _owner[d] != 0) { rest.Fill(0x5A); if (_owner[d] > 0) ((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10])[..Math.Min(8, rest.Length)].CopyTo(rest); }
                }
            }
        }
        public void Dispose() { }
    }

    [Theory]
    [InlineData("one after the other", 1, 0.3)]
    [InlineData("eight at once", 8, 0.3)]
    [InlineData("with large files between", 1, 0.3)]
    [InlineData("in another order than the time", 400, 1.5)]
    public void Small_files_are_found_with_few_reads(string how, int atOnce, double most)
    {
        const int files = 200_000;
        var random = new Random(3);
        bool large = how.StartsWith("with", StringComparison.Ordinal);
        // Three files in every hundredth of a second; writers side by side are not always in the order of the drive.
        var card = new Card(files, i => large && i % 9000 == 8999 ? 24_000 : 1 + i % 2, i => i / 3 + (atOnce > 1 ? random.Next(atOnce) : 0));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var volume = LostVolume.Open(card);
        var found = volume.Deleted(_ => { }, default);
        int right = 0, hidden = 0;
        foreach (var f in found)
        {
            int number = int.Parse(f.Name.AsSpan(1, 7), System.Globalization.CultureInfo.InvariantCulture);
            if (card.OffsetOf(card.Places[number]) == f.Position) right++;
        }
        // Windows writes 0 for the place of an empty file, and so does a file at an exact multiple of 65536: nobody can tell.
        hidden = card.Places.Values.Count(p => (p & 0xFFFF) == 0);
        output.WriteLine($"PLACES {how}: {found.Count} found, {right} at the right place, {(double)card.Reads / files:0.00} reads for each, {clock.ElapsedMilliseconds} ms");
        Assert.Equal(files - hidden, found.Count);
        Assert.InRange((double)card.Reads / files, 0, most);
        Assert.InRange(right, files * 0.99, files);
    }
}
