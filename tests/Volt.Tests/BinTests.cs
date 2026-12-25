using System.Text;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>The bin of a user as Windows keeps it: "$I..." with the name, "$R..." with the content.</summary>
public class BinTests
{
    private static readonly DateTime Deleted = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private static string Put(string bin, string id, string original, string? inside = null)
    {
        byte[] path = Encoding.Unicode.GetBytes(original + "\0"), note = new byte[28 + path.Length];
        BitConverter.GetBytes(2L).CopyTo(note, 0);
        BitConverter.GetBytes(5L).CopyTo(note, 8);
        BitConverter.GetBytes(Deleted.ToFileTimeUtc()).CopyTo(note, 16);
        BitConverter.GetBytes(path.Length / 2).CopyTo(note, 24);
        path.CopyTo(note, 28);
        File.WriteAllBytes(Path.Combine(bin, "$I" + id), note);
        string content = Path.Combine(bin, "$R" + id);
        if (inside is not null) { content = Path.Combine(content, inside); Directory.CreateDirectory(Path.GetDirectoryName(content)!); }
        File.WriteAllText(content, "hello");
        return content;
    }

    private static List<string> Found(string bin) => FileRecovery.BinFolder(bin).Select(f => $"{f.Folder}|{f.Name}|{f.FolderUnknown}|{f.DeletedUtc == Deleted}").Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void Files_and_folders_come_with_their_names_and_places()
    {
        using var dir = new TempDir();
        Put(dir.Path, "AAAAAA.txt", @"D:\Docs\letter.txt");
        Put(dir.Path, "BBBBBB", @"D:\Photos\Sea", @"deep\one.jpg");
        Assert.Equal([@"Docs|letter.txt|False|True", @"Photos\Sea\deep|one.jpg|False|True"], Found(dir.Path));
    }

    /// <summary>On a failing drive one note that could not be read hid everything after it.</summary>
    [Fact]
    public void One_note_that_cannot_be_read_does_not_hide_the_others()
    {
        using var dir = new TempDir();
        Put(dir.Path, "AAAAAA.txt", @"D:\a.txt");
        Put(dir.Path, "BBBBBB.txt", @"D:\b.txt");
        Put(dir.Path, "CCCCCC.txt", @"D:\c.txt");
        using (new FileStream(Path.Combine(dir.Path, "$IAAAAAA.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(["|$RAAAAAA.txt|True|False", "|b.txt|False|True", "|c.txt|False|True"], Found(dir.Path));
    }

    [Fact]
    public void What_has_lost_its_note_is_listed_under_its_name_in_the_bin()
    {
        using var dir = new TempDir();
        Put(dir.Path, "AAAAAA.docx", @"D:\a.docx");
        Put(dir.Path, "BBBBBB", @"D:\Folder", "two.txt");
        File.Delete(Path.Combine(dir.Path, "$IAAAAAA.docx"));
        File.WriteAllBytes(Path.Combine(dir.Path, "$IBBBBBB"), new byte[40]); // damaged
        Assert.Equal(["$RBBBBBB|two.txt|True|False", "|$RAAAAAA.docx|True|False"], Found(dir.Path));
        File.Delete(Path.Combine(dir.Path, "$RAAAAAA.docx")); // a note alone is nothing
        Put(dir.Path, "DDDDDD.txt", @"D:\d.txt");
        File.Delete(Path.Combine(dir.Path, "$RDDDDDD.txt"));
        Assert.Single(Found(dir.Path));
    }

    [Fact]
    public void The_bins_of_accounts_that_no_longer_exist_are_searched_too()
    {
        using var dir = new TempDir();
        string bin = Path.Combine(dir.Path, "$Recycle.Bin"), me = Path.Combine(bin, System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value), former = Path.Combine(bin, "S-1-5-21-1-2-3-1001");
        Directory.CreateDirectory(former);
        Directory.CreateDirectory(me);
        Put(former, "AAAAAA.txt", @"D:\old PC.txt");
        Put(me, "BBBBBB.txt", @"D:\mine.txt");
        Put(bin, "CCCCCC.txt", @"D:\stick.txt");
        Assert.Equal(["mine.txt", "old PC.txt", "stick.txt"], FileRecovery.Bin(dir.Path).Select(f => f.Name));
        Assert.Empty(FileRecovery.Bin(Path.Combine(dir.Path, "nothing")));
    }
}
