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
        private long _end = length;
        public void SetEnd(long end) => _end = end;
        public override long Length => _end;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int n = (int)Math.Min(buffer.Length, _end - Position);
            if (n <= 0) return 0;
            buffer[..n].Clear();
            foreach (var (at, data) in pieces)
                for (long i = Math.Max(at, Position); i < Math.Min(at + data.Length, Position + n); i++) buffer[(int)(i - Position)] = data[i - at];
            Position += n;
            return n;
        }
        public override long Seek(long offset, System.IO.SeekOrigin origin) => Position = origin switch { System.IO.SeekOrigin.Begin => offset, System.IO.SeekOrigin.Current => Position + offset, _ => _end + offset };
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

    [Fact]
    public void What_is_left_of_a_long_recording_is_not_called_whole()
    {
        var (whole, ends) = Recording(12, 12);
        whole.SetEnd(ends[^1]);
        Assert.True(FileCheck.Complete("mkv", whole));
        var (cut, some) = Recording(30, 3);
        cut.SetEnd(some[2]);
        Assert.False(FileCheck.Complete("mkv", cut));
    }

    /// <summary>As FFmpeg writes them: the header points to an index in every part of the film.</summary>
    private static byte[] LongAvi(out int second)
    {
        static byte[] Chunk(string name, byte[] data) => [.. System.Text.Encoding.ASCII.GetBytes(name), .. BitConverter.GetBytes(data.Length), .. data, .. new byte[data.Length & 1]];
        static byte[] List(string kind, string name, params byte[][] parts) => Chunk(kind, [.. System.Text.Encoding.ASCII.GetBytes(name), .. parts.SelectMany(p => p)]);
        static byte[] Film(long one, long two)
        {
            byte[] index = [4, 0, 0, 0, .. BitConverter.GetBytes(2), .. "00dc"u8, .. new byte[12], .. BitConverter.GetBytes(one), .. new byte[8], .. BitConverter.GetBytes(two), .. new byte[8]];
            byte[] pictures = Chunk("00dc", new byte[2000]), places = Chunk("ix00", new byte[32]);
            byte[] first = List("RIFF", "AVI ", List("LIST", "hdrl", Chunk("avih", new byte[56]), List("LIST", "strl", Chunk("strh", new byte[56]), Chunk("indx", index))), List("LIST", "movi", pictures, places), Chunk("idx1", new byte[16]));
            return [.. first, .. List("RIFF", "AVIX", List("LIST", "movi", pictures, places))];
        }
        var draft = Film(0, 0);
        int a = draft.AsSpan().IndexOf("ix00"u8);
        second = draft.AsSpan().LastIndexOf("ix00"u8);
        return Film(a, second);
    }

    [Fact]
    public void A_long_avi_with_a_part_overwritten_is_not_called_whole()
    {
        var film = LongAvi(out int second);
        Assert.Equal(film.Length, FileCheck.Measure("avi", new System.IO.MemoryStream(film)));
        Assert.True(FileCheck.Complete("avi", new System.IO.MemoryStream(film)));
        film.AsSpan(second - 500, 540).Fill(0xA7);
        Assert.False(FileCheck.Complete("avi", new System.IO.MemoryStream(film)));
        var other = LongAvi(out _);
        other.AsSpan(other.AsSpan().IndexOf("idx1"u8) - 100, 120).Fill(0xA7);
        Assert.False(FileCheck.Complete("avi", new System.IO.MemoryStream(other)));
    }

    /// <summary>In pieces between other files: the header is right and the length fits, but the blocks lead to something else.</summary>
    [Fact]
    public void A_recording_whose_blocks_lead_nowhere_is_not_called_whole()
    {
        var (whole, ends) = Recording(6, 6);
        whole.SetEnd(ends[5]);
        Assert.True(FileCheck.Complete("mkv", whole));
        var (scattered, _) = Recording(6, 3);
        scattered.SetEnd(ends[5]);
        Assert.False(FileCheck.Complete("mkv", scattered));
    }
}
