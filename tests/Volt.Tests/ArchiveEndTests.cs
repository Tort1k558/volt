using System.IO.Compression;
using Volt.Windows.Recovery;

namespace Volt.Tests;

public class ArchiveEndTests
{
    /// <summary>Written in one go, as macOS, browsers and servers do: the length of a part follows behind it.</summary>
    private sealed class OneWay(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }

    private static byte[] Archive(string comment = "")
    {
        var m = new MemoryStream();
        using (var zip = new ZipArchive(new OneWay(m), ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.Comment = comment;
            foreach (string name in new[] { "a.bin", "b.bin" }) { var data = new byte[30_000]; new Random(name[0]).NextBytes(data); using var s = zip.CreateEntry(name, CompressionLevel.NoCompression).Open(); s.Write(data); }
        }
        return m.ToArray();
    }

    /// <summary>The same with the end records of large archives; the short one says nothing then.</summary>
    private static byte[] Large(byte[] plain)
    {
        int end = plain.AsSpan().LastIndexOf("PK\x05\x06"u8);
        uint size = BitConverter.ToUInt32(plain, end + 12), offset = BitConverter.ToUInt32(plain, end + 16);
        var record = new byte[76];
        BitConverter.GetBytes(0x06064B50).CopyTo(record, 0);
        BitConverter.GetBytes(44L).CopyTo(record, 4);
        BitConverter.GetBytes((long)size).CopyTo(record, 40);
        BitConverter.GetBytes((long)offset).CopyTo(record, 48);
        BitConverter.GetBytes(0x07064B50).CopyTo(record, 56);
        BitConverter.GetBytes((long)end).CopyTo(record, 64);
        BitConverter.GetBytes(1).CopyTo(record, 72);
        var last = plain[end..];
        last.AsSpan(8, 12).Fill(0xFF);
        return [.. plain[..end], .. record, .. last];
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(false, "a comment")]
    [InlineData(true, "")]
    public void The_end_of_an_archive_tells_where_it_begins(bool large, string comment)
    {
        var archive = large ? Large(Archive()) : Archive(comment);
        var data = new byte[1 << 20];
        archive.CopyTo(data, 8 * 4096);
        var source = new MemorySource(data);
        var sweep = FreeSweep.Run(new UnknownVolume(source), source, (_, _) => { }, default);
        Assert.Equal(8 * 4096 + archive.Length, sweep.Archives[8 * 4096]);
    }

    /// <summary>Four megabytes are read at a time; the end may lie on both sides of the cut.</summary>
    [Theory]
    [InlineData(-2)]
    [InlineData(-30)]
    [InlineData(1)]
    [InlineData(40)]
    public void An_end_that_is_cut_in_two_is_found(int shift)
    {
        var archive = Large(Archive());
        int end = archive.AsSpan().LastIndexOf("PK\x05\x06"u8), begin = (4 << 20) + shift - end;
        var data = new byte[5 << 20];
        archive.CopyTo(data, begin);
        var source = new MemorySource(data);
        Assert.Equal(begin + archive.Length, FreeSweep.Run(new UnknownVolume(source), source, (_, _) => { }, default).Archives[begin]);
    }

    [Fact]
    public void Noise_that_looks_like_an_end_says_nothing()
    {
        var data = new byte[1 << 20];
        "PK\x05\x06"u8.CopyTo(data);
        "PK\x05\x06"u8.CopyTo(data.AsSpan(5000));
        data.AsSpan(5012, 8).Fill(0x7F);
        "PK\x05\x06"u8.CopyTo(data.AsSpan(data.Length - 4));
        var source = new MemorySource(data);
        Assert.Empty(FreeSweep.Run(new UnknownVolume(source), source, (_, _) => { }, default).Archives);
    }
}
