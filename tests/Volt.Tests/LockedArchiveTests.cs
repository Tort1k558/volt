using System.IO;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>RAR archives with a password and hidden names say nothing about their length, and so they were not found by content.</summary>
public class LockedArchiveTests
{
    private static byte[] Noise(int length, int seed) { var d = new byte[length]; new Random(seed).NextBytes(d); return d; }

    /// <param name="five">The format since 2013.</param>
    private static byte[] Archive(bool five, int length) => five
        ? [.. "Rar!\u001A\u0007\u0001\0"u8, 1, 2, 3, 4, 0x21, 4, 0, 0, 1, 15, .. Noise(28, 1), .. Noise(length, 2)]
        : [.. "Rar!\u001A\u0007\0"u8, 0xCE, 0x99, 0x73, 0x80, 0, 13, 0, 0, 0, 0, 0, 0, 0, .. Noise(length, 3)];

    [Theory]
    [InlineData(false, 100_000)]
    [InlineData(true, 100_000)]
    [InlineData(true, 700)]
    [InlineData(false, 65_516)]
    public void It_goes_on_until_something_else_is_seen(bool five, int length)
    {
        var file = Archive(five, length);
        Assert.Equal("rar", FileCheck.Detect(file));
        int room = (file.Length + 4095) / 4096 * 4096;
        // Zeros up to the end of its cluster, then nothing or another file.
        foreach (byte[] behind in new[] { new byte[9000], [.. "%PDF-1.7"u8, .. Noise(9000, 4)], [0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10, .. Noise(9000, 5)] })
        {
            var all = new byte[room + behind.Length];
            file.CopyTo(all, 0);
            behind.CopyTo(all, room);
            Assert.InRange(FileCheck.Measure("rar", new MemoryStream(all))!.Value, file.Length, file.Length + 512);
        }
        Assert.Equal(file.Length, FileCheck.Measure("rar", new MemoryStream(file)));
        Assert.Null(FileCheck.Complete("rar", new MemoryStream(file))); // nobody can check it without the password
    }

    [Fact]
    public void Only_the_beginning_is_no_archive()
    {
        foreach (bool five in new[] { false, true })
        {
            var all = new byte[8192];
            Archive(five, 100)[..40].CopyTo(all, 0);
            Assert.Null(FileCheck.Measure("rar", new MemoryStream(all)));
        }
    }

    [Fact]
    public void Kinds_that_share_a_container_get_their_own_extension()
    {
        byte[] Mkv(string type) => [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 1, 0x42, 0x82, 0x84, .. System.Text.Encoding.ASCII.GetBytes(type), .. new byte[80]];
        Assert.Equal("webm", FileCheck.Extension("mkv", new MemoryStream(Mkv("webm"))));
        Assert.Equal("mkv", FileCheck.Extension("mkv", new MemoryStream(Mkv("matroska"))));
        byte[] Ogg(string type) => [.. "OggS"u8, .. new byte[24], .. System.Text.Encoding.ASCII.GetBytes(type), .. new byte[80]];
        Assert.Equal("opus", FileCheck.Extension("ogg", new MemoryStream(Ogg("OpusHead"))));
        Assert.Equal("ogg", FileCheck.Extension("ogg", new MemoryStream(Ogg("\u0001vorbis"))));
    }

    [Fact]
    public void A_picture_that_was_cut_off_does_not_hide_the_next_one() => Assert.True(FileCheck.Claimed("rw2"));
}
