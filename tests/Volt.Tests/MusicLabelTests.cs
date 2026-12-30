using System.Buffers.Binary;
using System.IO;
using Volt.Windows.Recovery;

namespace Volt.Tests;

public class MusicLabelTests
{
    /// <summary>128 kbit/s at 44.1 kHz: 417 bytes a piece.</summary>
    private static byte[] Sound(int pieces)
    {
        var d = new byte[pieces * 417];
        for (int i = 0; i < pieces; i++) { d.AsSpan(i * 417, 417).Fill(0x55); new byte[] { 0xFF, 0xFB, 0x90, 0x00 }.CopyTo(d, i * 417); }
        return d;
    }

    private static byte[] Ape(int content) => [.. "APETAGEX"u8, .. BitConverter.GetBytes(2000), .. BitConverter.GetBytes(content + 32), .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(0xA0000000), .. new byte[8],
        .. Enumerable.Repeat((byte)'x', content), .. "APETAGEX"u8, .. BitConverter.GetBytes(2000), .. BitConverter.GetBytes(content + 32), .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(0x80000000), .. new byte[8]];
    private static byte[] Old() => [.. "TAGSong"u8, .. new byte[121]];
    private static byte[] Lyrics() => [.. "LYRICSBEGININD0000200LYR00004la la000025LYRICS200"u8];

    [Fact]
    public void What_music_programs_write_behind_a_song_belongs_to_it()
    {
        foreach (byte[] behind in new[] { [], Old(), Ape(5000), [.. Ape(5000), .. Old()], [.. Ape(60), .. Lyrics(), .. Old()], Lyrics() })
        {
            byte[] song = [.. Sound(40), .. behind];
            Assert.Equal(song.Length, FileCheck.Measure("mp3", new MemoryStream([.. song, .. new byte[5000]])));
        }
        // Not whole, or a length that cannot be: the song alone.
        int alone = Sound(40).Length;
        Assert.Equal(alone, FileCheck.Measure("mp3", new MemoryStream([.. Sound(40), .. Ape(5000)[..900]])));
        Assert.Equal(alone, FileCheck.Measure("mp3", new MemoryStream([.. Sound(40), .. "LYRICSBEGIN"u8, .. new byte[5000]])));
    }

    private static byte[] Box(string name, params byte[][] parts)
    {
        byte[] content = [.. parts.SelectMany(p => p)], size = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, content.Length + 8);
        return [.. size, .. System.Text.Encoding.ASCII.GetBytes(name), .. content];
    }

    [Theory]
    [InlineData("isom", "soun", null, "m4a")]
    [InlineData("isom", "soun", "vide", "mp4")]
    [InlineData("mp42", "vide", "soun", "mp4")]
    [InlineData("mp42", "vide", null, "mp4")]
    [InlineData("isom", "text", null, "mp4")]
    public void Music_with_the_mark_of_a_film_is_music(string brand, string first, string? second, string expected)
    {
        byte[] Track(string kind) => Box("trak", Box("mdia", Box("hdlr", new byte[8], System.Text.Encoding.ASCII.GetBytes(kind), new byte[13])));
        byte[] file = [.. Box("ftyp", System.Text.Encoding.ASCII.GetBytes(brand), new byte[8]), .. Box("mdat", new byte[3000]), .. Box("moov", Track(first), second is null ? [] : Track(second))];
        Assert.Equal(expected, FileCheck.Extension("mp4", new MemoryStream(file)));
    }
}
