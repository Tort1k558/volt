using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Volt.Desktop.ViewModels;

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

    [Fact]
    public void Other_pictures_and_noise_behave_as_before()
    {
        using var png = Photo(null, png: true);
        var shown = RecoveryViewModel.Decode(png);
        Assert.True(shown.PixelWidth > shown.PixelHeight);
        Assert.ThrowsAny<Exception>(() => RecoveryViewModel.Decode(new MemoryStream(new byte[5000])));
    }
}
