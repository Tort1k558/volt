using System.Globalization;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Volt.Windows.Recovery;

namespace Volt.Tests;

public class PhotoDateTests
{
    private static readonly DateTime Now = new(2026, 12, 25);

    /// <summary>Written by Windows itself and not by the hand that wrote the reader.</summary>
    [Theory]
    [InlineData("jpg")]
    [InlineData("tiff")]
    public void The_day_is_read_from_pictures_windows_has_written(string format)
    {
        var metadata = new BitmapMetadata(format) { DateTaken = new DateTime(2026, 7, 18, 14, 5, 9).ToString(CultureInfo.CurrentCulture) };
        BitmapEncoder encoder = format == "jpg" ? new JpegBitmapEncoder() : new TiffBitmapEncoder { Compression = TiffCompressOption.None };
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(16, 16, 96, 96, PixelFormats.Bgr24, null, new byte[16 * 48], 48), null, metadata, null));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        Assert.Equal(new DateTime(2026, 7, 18, 14, 5, 9), PhotoDate.Read(stream, Now));
    }

    private static byte[] Exif(bool big, string changed, string taken, bool jpeg = true)
    {
        var d = new byte[200];
        void Two(int at, int v) { if (big) (d[at], d[at + 1]) = ((byte)(v >> 8), (byte)v); else (d[at + 1], d[at]) = ((byte)(v >> 8), (byte)v); }
        void Four(int at, int v) { Two(big ? at : at + 2, v >> 16); Two(big ? at + 2 : at, v & 0xFFFF); }
        void Entry(int at, int tag, int type, int count, int value) { Two(at, tag); Two(at + 2, type); Four(at + 4, count); Four(at + 8, value); }
        Encoding.ASCII.GetBytes(big ? "MM" : "II").CopyTo(d, 0);
        Two(2, 42); Four(4, 8);
        Two(8, 2); Entry(10, 0x0132, 2, 20, 100); Entry(22, 0x8769, 4, 1, 60);
        Two(60, 1); Entry(62, 0x9003, 2, 20, 130);
        Encoding.ASCII.GetBytes(changed).CopyTo(d, 100);
        Encoding.ASCII.GetBytes(taken).CopyTo(d, 130);
        return jpeg ? [0xFF, 0xD8, 0xFF, 0xE1, 0, 208, .. "Exif\0\0"u8, .. d] : d;
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void The_moment_of_taking_counts_and_not_the_one_of_editing(bool big, bool jpeg) =>
        Assert.Equal(new DateTime(2026, 7, 18, 9, 0, 0), PhotoDate.Find(Exif(big, "2026:11:01 10:00:00", "2026:07:18 09:00:00", jpeg), Now));

    [Theory]
    [InlineData("0000:00:00 00:00:00", "2026:11:01 10:00:00", 2026)] // a camera whose clock was never set
    [InlineData("2031:01:01 00:00:00", "2026:11:01 10:00:00", 2026)]
    [InlineData("    :  :     :  :  ", "    :  :     :  :  ", 0)]
    [InlineData("1980:01:01 00:00:00", "nonsense", 0)]
    public void Impossible_days_are_not_believed(string taken, string changed, int year) => Assert.Equal(year, PhotoDate.Find(Exif(false, changed, taken), Now)?.Year ?? 0);

    [Fact]
    public void Damaged_data_never_throw()
    {
        var random = new Random(7);
        byte[] good = Exif(true, "2026:11:01 10:00:00", "2026:07:18 09:00:00");
        for (int i = 0; i < 20_000; i++)
        {
            var bad = good.AsSpan(0, random.Next(good.Length + 1)).ToArray();
            for (int k = 0; k < 4 && bad.Length > 0; k++) bad[random.Next(bad.Length)] = (byte)random.Next(256);
            _ = PhotoDate.Find(bad, Now);
        }
    }
}
