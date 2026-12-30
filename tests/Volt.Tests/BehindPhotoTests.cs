using System.Buffers.Binary;
using System.IO;
using System.Text;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>A photo found by its content ended at its first end mark, and the film of a moving photo behind it was lost.</summary>
public class BehindPhotoTests
{
    private static byte[] Noise(int length, int seed) { var d = new byte[length]; new Random(seed).NextBytes(d); for (int i = 0; i < length; i++) if (d[i] == 0xFF) d[i] = 1; return d; }
    private static byte[] Big(uint v) { var d = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(d, v); return d; }
    private static byte[] Little(uint v) => BitConverter.GetBytes(v);

    private static byte[] Photo(byte[]? extra = null, int content = 5000) =>
        [0xFF, 0xD8, .. extra ?? [], 0xFF, 0xDB, 0, 67, .. new byte[65], 0xFF, 0xDA, 0, 8, 1, 1, 0, 0, 0x3F, 0, .. Noise(content, 1), 0xFF, 0xD9];

    private static byte[] Film(int content = 20_000) =>
        [.. Big(20), .. "ftypmp42"u8, .. Big(0), .. "isom"u8, .. Big(16), .. "moov"u8, .. new byte[8], .. Big((uint)content + 8), .. "mdat"u8, .. Noise(content, 2)];

    /// <param name="kind">0x0A30 = moving photo, 0x0840 = a photo with the focus chosen later.</param>
    private static byte[] Samsung(string name, byte[] data, ushort kind = 0x0A30)
    {
        byte[] block = [0, 0, (byte)kind, (byte)(kind >> 8), .. Little((uint)name.Length), .. Encoding.ASCII.GetBytes(name), .. data];
        return [.. block, .. "SEFH"u8, .. Little(106), .. Little(1), 0, 0, 0x30, 0x0A, .. Little((uint)block.Length), .. Little((uint)block.Length), .. Little(24), .. "SEFT"u8];
    }

    private static long? Found(byte[] file, int slack = 9000) => FileCheck.Measure("jpg", new MemoryStream([.. file, .. new byte[slack]]));

    [Fact]
    public void A_film_behind_the_photo_belongs_to_it()
    {
        byte[] google = [.. Photo(), .. Film()], samsung = [.. Photo(), .. Samsung("MotionPhoto_Data", Film())];
        Assert.Equal(google.Length, Found(google));
        Assert.Equal(samsung.Length, Found(samsung));
        byte[] focus = [.. Photo(), .. Samsung("FocusShot_Meta_Info", Photo(), 0x0840)];
        Assert.Equal(focus.Length, Found(focus));
        Assert.Equal(Photo().Length, Found(Photo()));
        Assert.True(FileCheck.Complete("jpg", new MemoryStream(samsung)));
    }

    [Fact]
    public void Further_pictures_are_followed_by_their_list()
    {
        byte[] second = Photo(content: 3000);
        byte[] Pointer(uint size, uint place) => [0xFF, 0xE2, 0, 2 + 4 + 8 + 2 + 12 + 4 + 32, .. "MPF\0"u8, .. "MM\0*"u8, .. Big(8), 0, 1, 0xB0, 2, 0, 7, .. Big(32), .. Big(26), .. Big(0),
            .. Big(0x030000), .. Big(0), .. Big(0), .. Big(0), .. Big(0), .. Big(size), .. Big(place), .. Big(0)];
        int length = Photo(Pointer(0, 0)).Length;
        byte[] both = [.. Photo(Pointer((uint)second.Length, (uint)length - 10)), .. second];
        Assert.Equal(both.Length, Found(both));
        // The film comes behind both of them.
        byte[] moving = [.. both, .. Film()];
        Assert.Equal(moving.Length, Found(moving));
        // The second one was overwritten: the first is still a whole photo.
        byte[] gone = [.. both];
        gone.AsSpan(length).Clear();
        Assert.Equal(length, Found(gone));
        // A list that points anywhere.
        Assert.Equal(length, Found(Photo(Pointer(5000, 0x7FFFFFFF))));
    }

    [Fact]
    public void What_is_not_whole_or_belongs_to_another_file_is_left_out()
    {
        byte[] photo = Photo();
        Assert.Equal(photo.Length, Found([.. photo, .. Film()[..5000]], 0));
        Assert.Equal(photo.Length, Found([.. photo, .. Samsung("MotionPhoto_Data", Film())[..5000]], 0));
        for (int more = 1; more < 9; more++) Assert.Equal(photo.Length, Found([.. photo, .. Film()[..more]], 0));
        // The next file on the drive is a film, and the photo happens to fill its last sector.
        byte[] exact = Photo(content: 5120 - (photo.Length - 5000));
        Assert.Equal(0, exact.Length % 512);
        Assert.Equal(exact.Length, Found([.. exact, .. Film()]));
    }

    [Fact]
    public void The_film_inside_of_a_HEIC_photo_is_kept()
    {
        byte[] heic = [.. Big(20), .. "ftypheic"u8, .. Big(0), .. "mif1"u8, .. Big(16), .. "meta"u8, .. new byte[8], .. Big(1008), .. "mdat"u8, .. Noise(1000, 3), .. Big(3008), .. "mpvd"u8, .. Noise(3000, 4), .. Big(28), .. "sefd"u8, .. new byte[20]];
        Assert.Equal(heic.Length, FileCheck.Measure("mp4", new MemoryStream([.. heic, .. new byte[9000]])));
    }
}
