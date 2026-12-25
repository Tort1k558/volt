using Volt.Windows.Recovery;

namespace Volt.Tests;

public class ReadAheadTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 10_000)]
    [InlineData(4, 1000)]
    [InlineData(4, 10_001)]
    [InlineData(9, 4096)]
    public void Everything_comes_once_and_in_order(int depth, int length)
    {
        var data = new byte[length];
        new Random(5).NextBytes(data);
        var got = new List<byte>();
        using var r = new ReadAhead(() => new MemoryStream(data, writable: false), length, 1000, depth);
        for (var part = r.Next(); part.Length > 0; part = r.Next()) got.AddRange(part.ToArray());
        Assert.Equal(data, got);
        Assert.Equal(0, r.Next().Length);
    }

    private sealed class Gone : MemoryStream
    {
        public Gone() : base(new byte[10_000]) { }
        public override int Read(Span<byte> buffer) => Position >= 3000 ? throw new DriveGoneException() : base.Read(buffer);
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    }

    [Fact]
    public void A_drive_that_disappears_is_noticed_in_its_turn()
    {
        using var r = new ReadAhead(() => new Gone(), 10_000, 1000, 4);
        for (int i = 0; i < 3; i++) Assert.Equal(1000, r.Next().Length);
        Assert.Throws<DriveGoneException>(() => r.Next());
    }
}
