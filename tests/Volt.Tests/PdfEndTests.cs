using System.IO;
using System.Text;
using Volt.Windows.Recovery;

namespace Volt.Tests;

public class PdfEndTests
{
    /// <summary>A document that has been changed once: it ends twice, and a text inside mentions the mark.</summary>
    private static byte[] Document(int size)
    {
        var random = new byte[size];
        new Random(1).NextBytes(random);
        var d = new List<byte>(Encoding.ASCII.GetBytes("%PDF-1.7\n%%EOF is how it ends\n"));
        d.AddRange(random);
        for (int i = 0; i < 2; i++)
        {
            int table = d.Count;
            d.AddRange(Encoding.ASCII.GetBytes($"xref\n0 1\ntrailer\n<<>>\nstartxref\n{table}\n%%EOF\n"));
        }
        return [.. d];
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(262_144 - 60)] // the mark lies across the end of what is read at once
    [InlineData(700_000)]
    public void The_end_is_the_same_whether_looked_for_or_known(int size)
    {
        byte[] document = Document(size), all = [.. document, .. new byte[300_000]];
        Assert.Equal(document.Length, FileCheck.Measure("pdf", new MemoryStream(all)));
        var ends = new List<long>();
        for (int i = 0; i < all.Length - 5; i++) if (all.AsSpan(i, 5).SequenceEqual("%%EOF"u8)) ends.Add(i);
        Assert.Equal(3, ends.Count);
        Assert.Equal(document.Length, FileCheck.Measure("pdf", new MemoryStream(all), default, ends));
        Assert.Null(FileCheck.Measure("pdf", new MemoryStream(all[..(document.Length / 2)])));
        Assert.Null(FileCheck.Measure("pdf", new MemoryStream(all), default, []));
    }

    [Fact]
    public void Places_on_the_drive_become_places_in_the_file()
    {
        List<long> places = [50, 100, 109, 110, 505, 900];
        Assert.Equal([0, 9, 15], FileRecovery.Within(places, [new(100, 10), new(500, 20)]));
    }
}
