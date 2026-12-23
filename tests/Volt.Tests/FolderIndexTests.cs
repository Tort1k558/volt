using System.Buffers.Binary;
using System.Text;
using Volt.Windows.Recovery;

namespace Volt.Tests;

public class FolderIndexTests
{
    private static byte[] Entry(long reference, string name, long size, byte space = 1, bool folder = false)
    {
        int key = 66 + name.Length * 2, length = (16 + key + 7) / 8 * 8;
        var e = new byte[length];
        BinaryPrimitives.WriteInt64LittleEndian(e, reference);
        BinaryPrimitives.WriteUInt16LittleEndian(e.AsSpan(8), (ushort)length);
        BinaryPrimitives.WriteUInt16LittleEndian(e.AsSpan(10), (ushort)key);
        BinaryPrimitives.WriteInt64LittleEndian(e.AsSpan(16), 5 | 5L << 48);
        BinaryPrimitives.WriteInt64LittleEndian(e.AsSpan(16 + 48), size);
        BinaryPrimitives.WriteUInt32LittleEndian(e.AsSpan(16 + 56), folder ? 0x10000000u : 0x20);
        (e[16 + 64], e[16 + 65]) = ((byte)name.Length, space);
        Encoding.Unicode.GetBytes(name).CopyTo(e, 16 + 66);
        return e;
    }

    private static byte[] Block(params byte[][] entries)
    {
        var last = new byte[16];
        (last[8], last[12]) = (16, 2);
        var all = entries.Append(last).SelectMany(x => x).ToArray();
        var b = new byte[4096];
        "INDX"u8.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(24), 40);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(28), 40 + all.Length);
        all.CopyTo(b, 64);
        return b;
    }

    [Fact]
    public void A_list_of_contents_names_its_files_once()
    {
        var found = FolderIndex.Block(Block(Entry(100 | 3L << 48, "Отпуск.jpg", 12345), Entry(100 | 3L << 48, "OTPUSK~1.JPG", 12345, space: 2), Entry(101 | 1L << 48, "Фото", 0, folder: true))).ToList();
        Assert.Equal([("Отпуск.jpg", 12345L, false), ("Фото", 0L, true)], found.Select(f => (f.Name, f.Size, f.Folder)));
        Assert.Equal((100L, (ushort)3), (found[0].Number, found[0].Sequence));
    }

    [Fact]
    public void A_damaged_list_ends_quietly()
    {
        var b = Block(Entry(100, "a.jpg", 5));
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(64 + 8), 60000);
        Assert.Empty(FolderIndex.Block(b));
        Assert.Empty(FolderIndex.Block(new byte[4096]));
        Assert.Empty(FolderIndex.RootPart(new byte[8]));
    }

    private static LostFile F(string name, long size) => new() { Name = name, Size = size, Source = LostSource.Content, FolderUnknown = true };
    private static IndexEntry E(string name, long size) => new(1, 5, name, size, 0, 0, false);

    [Fact]
    public void Only_a_single_exact_match_gets_the_name()
    {
        LostFile sure = F("jpg-0001.jpg", 1000), twinA = F("png-0001.png", 2000), twinB = F("png-0002.png", 2000), other = F("pdf-0001.pdf", 3000), two = F("zip-0001.zip", 4000);
        int named = FolderIndex.Name([sure, twinA, twinB, other, two], [E("Море.jpg", 1000), E("x.png", 2000), E("y.pdf", 3001), E("a.zip", 4000), E("b.zip", 4000)], p => "Фото");
        Assert.Equal((1, "Море.jpg", "Фото", false), (named, sure.Name, sure.Folder, sure.FolderUnknown));
        Assert.Equal(["png-0001.png", "png-0002.png", "pdf-0001.pdf", "zip-0001.zip"], new[] { twinA, twinB, other, two }.Select(f => f.Name));
    }
}
