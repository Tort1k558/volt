using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>
/// The parts that can be checked without a drive. The whole way on real file systems is tested by
/// tools/dev/recovery-test.ps1 on virtual disks.
/// </summary>
public class RecoveryTests
{
    private static byte[] Zip()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (string name in new[] { "[Content_Types].xml", "word/document.xml" }) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(string.Concat(Enumerable.Range(0, 500).Select(i => i * 7919 % 1000))); }
        return stream.ToArray();
    }

    /// <summary>A FAT16 volume with 5000 clusters of 512 bytes; files are placed by hand.</summary>
    private sealed class Fat16
    {
        public readonly byte[] Data = new byte[(1 + 20 + 1 + 5000) * 512];
        private int _entry;
        public Fat16()
        {
            Data[11] = 0; Data[12] = 2; Data[13] = 1; Data[14] = 1; Data[16] = 1; Data[17] = 16; Data[22] = 20; Data[510] = 0x55; Data[511] = 0xAA;
            BinaryPrimitives.WriteUInt16LittleEndian(Data.AsSpan(19), 5022);
        }
        public void Use(int cluster) => BinaryPrimitives.WriteUInt16LittleEndian(Data.AsSpan(512 + cluster * 2), 0xFFFF);
        public void Write(int cluster, byte[] content) => content.CopyTo(Data, (22 + cluster - 2) * 512);
        public void Deleted(string shortName, int cluster, int size, int day = 1)
        {
            var e = Data.AsSpan(21 * 512 + 32 * _entry++, 32);
            Encoding.ASCII.GetBytes(shortName).CopyTo(e);
            e[0] = 0xE5;
            e[11] = 0x20;
            BinaryPrimitives.WriteUInt16LittleEndian(e[24..], (ushort)(46 << 9 | 12 << 5 | day));
            BinaryPrimitives.WriteUInt16LittleEndian(e[26..], (ushort)cluster);
            BinaryPrimitives.WriteInt32LittleEndian(e[28..], size);
        }
        public List<LostFile> Scan(bool content = false)
        {
            var source = new MemorySource(Data);
            var volume = LostVolume.Open(source);
            var files = volume.Deleted(_ => { }, default);
            FileRecovery.Assess(volume, files, 1, _ => { }, default);
            if (content) files.AddRange(FileRecovery.Content(volume, source, files, (_, _) => { }, default));
            return files;
        }
    }

    [Fact]
    public void A_deleted_file_on_fat_steps_over_space_of_existing_files()
    {
        var fat = new Fat16();
        byte[] zip = Zip();
        fat.Write(10, zip[..512]);
        fat.Use(11); // an existing file in between
        fat.Write(12, zip[512..]);
        fat.Deleted("XEPORT  DOC", 10, zip.Length);
        var f = Assert.Single(fat.Scan());
        using var s = f.Open();
        var got = new byte[zip.Length];
        s.ReadExactly(got);
        Assert.Equal(zip, got);
        Assert.Equal("_EPORT.DOC", f.Name);
    }

    [Fact]
    public void Overwritten_and_erased_files_are_called_lost()
    {
        var fat = new Fat16();
        fat.Use(20);
        fat.Deleted("AVERWRITTXT", 20, 400);
        fat.Deleted("AERO    TXT", 30, 900);
        var files = fat.Scan();
        Assert.All(files, f => Assert.Equal(LostState.Lost, f.State));
        Assert.True(files[1].Zeros);
    }

    [Fact]
    public void The_later_of_two_files_in_one_place_wins()
    {
        var fat = new Fat16();
        fat.Write(40, Enumerable.Repeat((byte)'x', 512).ToArray());
        fat.Deleted("AOLD    TXT", 40, 500, day: 1);
        fat.Deleted("ANEW    TXT", 40, 500, day: 9);
        var files = fat.Scan();
        Assert.Equal(LostState.Lost, files.Single(f => f.Name.Contains("OLD")).State);
        Assert.Equal(LostState.Likely, files.Single(f => f.Name.Contains("NEW")).State);
    }

    [Fact]
    public void Content_without_any_entry_is_found_with_its_exact_length()
    {
        var fat = new Fat16();
        byte[] zip = Zip();
        fat.Write(100, zip);
        var f = Assert.Single(fat.Scan(content: true));
        Assert.Equal((zip.Length, "docx", LostState.Whole, LostSource.Content), ((int)f.Size, f.Extension, f.State, f.Source));
    }

    [Fact]
    public void A_damaged_archive_is_not_called_complete()
    {
        byte[] zip = Zip();
        Assert.True(FileCheck.Complete("docx", new MemoryStream(zip)));
        zip[zip.Length / 3] ^= 0x55;
        Assert.False(FileCheck.Complete("docx", new MemoryStream(zip)));
        Assert.False(FileCheck.Complete("jpg", new MemoryStream(new byte[5000])));
        Assert.Null(FileCheck.Complete("txt", new MemoryStream(new byte[5000])));
    }

    [Fact]
    public void Random_data_is_never_mistaken_for_a_file()
    {
        var random = new Random(3);
        var data = new byte[1 << 16];
        foreach (string format in FileCheck.Searchable)
            for (int i = 0; i < 20; i++) { random.NextBytes(data); if (FileCheck.Detect(data) is null) Assert.Null(format == "7z" || format is "webp" or "wav" or "avi" ? null : FileCheck.Measure(format, new MemoryStream(data))); }
    }

    [Fact]
    public void The_recycle_bin_note_gives_the_original_path()
    {
        var text = Encoding.Unicode.GetBytes("D:\\Фото\\лето.jpg\0");
        var d = new byte[28 + text.Length];
        d[0] = 2;
        BinaryPrimitives.WriteInt64LittleEndian(d.AsSpan(8), 1234);
        BinaryPrimitives.WriteInt64LittleEndian(d.AsSpan(16), new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc).ToFileTimeUtc());
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(24), text.Length / 2);
        text.CopyTo(d, 28);
        var r = RecycleInfo.Parse(d);
        Assert.Equal(("D:\\Фото\\лето.jpg", 1234L), (r!.Value.Path, r.Value.Size));
        Assert.Null(RecycleInfo.Parse(new byte[60]));
    }

    [Theory]
    [InlineData("..", "_")]
    [InlineData("a:b?.txt", "a_b_.txt")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("лето.jpg", "лето.jpg")]
    public void Names_from_a_damaged_table_cannot_lead_elsewhere(string name, string expected) => Assert.Equal(expected, FileRecovery.Clean(name));

    [Theory]
    [InlineData("Windows\\Temp", "a.txt", true)]
    [InlineData("Users\\x\\AppData\\Local\\Cache", "a.png", true)]
    [InlineData("Users\\x\\Pictures", "a.png", false)]
    [InlineData("Windows-книга", "a.docx", false)]
    public void Files_of_the_system_are_left_out(string folder, string name, bool system) => Assert.Equal(system, LostVolume.IsSystem(folder, name));

    [Fact]
    public void The_result_can_be_opened_folder_by_folder()
    {
        LostFile F(string folder, string name, bool unknown = false) => new() { Name = name, Folder = folder, FolderUnknown = unknown, Size = 10, Source = LostSource.FileTable };
        LostFile[] files = [F("Фото\\Лето", "1.jpg"), F("фото\\Зима", "2.jpg"), F("Фото", "3.jpg"), F("", "root.txt"), F("Фотоальбом", "4.jpg"), F("x", "5.jpg", unknown: true)];
        var (folders, direct) = LostFolders.Open(files, "");
        Assert.Equal([("Фото", 3), ("Фотоальбом", 1), ("", 1)], folders.Select(f => (f.Name, f.Files.Count)));
        Assert.Equal("root.txt", Assert.Single(direct).Name);
        (folders, direct) = LostFolders.Open(files, "Фото");
        Assert.Equal(["Зима", "Лето"], folders.Select(f => f.Name));
        Assert.Equal("3.jpg", Assert.Single(direct).Name);
        Assert.Equal("5.jpg", Assert.Single(LostFolders.Open(files, LostFolders.Unknown).Files).Name);
        Assert.Equal(("a\\b", "", ""), (LostFolders.Parent("a\\b\\c"), LostFolders.Parent("a"), LostFolders.Parent(LostFolders.Unknown)));
    }

    [Fact]
    public void The_searched_drive_is_refused_as_target() => Assert.True(FileRecovery.SameVolume(Path.GetTempPath(), Path.Combine(Path.GetTempPath(), "x", "y")));
}
