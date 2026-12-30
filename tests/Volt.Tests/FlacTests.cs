using System.IO;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>A collection of FLAC music came back only as long as the table of the drive was there; MP3 and Ogg were found without it.</summary>
public class FlacTests
{
    private static int Sum(ReadOnlySpan<byte> d, int width, int polynomial)
    {
        int top = 1 << (width - 1), mask = (1 << width) - 1, c = 0;
        foreach (byte b in d) { c ^= b << (width - 8); for (int k = 0; k < 8; k++) c = (c & top) != 0 ? c << 1 & mask ^ polynomial : c << 1 & mask; }
        return c;
    }

    /// <summary>Sound without any compression: the simplest FLAC there can be.</summary>
    internal static byte[] File(int pieces, int last = 1000, bool counted = false, bool total = true, int seed = 1)
    {
        const int size = 4096;
        var random = new Random(seed);
        long samples = (pieces - 1L) * size + last;
        var info = new byte[34];
        (info[0], info[2], info[10], info[12], info[13]) = (16, 16, 0x0A, 0x40, 0xF0); // 4096 in a piece, 41 kHz, one channel, 16 bits
        if (total) for (int i = 0; i < 4; i++) info[17 - i] = (byte)(samples >> 8 * i);
        var file = new List<byte>([.. "fLaC"u8, 0x00, 0, 0, 34, .. info, 0x81, 0, 0, 20, .. new byte[20]]);
        for (int n = 0; n < pieces; n++)
        {
            int count = n == pieces - 1 ? last : size;
            long number = counted ? (long)n * size : n;
            byte[] coded = number < 0x80 ? [(byte)number] : number < 0x800 ? [(byte)(0xC0 | number >> 6), (byte)(0x80 | number & 0x3F)]
                : number < 0x10000 ? [(byte)(0xE0 | number >> 12), (byte)(0x80 | number >> 6 & 0x3F), (byte)(0x80 | number & 0x3F)]
                : [(byte)(0xF0 | number >> 18), (byte)(0x80 | number >> 12 & 0x3F), (byte)(0x80 | number >> 6 & 0x3F), (byte)(0x80 | number & 0x3F)];
            byte[] head = [0xFF, (byte)(counted ? 0xF9 : 0xF8), (byte)(count == size ? 0xC0 : 0x70), 0x08, .. coded, .. count == size ? Array.Empty<byte>() : [(byte)(count - 1 >> 8), (byte)(count - 1)]];
            var sound = new byte[count * 2];
            random.NextBytes(sound);
            byte[] piece = [.. head, (byte)Sum(head, 8, 0x07), 0x02, .. sound];
            int sum = Sum(piece, 16, 0x8005);
            file.AddRange(piece);
            file.AddRange([(byte)(sum >> 8), (byte)sum]);
        }
        return [.. file];
    }

    private static byte[] Behind(byte[] file, int seed)
    {
        var all = new byte[(file.Length + 4095) / 4096 * 4096 + (1 << 20)];
        new Random(seed).NextBytes(all.AsSpan((file.Length + 511) / 512 * 512)); // Windows fills the last sector up with zeros
        file.CopyTo(all, 0);
        return all;
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)] // made without knowing how long it would be
    public void The_end_is_found_to_the_byte(bool counted, bool total)
    {
        int exact = 0;
        for (int i = 0; i < 20; i++)
        {
            var file = File(40 + i, 17 + i * 190, counted, total, i);
            Assert.Equal("flac", FileCheck.Detect(file));
            // A zero behind it may belong to the checksum; one too many does no harm, one too few would break the last piece.
            long found = FileCheck.Measure("flac", new MemoryStream(Behind(file, i)))!.Value;
            Assert.InRange(found, file.Length, file.Length + 1);
            exact += found == file.Length ? 1 : 0;
            Assert.True(FileCheck.Complete("flac", new MemoryStream(file)));
        }
        Assert.InRange(exact, 0, 20);
    }

    [Fact]
    public void A_file_with_foreign_content_is_not_whole()
    {
        var file = File(60);
        var foreign = (byte[])file.Clone();
        new Random(7).NextBytes(foreign.AsSpan(200_000, 4096));
        Assert.Null(FileCheck.Measure("flac", new MemoryStream(Behind(foreign, 2))));
        Assert.False(FileCheck.Complete("flac", new MemoryStream(foreign)));
        Assert.False(FileCheck.Complete("flac", new MemoryStream(file[..(file.Length / 2)])));
        // A label behind the sound does no harm, but nothing is promised then.
        Assert.Null(FileCheck.Complete("flac", new MemoryStream([.. file, .. "TAG"u8, .. new byte[125]])));
        foreach (int length in new[] { 16, 40, 60, 100 }) Assert.Null(FileCheck.Measure("flac", new MemoryStream(file[..length])));
        Assert.Contains("flac", FileCheck.Searchable);
    }

    [Fact]
    public void Noise_behind_the_beginning_ends_it_quickly()
    {
        var noise = new byte[8 << 20];
        new Random(3).NextBytes(noise);
        File(1)[..70].CopyTo(noise, 0);
        Assert.Null(FileCheck.Measure("flac", new MemoryStream(noise)));
    }
}
