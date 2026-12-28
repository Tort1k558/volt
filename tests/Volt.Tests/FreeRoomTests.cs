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
    public void Every_kind_that_may_be_huge_is_looked_for() => Assert.All(new[] { "mkv", "avi", "ts", "zip" }, f => { Assert.True(FileCheck.MayBeHuge(f)); Assert.Contains(f, FileCheck.Searchable); });

    /// <summary>Something at a few places of a very long stream, and nothing in between.</summary>
    private sealed class Long(long length, List<(long At, byte[] Data)> pieces) : System.IO.Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int n = (int)Math.Min(buffer.Length, length - Position);
            if (n <= 0) return 0;
            buffer[..n].Clear();
            foreach (var (at, data) in pieces)
                for (long i = Math.Max(at, Position); i < Math.Min(at + data.Length, Position + n); i++) buffer[(int)(i - Position)] = data[i - at];
            Position += n;
            return n;
        }
        public override long Seek(long offset, System.IO.SeekOrigin origin) => Position = origin switch { System.IO.SeekOrigin.Begin => offset, System.IO.SeekOrigin.Current => Position + offset, _ => length + offset };
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private const long GB = 1L << 30;
    private static byte[] Block(uint name, long size) => [(byte)(name >> 24), (byte)(name >> 16), (byte)(name >> 8), (byte)name, 1, .. BitConverter.GetBytes(size).Reverse().Skip(1)];

    /// <returns>A recording whose header tells of <paramref name="told"/> blocks of a gigabyte, and where each of them ends.</returns>
    private static (Long Stream, List<long> Ends) Recording(int told, int there)
    {
        byte[] head = [0x1A, 0x45, 0xDF, 0xA3, 0x84, 1, 2, 3, 4];
        var pieces = new List<(long, byte[])> { (0, head), (head.Length, Block(0x18538067, told * (GB + 12))) };
        var ends = new List<long>();
        long at = head.Length + 12;
        for (int i = 0; i < there; i++) { pieces.Add((at, Block(0x1F43B675, GB))); ends.Add(at += GB + 12); }
        return (new Long(40 * GB, pieces), ends);
    }

    [Fact]
    public void A_long_recording_is_taken_as_a_whole()
    {
        var (stream, ends) = Recording(12, 12);
        Assert.Equal(ends[^1], FileCheck.Measure("mkv", stream));
    }

    [Fact]
    public void A_long_recording_that_was_overwritten_ends_where_its_pictures_end()
    {
        var (stream, ends) = Recording(30, 3);
        Assert.InRange(FileCheck.Measure("mkv", stream)!.Value, ends[1], ends[2]);
    }

    /// <summary>A film for television begins anew at every packet; looked into again and again, a long one took hours.</summary>
    [Fact]
    public void A_long_film_of_packets_is_found_once()
    {
        var data = new byte[6 << 20];
        new Random(3).NextBytes(data);
        for (int at = 0; at + 188 <= data.Length; at += 188) data[at] = 0x47;
        for (int i = 0; i < data.Length; i++) if (i % 188 != 0 && data[i] == 0x47) data[i] = 0;
        var source = new MemorySource(data);
        var volume = new UnknownVolume(source);
        var sweep = FreeSweep.Run(volume, source, (_, _) => { }, default);
        Assert.InRange(sweep.Starts.Count(x => x.Format == "ts"), 5, 100);
        var film = Assert.Single(FileRecovery.Content(volume, source, sweep, [], (_, _) => { }, default, ordinary: 1 << 20));
        Assert.InRange(film.Size, data.Length - 5000, data.Length);
    }

    /// <summary>Such a film seems to begin at a thousand places, which said more about the step of the files than all others together.</summary>
    [Fact]
    public void A_film_of_packets_does_not_hide_where_files_begin()
    {
        const int begin = 1024; // files begin 1024 bytes behind the grid of 4096
        var data = new byte[6 << 20];
        new Random(3).NextBytes(data.AsSpan(begin));
        for (int i = 0; begin + (i + 1) * 188 <= data.Length; i++)
        {
            var packet = data.AsSpan(begin + i * 188, 188);
            packet[0] = 0x47;
            packet[1] = (byte)(i > 0 && i % 1024 == 0 ? 0x80 : 0x40); // some that are marked as broken
            packet[3] = 0x10;
        }
        var source = new MemorySource(data);
        var volume = new UnknownVolume(source);
        volume.Align(FreeSweep.Run(volume, source, (_, _) => { }, default));
        Assert.Equal(begin, volume.ClusterBase);
    }

    [Fact]
    public void An_archive_whose_end_was_overwritten_is_not_whole()
    {
        byte[] list = [0x01, 0x04, 0x06, 0x00, 0x05];
        var sum = new Crc32();
        sum.Append(list);
        byte[] archive = [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 4, 0, 0, 0, 0, .. BitConverter.GetBytes(1000L), .. BitConverter.GetBytes((long)list.Length), .. BitConverter.GetBytes(sum.GetCurrentHashAsUInt32()), .. new byte[1000], .. list, .. new byte[500]];
        Assert.Equal(32 + 1000 + list.Length, FileCheck.Measure("7z", new System.IO.MemoryStream(archive)));
        archive[32 + 1000 + 1] ^= 1;
        Assert.Null(FileCheck.Measure("7z", new System.IO.MemoryStream(archive)));
    }
}
