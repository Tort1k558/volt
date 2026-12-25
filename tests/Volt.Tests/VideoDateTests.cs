using System.Buffers.Binary;
using System.Text;
using Volt.Windows.Recovery;

namespace Volt.Tests;

public class VideoDateTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), Taken = new(2026, 7, 18, 9, 30, 0, DateTimeKind.Utc);

    private static byte[] Box(string name, byte[] inside, bool large = false)
    {
        int header = large ? 16 : 8;
        var d = new byte[header + inside.Length];
        BinaryPrimitives.WriteUInt32BigEndian(d, large ? 1u : (uint)d.Length);
        Encoding.ASCII.GetBytes(name).CopyTo(d, 4);
        if (large) BinaryPrimitives.WriteUInt64BigEndian(d.AsSpan(8), (ulong)d.Length);
        inside.CopyTo(d, header);
        return d;
    }

    private static byte[] Head(ulong seconds, bool version1)
    {
        var d = new byte[108];
        d[0] = (byte)(version1 ? 1 : 0);
        if (version1) BinaryPrimitives.WriteUInt64BigEndian(d.AsSpan(4), seconds); else BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(4), (uint)seconds);
        return Box("mvhd", d);
    }

    private static ulong Since1904(DateTime utc) => (ulong)(utc - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
    private static DateTime? Read(params byte[][] parts) => VideoDate.Read(new MemoryStream(parts.SelectMany(p => p).ToArray()), Now);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void The_day_is_found_before_and_behind_the_pictures(bool atEnd, bool version1, bool large)
    {
        byte[] type = Box("ftyp", new byte[12]), film = Box("mdat", new byte[5000], large), about = Box("moov", [.. Box("free", new byte[3]), .. Head(Since1904(Taken), version1)]);
        Assert.Equal(Taken, atEnd ? Read(type, film, about) : Read(type, about, film));
    }

    [Fact]
    public void Unknown_and_impossible_days_are_left_out()
    {
        foreach (ulong s in new[] { 0UL, 5UL, Since1904(new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)), Since1904(Now.AddYears(3)) }) Assert.Null(Read(Box("moov", Head(s, false))));
        Assert.Null(Read(Box("mdat", new byte[100])));
        Assert.Null(Read([]));
    }

    [Fact]
    public void Damaged_films_neither_throw_nor_go_on_for_ever()
    {
        var random = new Random(9);
        byte[] good = [.. Box("ftyp", new byte[12]), .. Box("moov", Head(Since1904(Taken), false)), .. Box("mdat", new byte[200])];
        for (int i = 0; i < 20_000; i++)
        {
            var bad = good.AsSpan(0, random.Next(good.Length + 1)).ToArray();
            for (int k = 0; k < 4 && bad.Length > 0; k++) bad[random.Next(bad.Length)] = (byte)random.Next(256);
            try { _ = VideoDate.Read(new MemoryStream(bad), Now); } catch (EndOfStreamException) { /* an IOException, which the search expects */ }
        }
    }
}
