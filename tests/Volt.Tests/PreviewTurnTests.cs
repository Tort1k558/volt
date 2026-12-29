using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Volt.Desktop.ViewModels;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>A photo of a phone lies on its side in the file, with a note how the phone was held.</summary>
public class PreviewTurnTests
{
    private static MemoryStream Photo(ushort? held, bool png = false)
    {
        const int w = 64, h = 32;
        var dots = new byte[w * h * 3];
        for (int y = 0; y < h; y++) for (int x = 0; x < w / 2; x++) dots[(y * w + x) * 3] = 255; // the left half is red
        var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Rgb24, null, dots, w * 3);
        BitmapEncoder encoder = png ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 100 };
        BitmapMetadata? note = null;
        if (held is { } o) { note = new BitmapMetadata("jpg"); note.SetQuery("/app1/ifd/{ushort=274}", o); }
        encoder.Frames.Add(BitmapFrame.Create(picture, null, note, null));
        var file = new MemoryStream();
        encoder.Save(file);
        file.Position = 0;
        return file;
    }

    private static bool Red(BitmapSource p, double x, double y)
    {
        var dot = new byte[4];
        new FormatConvertedBitmap(p, PixelFormats.Bgra32, null, 0).CopyPixels(new((int)(p.PixelWidth * x), (int)(p.PixelHeight * y), 1, 1), dot, 4, 0);
        return dot[2] > 128;
    }

    [Theory]
    [InlineData(null, false, 0.25, 0.5)]
    [InlineData((ushort)1, false, 0.25, 0.5)]
    [InlineData((ushort)3, false, 0.75, 0.5)]
    [InlineData((ushort)6, true, 0.5, 0.25)] // turned to the right: what was left is on top
    [InlineData((ushort)8, true, 0.5, 0.75)]
    public void It_is_shown_as_it_was_taken(ushort? held, bool portrait, double redX, double redY)
    {
        using var file = Photo(held);
        var shown = RecoveryViewModel.Decode(file);
        Assert.Equal(portrait, shown.PixelHeight > shown.PixelWidth);
        Assert.True(Red(shown, redX, redY));
        Assert.False(Red(shown, 1 - redX == redX ? redX : 1 - redX, 1 - redY == redY ? redY : 1 - redY));
    }

    /// <summary>The beginning of a raw file: its table with two entries, the second tells how the camera was held.</summary>
    private static byte[] Raw(string mark, ushort held, byte[] inside)
    {
        bool little = mark[0] == 'I';
        byte[] Two(int v) => little ? [(byte)v, (byte)(v >> 8)] : [(byte)(v >> 8), (byte)v];
        byte[] Four(int v) => little ? [.. Two(v), 0, 0] : [0, 0, .. Two(v)];
        return [.. mark.Select(c => (byte)c), .. Four(8), .. Two(2), .. Two(256), .. Two(3), .. Four(1), .. Two(6000), 0, 0, .. Two(274), .. Two(3), .. Four(1), .. Two(held), 0, 0, .. Four(0), .. inside];
    }

    [Theory]
    [InlineData("II*\0")]
    [InlineData("MM\0*")]
    [InlineData("IIU\0")] // Panasonic
    [InlineData("IIRO")] // Olympus
    public void The_picture_inside_a_raw_file_is_turned_as_the_camera_was_held(string mark)
    {
        byte[] inside = Photo(null).ToArray(), raw = Raw(mark, 6, inside);
        Assert.Equal(6, EmbeddedPicture.Held(raw));
        Assert.Equal(8, EmbeddedPicture.Held([.. "\0\0\0\x18ftypcrx example CMT1"u8, .. Raw("II*\0", 8, inside)])); // newer Canon
        var shown = RecoveryViewModel.DecodeInside(EmbeddedPicture.Find(raw)!.Value, EmbeddedPicture.Held(raw));
        Assert.True(shown.PixelHeight > shown.PixelWidth);
        Assert.True(Red(shown, 0.5, 0.25));
        // Its own note counts first, and what stands upright already is left alone.
        var own = RecoveryViewModel.DecodeInside(Photo(1).ToArray(), 6);
        Assert.True(own.PixelWidth > own.PixelHeight);
        var upright = RecoveryViewModel.DecodeInside(Upright(), 6);
        Assert.Equal((32, 64), (upright.PixelWidth * 32 / Math.Min(upright.PixelWidth, upright.PixelHeight), upright.PixelHeight * 32 / Math.Min(upright.PixelWidth, upright.PixelHeight)));
    }

    private static byte[] Upright()
    {
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(32, 64, 96, 96, PixelFormats.Rgb24, null, new byte[32 * 64 * 3], 96)));
        using var file = new MemoryStream();
        encoder.Save(file);
        return file.ToArray();
    }

    [Fact]
    public void A_damaged_beginning_tells_nothing()
    {
        Assert.Equal(0, EmbeddedPicture.Held([]));
        Assert.Equal(0, EmbeddedPicture.Held(new byte[4096]));
        Assert.Equal(0, EmbeddedPicture.Held(Raw("II*\0", 99, [])));
        var random = new Random(5);
        for (int i = 0; i < 2000; i++)
        {
            var noise = new byte[random.Next(0, 400)];
            random.NextBytes(noise);
            if (noise.Length > 4) "II*\0"u8.CopyTo(noise);
            Assert.InRange(EmbeddedPicture.Held(noise), 0, 8);
        }
    }

    [Fact]
    public void Other_pictures_and_noise_behave_as_before()
    {
        using var png = Photo(null, png: true);
        var shown = RecoveryViewModel.Decode(png);
        Assert.True(shown.PixelWidth > shown.PixelHeight);
        Assert.ThrowsAny<Exception>(() => RecoveryViewModel.Decode(new MemoryStream(new byte[5000])));
    }
}
