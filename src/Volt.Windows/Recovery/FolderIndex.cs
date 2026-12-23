using System.Buffers.Binary;
using System.Text;

namespace Volt.Windows.Recovery;

/// <summary>A file or folder as the list of contents of its folder describes it: everything but the place on the drive.</summary>
/// <param name="Reference">Record number and sequence of the file.</param>
internal readonly record struct IndexEntry(long Reference, long Parent, string Name, long Size, long Created, long Modified, bool Folder)
{
    public long Number => Reference & 0xFFFFFFFFFFFF;
    public ushort Sequence => (ushort)(Reference >> 48);
}

/// <summary>
/// Lists of contents of NTFS folders. They repeat name, size and dates of every file, so they still know the files whose
/// own records in the file table are damaged.
/// </summary>
internal static class FolderIndex
{
    /// <summary>A block "INDX" that has been repaired.</summary>
    public static IEnumerable<IndexEntry> Block(byte[] block)
    {
        if (block.Length < 64 || BinaryPrimitives.ReadUInt32LittleEndian(block) != 0x58444E49) return [];
        return Entries(block.AsSpan(24));
    }

    /// <summary>The small part of the list that lies in the record of the folder (attribute "index root").</summary>
    public static IEnumerable<IndexEntry> RootPart(ReadOnlySpan<byte> value) => value.Length < 32 ? [] : Entries(value[16..]);

    /// <param name="node">From the header of the node on: where its entries begin and how far they go.</param>
    private static List<IndexEntry> Entries(ReadOnlySpan<byte> node)
    {
        var list = new List<IndexEntry>();
        long from = BinaryPrimitives.ReadUInt32LittleEndian(node), end = Math.Min(node.Length, BinaryPrimitives.ReadUInt32LittleEndian(node[4..]));
        for (long at = from; at + 16 <= end;)
        {
            var e = node[(int)at..(int)end];
            int length = BinaryPrimitives.ReadUInt16LittleEndian(e[8..]), key = BinaryPrimitives.ReadUInt16LittleEndian(e[10..]);
            if (length < 16 || length > e.Length || (BinaryPrimitives.ReadUInt16LittleEndian(e[12..]) & 2) != 0) break;
            at += length;
            var n = e[16..];
            // Name space 2 is the short 8.3 name of the same file.
            if (key < 66 || key > length - 16 || n[64] == 0 || n[64] * 2 + 66 > key || n[65] == 2) continue;
            list.Add(new(Long(e), Long(n), Encoding.Unicode.GetString(n.Slice(66, n[64] * 2)), Long(n[48..]), Long(n[8..]), Long(n[16..]), (BinaryPrimitives.ReadUInt32LittleEndian(n[56..]) & 0x10000000) != 0));
        }
        return list;
    }

    private static long Long(ReadOnlySpan<byte> s) => BinaryPrimitives.ReadInt64LittleEndian(s);

    /// <summary>
    /// Gives files found by content the names of files whose records are damaged. Only the exact size together with a
    /// fitting type counts, and only when there is one candidate on either side; anything else stays without a name.
    /// </summary>
    /// <param name="place">Folder of a file by the reference of its folder; null when unknown.</param>
    public static int Name(IReadOnlyList<LostFile> found, IEnumerable<IndexEntry> missing, Func<long, string?> place)
    {
        var bySize = missing.Where(m => !m.Folder && m.Size > 0).GroupBy(m => m.Size).ToDictionary(g => g.Key, g => g.ToList());
        int named = 0;
        foreach (var same in found.GroupBy(f => f.Size))
        {
            if (!bySize.TryGetValue(same.Key, out var names)) continue;
            var pairs = (from f in same from m in names where Fits(f, m) select (File: f, Entry: m)).ToList();
            foreach (var (file, entry) in pairs)
            {
                if (pairs.Count(p => p.File == file) != 1 || pairs.Count(p => p.Entry == entry) != 1) continue;
                file.Name = entry.Name;
                (file.Folder, file.FolderUnknown) = place(entry.Parent) is { } folder ? (folder, false) : ("", true);
                if (entry.Modified > 0 && entry.Modified < DateTime.MaxValue.ToFileTimeUtc()) file.ModifiedUtc = DateTime.FromFileTimeUtc(entry.Modified);
                named++;
            }
        }
        return named;
    }

    private static bool Fits(LostFile file, IndexEntry entry)
    {
        string wanted = LostFile.ExtensionOf(entry.Name);
        if (wanted == file.Extension) return true;
        var head = new byte[16];
        using var stream = file.Open();
        return stream.ReadAtLeast(head, 16, throwOnEndOfStream: false) == 16 && FileCheck.HeaderFits(wanted, head) == true;
    }
}
