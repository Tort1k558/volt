using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>The beginning of a picture whose rest has been written over: how much is read before Volt gives up?</summary>
public class RemnantTests
{
    private sealed class Endless(byte[] head, Func<long, byte> rest) : Stream
    {
        public long Read_;
        private long _at;
        public override long Length => 4L << 30;
        public override long Position { get => _at; set => _at = value; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override int Read(byte[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++) buffer[offset + i] = _at + i < head.Length ? head[_at + i] : rest(_at + i);
            _at += count;
            Read_ += count;
            return count;
        }
        public override long Seek(long offset, SeekOrigin origin) => _at = offset;
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static byte[] Picture(BitmapEncoder encoder, int width, int height, bool flat)
    {
        var pixels = new byte[width * height * 3];
        if (flat) Array.Fill(pixels, (byte)200); else new Random(2).NextBytes(pixels);
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3)));
        using var m = new MemoryStream();
        encoder.Save(m);
        return m.ToArray();
    }

    [Theory]
    [InlineData("jpg", "zeros")]
    [InlineData("jpg", "text")]
    [InlineData("jpg", "erased")]
    [InlineData("gif", "zeros")]
    [InlineData("gif", "text")]
    public void A_remnant_is_given_up_soon(string format, string behind)
    {
        byte[] whole = Picture(format == "jpg" ? new JpegBitmapEncoder() : new GifBitmapEncoder(), 400, 300, false);
        Assert.Equal(whole.Length, FileCheck.Measure(format, new MemoryStream(whole)));
        var rest = new Endless(whole[..(whole.Length / 3)], at => behind switch { "text" => (byte)(97 + at * 7 % 25), "erased" => 0xFF, _ => 0 });
        FileCheck.Measure(format, rest);
        Assert.InRange(rest.Read_, 1, 10 << 20);
    }

    /// <summary>A large picture of one colour has hardly any of the bytes the search goes by.</summary>
    [Fact]
    public void A_picture_of_one_colour_is_still_whole()
    {
        byte[] flat = Picture(new JpegBitmapEncoder(), 6000, 5000, true);
        Assert.Equal(flat.Length, FileCheck.Measure("jpg", new MemoryStream(flat)));
    }
}
