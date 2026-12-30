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
            var volume = FileRecovery.Open(source);
            var sweep = content || volume is UnknownVolume ? FreeSweep.Run(volume, source, (_, _) => { }, default) : null;
            if (sweep is not null) (volume as UnknownVolume)?.Align(sweep);
            if (sweep is not null) volume.Stray = sweep.Folders;
            var files = volume.Deleted(_ => { }, default);
            if (sweep is not null && NtfsVolume.Former(source, sweep.Records, sweep.Indexes) is { } former) files.AddRange(former.All(_ => { }, default));
            if (sweep is not null) foreach (var earlier in FileRecovery.Former(source, sweep, volume)) files.AddRange(earlier.Deleted(_ => { }, default));
            FileRecovery.Assess(volume, files, 1, _ => { }, default, sweep);
            if (sweep is not null) files.AddRange(FileRecovery.Content(volume, source, sweep, files, (_, _) => { }, default));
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

    /// <summary>Entry of a folder; attribute 0x10 = folder.</summary>
    private static byte[] Entry(string name, byte attribute, int cluster, int size)
    {
        var e = new byte[32];
        Encoding.ASCII.GetBytes(name).CopyTo(e, 0);
        e[11] = attribute;
        BinaryPrimitives.WriteUInt16LittleEndian(e.AsSpan(24), 46 << 9 | 12 << 5 | 3);
        BinaryPrimitives.WriteUInt16LittleEndian(e.AsSpan(26), (ushort)cluster);
        BinaryPrimitives.WriteInt32LittleEndian(e.AsSpan(28), size);
        return e;
    }

    [Fact]
    public void Folders_from_before_formatting_give_names_back()
    {
        var fat = new Fat16(); // empty tables and an empty main folder, as after quick formatting
        byte[] zip = Zip();
        fat.Write(200, [.. Entry(".          ", 0x10, 200, 0), .. Entry("..         ", 0x10, 0, 0), .. Entry("SUMMER     ", 0x10, 300, 0)]);
        fat.Write(300, [.. Entry(".          ", 0x10, 300, 0), .. Entry("..         ", 0x10, 200, 0), .. Entry("LETTER  ZIP", 0x20, 400, zip.Length)]);
        fat.Write(400, zip);
        Assert.Empty(fat.Scan());
        var f = Assert.Single(fat.Scan(content: true)); // once, and not a second time by content
        Assert.Equal(("LETTER.ZIP", "Folder 001\\SUMMER", LostSource.FileTable), (f.Name, f.Folder, f.Source));
        using var s = f.Open();
        var got = new byte[zip.Length];
        s.ReadExactly(got);
        Assert.Equal(zip, got);
    }

    /// <summary>A record of an NTFS file table; <paramref name="runs"/> = places in clusters, null for a folder.</summary>
    private static byte[] FileRecord(uint number, string name, uint parent, long size, params (long Lcn, int Count)[] runs)
    {
        var d = new byte[1024];
        Encoding.ASCII.GetBytes("FILE").CopyTo(d, 0);
        void W16(int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(at), (ushort)v);
        void W32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(at), v);
        void W64(int at, long v) => BinaryPrimitives.WriteInt64LittleEndian(d.AsSpan(at), v);
        W16(4, 48); W16(6, 3); W16(16, 1); W16(20, 56); W16(22, runs.Length == 0 ? 3 : 1); W32(28, 1024); W32(44, number);
        int at = 56, value = 66 + name.Length * 2, length = (24 + value + 7) / 8 * 8;
        W32(at, 0x30); W32(at + 4, (uint)length); W32(at + 16, (uint)value); W16(at + 20, 24);
        W64(at + 24, parent | 1L << 48); d[at + 24 + 64] = (byte)name.Length; d[at + 24 + 65] = 1;
        Encoding.Unicode.GetBytes(name).CopyTo(d, at + 24 + 66);
        at += length;
        if (runs.Length > 0)
        {
            int clusters = runs.Sum(r => r.Count);
            W32(at, 0x80); W32(at + 4, 96); d[at + 8] = 1; W64(at + 24, clusters - 1); W16(at + 32, 64);
            W64(at + 40, clusters * 4096L); W64(at + 48, size); W64(at + 56, size);
            int p = at + 64; long last = 0;
            foreach (var (lcn, count) in runs) { d[p++] = 0x21; d[p++] = (byte)count; W16(p, (short)(lcn - last)); p += 2; last = lcn; }
            at += 96;
        }
        W32(at, uint.MaxValue);
        W16(48, 1);
        foreach (int k in new[] { 1, 2 }) { W16(48 + k * 2, d[k * 512 - 2] | d[k * 512 - 1] << 8); W16(k * 512 - 2, 1); }
        return d;
    }

    [Fact]
    public void An_ntfs_table_survives_formatting_with_another_file_system()
    {
        var fat = new Fat16();
        var content = new byte[7000];
        new Random(3).NextBytes(content);
        // The drive was NTFS with clusters of 4096 bytes; the file lies in two pieces.
        content[..4096].CopyTo(fat.Data, 100 * 4096);
        content[4096..].CopyTo(fat.Data, 150 * 4096);
        byte[][] table = [FileRecord(40, "Holiday", 5, 0), FileRecord(41, "Lake", 40, 0), FileRecord(42, "boat.dat", 41, 7000, (100, 1), (150, 1)), FileRecord(43, "empty", 5, 0)];
        for (int i = 0; i < table.Length; i++) table[i].CopyTo(fat.Data, 300 * 4096 + i * 1024);
        var f = Assert.Single(fat.Scan(content: true));
        Assert.Equal(("boat.dat", "Holiday\\Lake", false, LostState.Likely), (f.Name, f.Folder, f.FolderUnknown, f.State));
        using var s = f.Open();
        var got = new byte[content.Length];
        s.ReadExactly(got);
        Assert.Equal(content, got);
    }

    private static byte[] Got(LostFile f) { using var s = f.Open(); var got = new byte[f.Size]; s.ReadExactly(got); return got; }

    [Fact]
    public void A_fat_with_other_clusters_is_worked_out_from_its_folders()
    {
        // Earlier: clusters of 2048 bytes beginning at sector 101, which agrees with nothing of the present file system.
        var fat = new Fat16();
        void Put(int cluster, byte[] data) => data.CopyTo(fat.Data, 101 * 512 + (cluster - 2) * 2048);
        byte[] zip = Zip();
        Put(50, [.. Entry(".          ", 0x10, 50, 0), .. Entry("..         ", 0x10, 0, 0), .. Entry("LAKE       ", 0x10, 60, 0), .. Entry("LETTER  ZIP", 0x20, 70, zip.Length)]);
        Put(60, [.. Entry(".          ", 0x10, 60, 0), .. Entry("..         ", 0x10, 50, 0), .. Entry("SECOND  ZIP", 0x20, 90, zip.Length)]);
        Put(70, zip);
        Put(90, zip);
        var files = fat.Scan(content: true).Where(f => f.Source == LostSource.FileTable).OrderBy(f => f.Name).ToList();
        Assert.Equal([("LETTER.ZIP", "Folder 001"), ("SECOND.ZIP", "Folder 001\\LAKE")], files.Select(f => (f.Name, f.Folder)));
        Assert.All(files, f => Assert.Equal(zip, Got(f)));
    }

    [Fact]
    public void A_single_folder_without_known_files_is_not_enough_to_guess_from()
    {
        var fat = new Fat16();
        byte[] folder = [.. Entry(".          ", 0x10, 50, 0), .. Entry("..         ", 0x10, 0, 0), .. Entry("NOTES   DAT", 0x20, 70, 900)];
        folder.CopyTo(fat.Data, 101 * 512 + 48 * 2048);
        Assert.Empty(fat.Scan(content: true));
    }

    /// <summary>Entries of one file in an exFAT folder, with their checksum.</summary>
    private static byte[] ExFatEntries(string name, uint start, long size)
    {
        var d = new byte[96];
        d[0] = 0x85; d[1] = 2; d[4] = 0x20; d[32] = 0xC0; d[33] = 3; d[35] = (byte)name.Length; d[64] = 0xC1;
        BinaryPrimitives.WriteInt64LittleEndian(d.AsSpan(40), size);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(52), start);
        BinaryPrimitives.WriteInt64LittleEndian(d.AsSpan(56), size);
        Encoding.Unicode.GetBytes(name).CopyTo(d, 66);
        ushort sum = 0;
        for (int i = 0; i < d.Length; i++) if (i is not (2 or 3)) sum = (ushort)((sum << 15 | sum >> 1) + d[i]);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(2), sum);
        return d;
    }

    [Fact]
    public void An_exfat_without_its_main_folder_is_worked_out_from_the_files()
    {
        var fat = new Fat16();
        const int size = 4096, begin = 77 * 512;
        void Put(uint cluster, byte[] data) => data.CopyTo(fat.Data, begin + (cluster - 2) * size);
        byte[] zip = Zip();
        uint[] places = [31, 40, 58, 77, 103];
        Put(12, places.SelectMany((c, i) => ExFatEntries($"photo {i}.zip", c, zip.Length)).ToArray());
        foreach (uint c in places) Put(c, zip);
        var files = fat.Scan(content: true).Where(f => f.Source == LostSource.FileTable).OrderBy(f => f.Name).ToList();
        Assert.Equal(Enumerable.Range(0, 5).Select(i => $"photo {i}.zip"), files.Select(f => f.Name));
        Assert.All(files, f => Assert.Equal(zip, Got(f)));
    }

    [Fact]
    public void A_volume_without_any_header_is_searched_as_a_whole()
    {
        var fat = new Fat16();
        fat.Data.AsSpan(0, 512).Clear();
        void Put(int cluster, byte[] data) => data.CopyTo(fat.Data, 101 * 512 + (cluster - 2) * 4096);
        byte[] zip = Zip();
        Put(50, [.. Entry(".          ", 0x10, 50, 0), .. Entry("..         ", 0x10, 0, 0), .. Entry("LAKE       ", 0x10, 60, 0), .. Entry("LETTER  ZIP", 0x20, 70, zip.Length)]);
        Put(60, [.. Entry(".          ", 0x10, 60, 0), .. Entry("..         ", 0x10, 50, 0), .. Entry("SECOND  ZIP", 0x20, 90, zip.Length)]);
        Put(70, zip);
        Put(90, zip);
        Put(120, zip); // no folder names this one
        var files = fat.Scan();
        Assert.Equal(["LETTER.ZIP", "SECOND.ZIP"], files.Where(f => f.Source == LostSource.FileTable).Select(f => f.Name).Order());
        Assert.Equal(zip, Got(Assert.Single(files, f => f.Source == LostSource.Content)));
    }

    /// <summary>
    /// A new file began in the gap of a deleted one and went on elsewhere. Nobody knows that any more, so it seemed to lie on its
    /// neighbours, and those were called overwritten: up to 132 of 4550 whole files after a card had been formatted.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Where_an_older_file_still_begins_a_newer_one_has_not_been(bool stands)
    {
        var fat = new Fat16();
        var rest = new byte[1024];
        new Random(5).NextBytes(rest);
        byte[] photo = [0x4D, 0x4D, 0, 0x2A, .. rest[4..]], song = [.. "ID3"u8, 3, .. rest[4..], .. rest];
        fat.Write(10, song);
        if (stands) fat.Write(12, photo);
        fat.Deleted("XHOTO   NEF", 12, photo.Length, day: 1);
        fat.Deleted("XONG    MP3", 10, song.Length, day: 5);
        var files = fat.Scan();
        var (older, newer) = (files.Single(f => f.Extension == "nef"), files.Single(f => f.Extension == "mp3"));
        Assert.Equal(stands ? (1, 0.5) : (0, 1), (older.Intact, newer.Intact));
        Assert.Equal(!stands, older.State == LostState.Lost);
        if (stands) Assert.Equal(photo, Got(older));
    }

    [Fact]
    public void The_spare_header_opens_the_volume_with_all_its_files()
    {
        var fat = new Fat16();
        fat.Data[14] = 7; // room for a spare header, so everything lies six sectors further on
        var moved = new byte[fat.Data.Length + 6 * 512];
        fat.Data.AsSpan(0, 512).CopyTo(moved.AsSpan(6 * 512));
        int root = (7 + 20) * 512, clusters = root + 512;
        byte[] zip = Zip();
        Entry("LETTER  ZIP", 0x20, 10, zip.Length).CopyTo(moved, root);
        for (int c = 10, left = zip.Length; left > 0; c++, left -= 512) BinaryPrimitives.WriteUInt16LittleEndian(moved.AsSpan(7 * 512 + c * 2), (ushort)(left > 512 ? c + 1 : 0xFFFF));
        zip.CopyTo(moved, clusters + 8 * 512);
        var source = new MemorySource(moved);
        var volume = FileRecovery.Open(source);
        Assert.IsType<FatVolume>(volume);
        var files = volume.Deleted(_ => { }, default);
        FileRecovery.Assess(volume, files, 1, _ => { }, default);
        var f = Assert.Single(files);
        Assert.Equal(("LETTER.ZIP", LostState.Whole), (f.Name, f.State));
        Assert.Equal(zip, Got(f));
    }

    /// <summary>A FAT16 volume with two copies of the table and three files, the first of them in two pieces.</summary>
    private static (byte[] Drive, byte[][] Files) TwoTables()
    {
        var fat = new Fat16();
        fat.Data[16] = 2;
        var d = new byte[fat.Data.Length + 20 * 512];
        fat.Data.AsSpan(0, 512).CopyTo(d);
        const int root = 41 * 512, clusters = 42 * 512;
        var files = Enumerable.Range(0, 3).Select(i => { var b = new byte[1500]; new Random(i).NextBytes(b); return b; }).ToArray();
        int[][] places = [[10, 11, 40], [20, 21, 22], [30, 31, 32]];
        for (int f = 0; f < 3; f++)
        {
            Entry($"FILE{f}   DAT", 0x20, places[f][0], 1500).CopyTo(d, root + f * 32);
            for (int k = 0; k < 3; k++)
            {
                files[f].AsSpan(k * 512, Math.Min(512, 1500 - k * 512)).CopyTo(d.AsSpan(clusters + (places[f][k] - 2) * 512));
                foreach (int table in new[] { 512, 21 * 512 }) BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(table + places[f][k] * 2), (ushort)(k < 2 ? places[f][k + 1] : 0xFFFF));
            }
        }
        return (d, files);
    }

    private static (LostVolume Volume, List<LostFile> Files) Inspected(byte[] drive)
    {
        var volume = FileRecovery.Open(new MemorySource(drive));
        volume.Inspect(default);
        var files = volume.Deleted(_ => { }, default);
        FileRecovery.Assess(volume, files, 1, _ => { }, default);
        return (volume, files.OrderBy(f => f.Name).ToList());
    }

    [Fact]
    public void The_second_copy_of_a_fat_steps_in_for_a_damaged_first_one()
    {
        var (drive, files) = TwoTables();
        Assert.False(Inspected(drive).Volume.AlsoExisting); // a sound drive lists only what was deleted
        Assert.Empty(Inspected(drive).Files);
        drive.AsSpan(512, 512).Clear();
        var (volume, found) = Inspected(drive);
        Assert.True(volume.TableDamaged);
        Assert.Equal(files, found.Select(Got)); // also the one in pieces
        new Random(9).NextBytes(drive.AsSpan(512, 512)); // noise instead of a hole
        Assert.Equal(files, Inspected(drive).Files.Select(Got));
    }

    [Fact]
    public void Without_any_fat_existing_files_are_read_on_from_their_beginning()
    {
        var (drive, files) = TwoTables();
        drive.AsSpan(512, 40 * 512).Clear();
        var (volume, found) = Inspected(drive);
        Assert.True(volume.TableDamaged);
        Assert.Equal(3, found.Count);
        Assert.Equal(files[1..], found.Skip(1).Select(Got));
        Assert.All(found, f => Assert.True(f.Guessed && f.State != LostState.Whole)); // it is a guess, and it says so
    }

    /// <summary>On a damaged drive the header may claim anything. Volt must go on searching instead of failing.</summary>
    [Fact]
    public void A_header_that_lies_never_ends_the_search()
    {
        var (drive, _) = TwoTables();
        var random = new Random(11);
        for (int i = 0; i < 400; i++)
        {
            var d = drive.ToArray();
            for (int k = 0; k < 1 + i % 4; k++) d[random.Next(11, 90)] = (byte)random.Next(256);
            var volume = FileRecovery.Open(new MemorySource(d));
            volume.Inspect(default);
            volume.Deleted(_ => { }, default);
        }
        for (int i = 0; i < 400; i++)
        {
            var d = drive.ToArray();
            random.NextBytes(d.AsSpan(64, 60));
            "EXFAT   "u8.CopyTo(d.AsSpan(3));
            if (i % 2 == 0) (d[108], d[109]) = (9, (byte)random.Next(6));
            var volume = FileRecovery.Open(new MemorySource(d));
            volume.Inspect(default);
            volume.Deleted(_ => { }, default);
        }
    }

    [Theory]
    [InlineData(5, 0.5, false)] // too early to tell
    [InlineData(600, 0.001, false)]
    [InlineData(600, 0.5, true)]
    public void The_time_left_is_told_only_when_it_can_be_known(int seconds, double done, bool told) =>
        Assert.Equal(told, Volt.Desktop.ViewModels.RecoveryViewModel.LeftText(TimeSpan.FromSeconds(seconds), done).Length > 0);

    /// <summary>Whoever ends the search early keeps what was found until then.</summary>
    [Fact]
    public void Ending_the_thorough_search_early_keeps_the_finds()
    {
        var fat = new Fat16();
        byte[] zip = Zip();
        fat.Write(100, zip);
        fat.Write(4900, zip);
        var source = new MemorySource(fat.Data);
        var volume = FileRecovery.Open(source);
        using var finish = new CancellationTokenSource();
        var all = FreeSweep.Run(volume, source, (_, _) => { }, default);
        Assert.Equal((2, 1), (all.Starts.Count, all.Share));
        finish.Cancel();
        var none = FreeSweep.Run(volume, source, (_, _) => { }, default, finish.Token);
        Assert.Equal((0, 0), (none.Starts.Count, none.Share));
        // The drive is read in pieces; between two of them the user has had enough.
        var large = new byte[12 << 20];
        fat.Data.CopyTo(large, 0);
        var part = new MemorySource(large);
        var unknown = new UnknownVolume(part);
        using var soon = new CancellationTokenSource();
        zip.CopyTo(large, 4096 * 700);
        zip.CopyTo(large, 4096 * 2900);
        var some = FreeSweep.Run(unknown, part, (done, _) => { if (done > 0.3) soon.Cancel(); }, default, soon.Token);
        Assert.InRange(some.Share, 0.3, 0.9);
        Assert.Contains(some.Heads, h => h.Offset == 4096 * 700);
        Assert.DoesNotContain(some.Heads, h => h.Offset == 4096 * 2900);
    }

    [Fact]
    public void An_encrypted_drive_is_not_taken_for_a_damaged_one()
    {
        var data = new byte[1 << 20];
        Encoding.ASCII.GetBytes("-FVE-FS-").CopyTo(data, 3);
        Assert.Throws<LockedVolumeException>(() => FileRecovery.Open(new MemorySource(data)));
    }

    /// <summary>Counts what is read from the drive.</summary>
    private sealed class Counting(IBlockSource source) : IBlockSource
    {
        public int Reads;
        public long Length => source.Length;
        public long BadBytes => 0;
        public void Read(long offset, Span<byte> buffer) { Interlocked.Increment(ref Reads); source.Read(offset, buffer); }
        public void Dispose() { }
    }

    [Fact]
    public void Many_neighbouring_files_are_judged_with_few_reads()
    {
        var fat = new Fat16();
        for (int i = 0; i < 16; i++) { fat.Deleted($"A{i:00}     DAT", 100 + i * 4, 1800); if (i % 2 == 0) fat.Write(100 + i * 4 + 3, [7]); }
        var source = new Counting(new MemorySource(fat.Data));
        var volume = LostVolume.Open(source);
        var files = volume.Deleted(_ => { }, default);
        source.Reads = 0;
        FileRecovery.Assess(volume, files, 4, _ => { }, default);
        // Every second one has a single byte left, at its end; the others are nothing but zeros.
        Assert.Equal(Enumerable.Range(0, 16).Select(i => i % 2 == 0 ? LostState.Likely : LostState.Lost), files.OrderBy(f => f.Extents[0].Offset).Select(f => f.State));
        Assert.True(source.Reads <= 3, $"{source.Reads} reads");
    }

    /// <summary>A drive that does not give some places; what Volt leaps over because of them comes as zeros.</summary>
    private sealed class Sick(byte[] data, long from, long to) : IBlockSource
    {
        private readonly GentleReader _reader = new((offset, buffer) =>
        {
            if (offset < to && offset + buffer.Length > from) throw new IOException("bad");
            new MemorySource(data).Read(offset, buffer);
        }, () => true);
        public long Length => data.Length;
        public long BadBytes => _reader.Zeros;
        public Reading How(long offset, long length) => _reader.How(offset, length);
        public void Read(long offset, Span<byte> buffer) => _reader.Read(offset, buffer);
        public void Closely() => _reader.Closely = true;
        public void Dispose() { }
    }

    /// <summary>On a card with damaged places ten sound files were called lost, because Volt had not looked at them and took that for empty.</summary>
    [Theory]
    [InlineData(false, LostState.Likely)]  // leapt over: it may be fine, and saving looks closely
    [InlineData(true, LostState.Damaged)]  // the drive does not give it
    public void What_could_not_be_read_is_not_empty(bool closely, LostState expected)
    {
        var fat = new Fat16();
        fat.Deleted("ANEAR   DAT", 100, 4000);
        fat.Write(100, Enumerable.Repeat((byte)9, 4000).ToArray());
        fat.Deleted("ASOUND  DAT", 120, 4000); // read together with the one before
        fat.Write(120, Enumerable.Repeat((byte)9, 4000).ToArray());
        fat.Deleted("AEMPTY  DAT", 2000, 4000);
        long at = LostVolume.Open(new MemorySource(fat.Data)).Deleted(_ => { }, default).Single(f => f.Name == "_NEAR.DAT").Extents[0].Offset;
        var source = new Sick(fat.Data, at, at + 512);
        var volume = LostVolume.Open(source);
        var files = volume.Deleted(_ => { }, default);
        if (closely) source.Closely();
        FileRecovery.Assess(volume, files, 1, _ => { }, default);
        var near = files.Single(f => f.Name == "_NEAR.DAT");
        Assert.Equal((expected, false), (near.State, near.Zeros));
        Assert.Equal((LostState.Likely, false), files.Single(f => f.Name == "_SOUND.DAT") is var s ? (s.State, s.Zeros) : default);
        Assert.Equal((LostState.Lost, true), files.Single(f => f.Name == "_EMPTY.DAT") is var e ? (e.State, e.Zeros) : default);
    }

    [Fact]
    public void Content_in_the_middle_of_a_large_file_is_noticed()
    {
        var fat = new Fat16();
        fat.Deleted("AMIDDLE DAT", 100, 400_000);
        fat.Write(100 + 400_000 / 512 * 2 / 3, Enumerable.Repeat((byte)9, 512).ToArray());
        fat.Deleted("AEMPTY  DAT", 2000, 400_000);
        foreach (bool content in new[] { false, true })
        {
            var files = fat.Scan(content);
            Assert.Equal((LostState.Likely, LostState.Lost, true), (files.Single(f => f.Name == "_MIDDLE.DAT").State, files.Single(f => f.Name == "_EMPTY.DAT").State, files.Single(f => f.Name == "_EMPTY.DAT").Zeros));
        }
    }

    [Fact]
    public void Records_far_apart_are_kept_without_mixing_them_up()
    {
        var map = new PagedMap<ushort>();
        var folders = new FolderMap();
        long[] numbers = [0, 5, 16383, 16384, 70_000, 6_800_000];
        foreach (long n in numbers) { map[n] = (ushort)(n % 1000 + 1); folders.Set(n, new("src", n + 1, 3, true)); }
        for (int i = 0; i < 9000; i++) folders.Set(100_000 + i, new($"folder {i}", i, 1, false));
        foreach (long n in numbers) Assert.Equal((ushort)(n % 1000 + 1), map[n]);
        Assert.Equal((0, 0, 0), (map[1], map[-1], map[long.MaxValue]));
        Assert.True(folders.TryGetValue(16384, out var f) && f == new LostFolderRecord("src", 16385, 3, true));
        Assert.True(folders.TryGetValue(108_999, out var last) && last.Name == "folder 8999");
        Assert.False(folders.TryGetValue(1, out _) || folders.TryGetValue(-1, out _) || folders.TryGetValue(200_000_000_000, out _));
        folders.TryAdd(5, new("other", 0, 0, false));
        folders.Set(16384, new("renamed", 7, 4, false));
        Assert.True(folders.TryGetValue(5, out var kept) && kept.Name == "src" && folders.TryGetValue(16384, out var changed) && changed.Name == "renamed");
        Assert.Equal(numbers.Length + 9000, folders.Count);
    }

    [Theory]
    [InlineData("project\\node_modules\\left-pad", "index.js", true)]
    [InlineData("Windows\\System32", "a.dll", false)] // a folder "Windows" counts only at the root, and that is not known yet
    [InlineData("photos", "x.TMP", true)]
    [InlineData("photos", "x.jpg", false)]
    public void Some_folders_belong_to_programs_wherever_they_are(string folder, string name, bool system)
    {
        Assert.Equal(system, LostVolume.IsSystemAnywhere(folder, name));
        if (system) Assert.True(LostVolume.IsSystem("some\\beginning\\" + folder, name)); // decided early, it is never regretted
    }

    /// <summary>A raw picture as most cameras write it: directory, maker, raw data described in a directory below.</summary>
    private static byte[] Raw(string make, bool big = false, bool dataInsteadOfDirectory = false)
    {
        var d = new byte[9000];
        new Random(6).NextBytes(d.AsSpan(1000));
        void S(int at, int v) { if (big) BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(at), (ushort)v); else BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(at), (ushort)v); }
        void L(int at, uint v) { if (big) BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(at), v); else BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(at), v); }
        void E(int at, int tag, int type, uint count, uint value) { S(at, tag); S(at + 2, type); L(at + 4, count); if (type == 3) S(at + 8, (int)value); else L(at + 8, value); }
        Encoding.ASCII.GetBytes(big ? "MM" : "II").CopyTo(d, 0);
        S(2, 42); L(4, 8);
        S(8, 2);
        E(10, 0x10F, 2, 20, 100);
        E(22, 0x14A, 4, 1, 200);
        Encoding.ASCII.GetBytes(make).CopyTo(d, 100);
        if (dataInsteadOfDirectory) { new Random(8).NextBytes(d.AsSpan(200, 800)); S(204, 65108); return d; }
        S(200, 3);
        E(202, 0x106, 3, 1, 32803);
        E(214, 0x111, 4, 1, 1000);
        E(226, 0x117, 4, 1, 8000);
        return d;
    }

    [Theory]
    [InlineData("NIKON CORPORATION", true, "nef")]
    [InlineData("SONY", false, "arw")]
    [InlineData("PENTAX", true, "pef")]
    [InlineData("SAMSUNG", false, "srw")]
    [InlineData("Some scanner", false, "tif")]
    public void Raw_pictures_are_found_with_their_end_and_kind(string make, bool big, string kind)
    {
        byte[] raw = Raw(make, big);
        using var mixed = new MemoryStream([.. raw, .. new byte[5000]]);
        Assert.Equal("tiff", FileCheck.Detect(raw));
        Assert.Equal(raw.Length, FileCheck.Measure("tiff", mixed));
        Assert.Equal(kind, FileCheck.Extension("tiff", mixed));
        Assert.Null(FileCheck.Complete(kind, new MemoryStream(raw))); // everything is in its place, but nobody can vouch for the raw data
        Assert.False(FileCheck.Complete(kind, new MemoryStream(raw, 0, 5000)));
    }

    [Fact]
    public void An_unusual_camera_is_not_called_broken()
    {
        byte[] raw = Raw("SONY", dataInsteadOfDirectory: true);
        Assert.Null(FileCheck.Complete("arw", new MemoryStream(raw)));
        Assert.Null(FileCheck.Measure("tiff", new MemoryStream(raw)));
    }

    [Theory]
    [InlineData("heic", "heic")]
    [InlineData("mif1", "heic")]
    [InlineData("crx ", "cr3")]
    [InlineData("qt  ", "mov")]
    [InlineData("isom", "mp4")]
    public void Pictures_in_a_film_format_do_not_become_films(string brand, string kind)
    {
        var d = new byte[64];
        BinaryPrimitives.WriteUInt32BigEndian(d, 24);
        Encoding.ASCII.GetBytes("ftyp" + brand + "\0\0\0\0" + brand + "isom").CopyTo(d, 4);
        Assert.Equal(kind, FileCheck.Extension("mp4", new MemoryStream(d)));
    }

    /// <summary>A film in transport packets, as dash cameras (188 bytes) and camcorders (192) write it.</summary>
    private static byte[] Packets(int size, int count)
    {
        var d = new byte[size * count];
        new Random(3).NextBytes(d);
        for (int i = 0; i < count; i++) { int at = i * size + (size == 192 ? 4 : 0); d[at] = 0x47; d[at + 1] = 0x40; d[at + 3] = 0x10; }
        return d;
    }

    [Theory]
    [InlineData(188, "ts")]
    [InlineData(192, "mts")]
    public void Films_of_dash_cameras_and_camcorders_are_found_with_their_end(int size, string kind)
    {
        byte[] film = Packets(size, 20_000);
        var other = new byte[3_000_000];
        new Random(4).NextBytes(other);
        using var mixed = new MemoryStream([.. film, .. other]);
        Assert.Equal("ts", FileCheck.Detect(film.AsSpan(0, 512)));
        Assert.InRange(FileCheck.Measure("ts", mixed)!.Value, film.Length, film.Length + 2 * size);
        Assert.Equal(kind, FileCheck.Extension("ts", mixed));
        Assert.True(FileCheck.Complete(kind, new MemoryStream(film)));
        film.AsSpan(1_000_000, 200_000).Clear(); // overwritten in the middle
        Assert.False(FileCheck.Complete(kind, new MemoryStream(film)));
        // ".ts" is a program text as well; that is not a damaged film.
        Assert.Null(FileCheck.Complete("ts", new MemoryStream(Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("export const a = 1;\n", 100))))));
    }

    [Fact]
    public void A_cut_film_does_not_swallow_the_beginning_of_the_next_file()
    {
        // Cut exactly at the end of a cluster, in the middle of a packet; the next file follows at once.
        byte[] film = Packets(188, 20_000)[..(4096 * 800)], next = Packets(188, 100);
        Assert.NotEqual(0, film.Length % 188);
        Assert.Equal(film.Length, FileCheck.Measure("ts", new MemoryStream([.. film, .. next])));
    }

    [Fact]
    public void A_recording_that_was_broken_off_is_followed_to_its_last_complete_picture()
    {
        static byte[] Item(byte[] name, byte[] content) => [.. name, 0x08, (byte)0, (byte)0, (byte)(content.Length >> 8), (byte)content.Length, .. content];
        static byte[] Pictures(int n) => [.. Enumerable.Range(0, n).SelectMany(i => Item([0xA3], new byte[700]))];
        byte[] start = [.. Item([0x1A, 0x45, 0xDF, 0xA3], new byte[20]), 0x18, 0x53, 0x80, 0x67, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, .. Item([0x15, 0x49, 0xA9, 0x66], new byte[40])];
        byte[] group = [0x1F, 0x43, 0xB6, 0x75], complete = [.. start, .. Item(group, Pictures(5))], last = Item(group, Pictures(9));
        // Of the last group with nine pictures only four and a half were written; another file follows.
        byte[] card = [.. complete, .. last[..(9 + 4 * 706 + 300)], .. Enumerable.Repeat((byte)0x77, 9000)];
        Assert.Equal(complete.Length + 9 + 4 * 706, FileCheck.Measure("mkv", new MemoryStream(card)));
    }

    [Fact]
    public void A_long_avi_is_taken_with_all_its_parts()
    {
        static byte[] Part(string kind, int size) { var d = new byte[size + 8]; Encoding.ASCII.GetBytes("RIFF").CopyTo(d, 0); BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(4), size); Encoding.ASCII.GetBytes(kind).CopyTo(d, 8); return d; }
        byte[] film = [.. Part("AVI ", 1000), .. Part("AVIX", 3000), .. Part("AVIX", 500)];
        Assert.Equal(film.Length, FileCheck.Measure("avi", new MemoryStream([.. film, .. new byte[999]])));
        Assert.True(FileCheck.Complete("avi", new MemoryStream(Part("AVI\u0019", 1000)))); // cameras of Samsung
    }

    [Fact]
    public void A_film_with_a_block_nobody_knows_is_still_a_film()
    {
        static byte[] Box(string kind, int size) { var d = new byte[size]; BinaryPrimitives.WriteInt32BigEndian(d, size); Encoding.ASCII.GetBytes(kind).CopyTo(d, 4); return d; }
        byte[] film = [.. Box("ftyp", 24), .. Box("gps0", 400), .. Box("mdat", 5000), .. Box("thma", 60), .. Box("moov", 300)];
        Assert.Equal(film.Length, FileCheck.Measure("mp4", new MemoryStream([.. film, .. Box("next", 40)])));
        byte[] old = [.. Box("wide", 8), .. Box("mdat", 5000), .. Box("moov", 300)];
        Assert.Equal(("mp4", (long)old.Length, "mov"), (FileCheck.Detect(old)!, FileCheck.Measure("mp4", new MemoryStream(old))!.Value, FileCheck.Extension("mp4", new MemoryStream(old))));
    }

    /// <summary>Old Office files are a small file system; built by hand with one allocation table and one directory.</summary>
    private static byte[] Office(string stream, int sectors)
    {
        var d = new byte[(sectors + 1) * 512];
        new Random(2).NextBytes(d.AsSpan(1536));
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(d, 0);
        void L(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(at), v);
        d[30] = 9;
        L(44, 1); L(48, 1); L(68, 0xFFFFFFFE);
        d.AsSpan(76, 436).Fill(0xFF);
        L(76, 0);
        d.AsSpan(512, 512).Fill(0xFF);
        L(512, 0xFFFFFFFD); L(516, 0xFFFFFFFE);
        for (int s = 2; s < sectors; s++) L(512 + 4 * s, s + 1 < sectors ? (uint)s + 1 : 0xFFFFFFFE);
        d.AsSpan(1024, 512).Clear();
        int at = 1024;
        foreach (string name in new[] { "Root Entry", stream }) { Encoding.Unicode.GetBytes(name).CopyTo(d, at); d[at + 64] = (byte)(name.Length * 2 + 2); at += 128; }
        return d;
    }

    [Theory]
    [InlineData("WordDocument", "doc")]
    [InlineData("WORDDOCUMENT", "doc")]
    [InlineData("worddocument", "doc")]
    [InlineData("Workbook", "xls")]
    [InlineData("PowerPoint Document", "ppt")]
    [InlineData("__properties_version1.0", "msg")]
    [InlineData("EncryptedPackage", "docx")] // with a password
    [InlineData("ENCRYPTEDPACKAGE", "docx")] // some programs write it so
    public void Old_office_files_are_found_with_their_end_and_kind(string stream, string kind)
    {
        byte[] file = Office(stream, 60);
        using var mixed = new MemoryStream([.. file, .. new byte[9000]]);
        Assert.Equal(file.Length, FileCheck.Measure("ole", mixed));
        Assert.Equal(kind, FileCheck.Extension("ole", mixed));
        Assert.Null(FileCheck.Complete(kind, new MemoryStream(file)));
        Assert.False(FileCheck.Complete(kind, new MemoryStream(file, 0, file.Length / 2)));
    }

    /// <summary>Counts what is really read.</summary>
    private sealed class Watched(byte[] data) : MemoryStream(data, writable: false)
    {
        public long Taken;
        public override int Read(Span<byte> buffer) { int n = base.Read(buffer); Taken += n; return n; }
        public override int Read(byte[] buffer, int offset, int count) { int n = base.Read(buffer, offset, count); Taken += n; return n; }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // written in one go, as over a network: the lengths follow behind the data
    public void An_archive_is_measured_by_its_entries(bool seekable)
    {
        using var store = new MemoryStream();
        using (var zip = new ZipArchive(seekable ? store : new OneWay(store), ZipArchiveMode.Create, leaveOpen: true))
            for (int i = 0; i < 5; i++) { using var w = zip.CreateEntry($"f{i}.bin", i % 2 == 0 ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open(); var b = new byte[200_000]; new Random(i).NextBytes(b); w.Write(b); }
        byte[] archive = store.ToArray();
        Assert.Equal(archive.Length, FileCheck.Measure("zip", new MemoryStream([.. archive, .. new byte[70_000]])));
        // Its second half was overwritten: that must be noticed without reading everything behind it.
        var remnant = new byte[40 << 20];
        new Random(9).NextBytes(remnant);
        archive.AsSpan(0, seekable ? archive.Length / 2 : 30).CopyTo(remnant);
        using var watched = new Watched(remnant);
        Assert.Null(FileCheck.Measure("zip", watched));
        if (seekable) Assert.InRange(watched.Taken, 1, 4 << 20);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => FileCheck.Measure("zip", new MemoryStream(archive), stop.Token));
    }

    private sealed class OneWay(Stream to) : Stream
    {
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => to.Write(buffer, offset, count);
    }

    [Fact]
    public void Text_that_is_called_a_document_is_not_damaged()
    {
        byte[] page = Encoding.ASCII.GetBytes("<html><body>" + new string('x', 900) + "</body></html>");
        Assert.Null(FileCheck.Complete("doc", new MemoryStream(page)));
        Assert.Null(FileCheck.HeaderFits("xls", page));
        Assert.False(FileCheck.HeaderFits("doc", new byte[600])); // zeros are damage
        byte[] rich = Encoding.ASCII.GetBytes(@"{\rtf1 {\b bold \} } {\pict\bin4 }}{{ end}}"), cut = rich[..^1];
        Assert.True(FileCheck.Complete("rtf", new MemoryStream(rich)));
        Assert.False(FileCheck.Complete("rtf", new MemoryStream(cut)));
    }

    [Fact]
    public void Music_needs_more_than_two_bytes_to_be_recognised()
    {
        // 128 kbit/s at 44.1 kHz: 417 bytes for every frame.
        var song = new byte[417 * 300];
        new Random(7).NextBytes(song);
        for (int i = 0; i < 300; i++) (song[417 * i], song[417 * i + 1], song[417 * i + 2]) = (0xFF, 0xFB, 0x90);
        Assert.Equal("mp3", FileCheck.Detect(song.AsSpan(0, 2048)));
        Assert.Equal(song.Length, FileCheck.Measure("mp3", new MemoryStream([.. song, .. new byte[5000]])));
        song[417] = 0;
        Assert.Null(FileCheck.Detect(song.AsSpan(0, 2048)));
        Assert.True(FileCheck.OpenEnded("mp3")); // so it is never called whole when it was found without a name
    }

    [Fact]
    public void The_order_of_changes_tells_when_a_file_was_deleted()
    {
        static long T(double minutes) => new DateTime(2026, 12, 24, 8, 0, 0, DateTimeKind.Utc).AddMinutes(minutes).ToFileTimeUtc();
        var order = new ChangeOrder(T(600));
        order.Add(100, T(0));
        order.Add(200, T(5));
        order.Add(150, T(-9000)); // an old file whose record was touched without a new time
        order.Add(300, T(8));
        order.Add(250, T(99999)); // written with a wrong clock
        Assert.Equal((T(5), T(8)), order.At(260));
        Assert.Equal((T(0), T(5)), order.At(199));
        Assert.Equal((T(8), T(600)), order.At(900));
        Assert.Null(order.At(50));
        Assert.Equal(DeletionTime.Minute, ChangeOrder.Precision(T(5), T(8)));
        Assert.Equal(DeletionTime.Day, ChangeOrder.Precision(T(8), T(600)));
        Assert.Equal(DeletionTime.NotBefore, ChangeOrder.Precision(T(0), T(3000)));
        // The same with more than it keeps at once, added in any order.
        var many = new ChangeOrder(T(1e6));
        foreach (int i in Enumerable.Range(0, 500_000).Select(i => (int)(i * 7919L % 500_000))) many.Add(i + 1, T(i / 60d));
        Assert.InRange(many.At(300_001)!.Value.From, T(300_000 / 60d) - 10 * TimeSpan.TicksPerSecond, T(300_000 / 60d));
    }

    [Fact]
    public void A_time_that_is_not_known_well_is_not_shown_as_if_it_were()
    {
        var c = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
        var now = new DateTime(2026, 12, 24, 14, 0, 0);
        string Text(DateTime at, DeletionTime known) => Volt.Desktop.ViewModels.LostRow.DeletedText(at, known, now, c);
        Assert.Contains("13:20", Text(now.Date.AddHours(13).AddMinutes(20), DeletionTime.Minute));
        Assert.DoesNotContain(":", Text(now.Date.AddHours(13), DeletionTime.Day));
        Assert.NotEqual(Text(now.Date.AddDays(-3), DeletionTime.Day), Text(now.Date.AddDays(-3), DeletionTime.NotBefore));
    }

    [Fact]
    public void The_list_can_begin_with_what_was_deleted_last()
    {
        static LostFile F(string name, int? deleted, int modified, long size) => new() { Name = name, Source = LostSource.FileTable, Size = size, DeletedUtc = deleted is { } d ? new DateTime(2026, 12, d) : null, ModifiedUtc = new DateTime(2026, 11, modified) };
        LostFile[] all = [F("old", null, 3, 900), F("yesterday", 23, 1, 5), F("today", 24, 2, 7), F("newer", null, 9, 1)];
        string[] By(string order) => Volt.Desktop.ViewModels.RecoveryViewModel.Sorted(all, order).Select(f => f.Name).ToArray();
        Assert.Equal(["today", "yesterday", "newer", "old"], By("deleted"));
        Assert.Equal(["newer", "old", "today", "yesterday"], By("newest"));
        Assert.Equal("old", By("largest")[0]);
    }

    [Fact]
    public void What_came_back_is_not_mixed_with_what_is_there()
    {
        string root = Directory.CreateTempSubdirectory("volt-own").FullName;
        try
        {
            Assert.Equal(root, FileRecovery.OwnFolder(root, "Recovered")); // empty: nothing to mix with
            Directory.CreateDirectory(Path.Combine(root, "Documents"));
            string own = FileRecovery.OwnFolder(root, "Recovered");
            Assert.Equal(Path.Combine(root, "Recovered"), own);
            Directory.CreateDirectory(Path.Combine(own, "Documents"));
            Assert.Equal(own, FileRecovery.OwnFolder(own, "Recovered")); // going on after a stop stays in the same folder
            Assert.Equal(own, FileRecovery.OwnFolder(root, "Recovered"));
            Assert.True(FileRecovery.FreeSpace(root) > 0);
            Assert.Null(FileRecovery.FreeSpace(Path.Combine(root, "missing")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Damaged_files_lie_apart_and_only_checked_ones_are_called_whole()
    {
        string root = Directory.CreateTempSubdirectory("volt-apart").FullName, image = Path.Combine(root, "empty.img"), target = Path.Combine(root, "out");
        try
        {
            File.WriteAllBytes(image, new byte[4096]);
            using var zipped = new MemoryStream();
            using (var zip = new ZipArchive(zipped, ZipArchiveMode.Create, true)) zip.CreateEntry("a.txt").Open().Dispose();
            byte[] good = zipped.ToArray(), raw = Raw("SONY"), bad = [.. good[..30], .. new byte[200]];
            LostFile F(string name, string folder, byte[] data, LostState state) => new() { Name = name, Folder = folder, Size = data.Length, Source = LostSource.FileTable, State = state, Blocks = new MemorySource(data), Extents = [new(0, data.Length)] };
            using var recovery = new FileRecovery(image);
            var result = recovery.Restore([F("good.zip", "A", good, LostState.Whole), F("bad.zip", "A", bad, LostState.Likely), F("only.zip", "B\\C", bad, LostState.Damaged), F("photo.arw", "A", raw, LostState.Whole)], target, keepFolders: true, null, default, "Damaged");
            Assert.Equal((4, 1, 2, 0), (result.Written, result.Complete, result.Broken, result.Failed)); // nobody can vouch for the raw photo: neither whole nor damaged
            Assert.Equal(["A\\good.zip", "A\\photo.arw", "Damaged\\A\\bad.zip", "Damaged\\B\\C\\only.zip"], Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(target, f)).Order(StringComparer.Ordinal));
            Assert.False(Directory.Exists(Path.Combine(target, "B"))); // no empty folder is left behind
            // The same sound archive, but found by content as a kind that may go on somewhere else.
            var open = new LostFile { Name = "zip-0001.zip", Size = good.Length, Source = LostSource.Content, State = LostState.Likely, Blocks = new MemorySource(good), Extents = [new(0, good.Length)] };
            Assert.Equal((1, 0, 0), recovery.Restore([open], target, keepFolders: true, null, default, "Damaged") is var again ? (again.Written, again.Complete, again.Broken) : default);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void The_first_letter_comes_from_the_other_pictures_of_the_folder()
    {
        static string[] Told(params string[] names) // "?" = the letter is lost
        {
            var letters = FirstLetter.Find(names.Select(n => new FirstLetter.Name(n.Replace('?', '_'), false, n[0] == '?')).ToList());
            return names.Select((n, i) => n[0] == '?' ? (letters[i]?.ToString() ?? "_") + n[1..] : n).ToArray();
        }
        // Canon writes _MG_ instead of IMG_ in one of its colour spaces: the neighbours know better than the usual rule.
        Assert.Equal(["_MG_0001.JPG", "_MG_0002.JPG"], Told("_MG_0001.JPG", "?MG_0002.JPG"));
        Assert.Equal(["SCAN0001.TIF", "SCAN0017.TIF"], Told("SCAN0001.TIF", "?CAN0017.TIF"));
        // Neighbours that contradict each other say nothing, and neither do names without a number.
        Assert.Equal("_AAA0003.DAT", Told("AAAA0001.DAT", "BAAA0002.DAT", "?AAA0003.DAT")[2]);
        Assert.Equal("_EPORT.DOC", Told("DEPORT.DOC", "?EPORT.DOC")[1]);
        Assert.Equal("_0000001.DAT", Told("20000001.DAT", "?0000001.DAT")[1]); // a digit could be any
    }

    [Theory]
    [InlineData("_SC_0001.JPG", "D")]
    [InlineData("_SC00001.ARW", "D")]
    [InlineData("_SCF0001.RAF", "D")]
    [InlineData("_MG_0001.CR2", "I")]
    [InlineData("_VI_0001.MOV", "M")]
    [InlineData("_OPR0001.MP4", "G")]
    [InlineData("_X010001.MP4", "G")]
    [InlineData("_X010001.mp4", "G")]
    [InlineData("_L010001.LRV", "G")]
    [InlineData("_1010001.jpg", "p")]
    [InlineData("_1010001.JPG", "P")]
    [InlineData("_mg_0001.jpg", "i")]
    [InlineData("_SC_0001.DOC", null)] // no picture
    [InlineData("_OLIDAY1.JPG", null)]
    public void Without_neighbours_only_names_of_cameras_get_their_letter(string name, string? letter) =>
        Assert.Equal(letter, FirstLetter.Find([new(name, false, true)])[0]?.ToString());

    /// <summary>On a card of 32 GB none of nine small copies came back: Volt did not know that ".LRV" is a film and took the wrong start.</summary>
    [Theory]
    [InlineData("lrv", "video")]
    [InlineData("lrf", "video")]
    [InlineData("insv", "video")]
    [InlineData("360", "video")]
    [InlineData("hif", "photo")]
    [InlineData("mpo", "photo")]
    [InlineData("insp", "photo")]
    [InlineData("gpr", "photo")]
    public void Files_only_cameras_write_are_known(string extension, string kind)
    {
        Assert.True(FileCheck.Knows(extension));
        Assert.Equal(kind, LostFile.KindOf(extension));
        Assert.False(FileCheck.HeaderFits(extension, new byte[512]));
    }

    /// <summary>A folder was deleted, a new one made in its place and deleted as well: its files came back under the name of the old one.</summary>
    [Theory]
    [InlineData(1, 5, "_EWER")]
    [InlineData(5, 1, "_LDER")]
    public void Of_two_folders_in_one_place_the_later_one_gives_the_name(int older, int newer, string expected)
    {
        var fat = new Fat16();
        byte[] zip = Zip();
        fat.Write(50, [.. Entry(".          ", 0x10, 50, 0), .. Entry("..         ", 0x10, 0, 0), .. Entry("LETTER  ZIP", 0x20, 70, zip.Length)]);
        fat.Write(70, zip);
        foreach (var (name, day) in new[] { ("OLDER      ", older), ("NEWER      ", newer) })
        {
            fat.Deleted(name, 50, 0);
            int at = 21 * 512 + (name[0] == 'O' ? 0 : 32);
            fat.Data[at + 11] = 0x10;
            BinaryPrimitives.WriteUInt16LittleEndian(fat.Data.AsSpan(at + 16), (ushort)(46 << 9 | 12 << 5 | day));
        }
        Assert.Equal(expected, Assert.Single(fat.Scan()).Folder);
    }

    /// <summary>One name in a list of FAT: its pieces from the last to the first, then the short entry; all marked as deleted.</summary>
    private static byte[][] LongEntry(string name, string shortName, int cluster, int size)
    {
        byte sum = 0;
        foreach (byte c in Encoding.ASCII.GetBytes(shortName)) sum = (byte)(((sum & 1) << 7) + (sum >> 1) + c);
        string text = name.Length % 13 == 0 ? name : (name + '\0').PadRight((name.Length / 13 + 1) * 13, '\uFFFF');
        var parts = new List<byte[]>();
        for (int k = text.Length / 13 - 1; k >= 0; k--)
        {
            var e = new byte[32];
            byte[] piece = Encoding.Unicode.GetBytes(text.Substring(k * 13, 13));
            piece.AsSpan(0, 10).CopyTo(e.AsSpan(1));
            piece.AsSpan(10, 12).CopyTo(e.AsSpan(14));
            piece.AsSpan(22, 4).CopyTo(e.AsSpan(28));
            (e[0], e[11], e[13]) = (0xE5, 0x0F, sum);
            parts.Add(e);
        }
        var last = Entry(shortName, 0x20, cluster, size);
        last[0] = 0xE5;
        return [.. parts, last];
    }

    /// <summary>
    /// Two folders grew at the same time. Volt went by the time alone and gave one of them the end of the other; its own end belonged
    /// to nobody then, and 200 of 4550 whole files were missing. The two halves of a name that is cut by the end of a cluster tell.
    /// </summary>
    [Fact]
    public void A_list_goes_on_where_the_other_half_of_the_name_is()
    {
        var fat = new Fat16();
        byte[] photo = Jpeg(16);
        int root = 0, next = 200;
        void Folder(string shortName, string word, int first, int second)
        {
            fat.Deleted(shortName, first, 0);
            fat.Data[21 * 512 + 32 * root++ + 11] = 0x10;
            var list = new List<byte[]> { Entry(".          ", 0x10, first, 0), Entry("..         ", 0x10, 0, 0) };
            for (int i = 1; i <= 7; i++, next += 10)
            {
                fat.Write(next, photo);
                list.AddRange(LongEntry($"{word} picture {i:00}.jpg", $"{word[..6].ToUpperInvariant()}~{i}JPG", next, photo.Length));
            }
            fat.Write(first, [.. list.Take(16).SelectMany(e => e)]);
            fat.Write(second, [.. list.Skip(16).SelectMany(e => e)]);
        }
        Folder("XLPHA      ", "holiday", 50, 40); // goes on before its beginning
        Folder("XETA       ", "wedding", 60, 70); // and this end lies behind the first folder
        var files = fat.Scan().Where(f => f.Source == LostSource.FileTable).ToList();
        foreach (var (word, folder) in new[] { ("holiday", "_LPHA"), ("wedding", "_ETA") })
            Assert.Equal(Enumerable.Range(1, 7).Select(i => $"{word} picture {i:00}.jpg"), files.Where(f => f.Folder == folder).Select(f => f.Name).Order());
        Assert.Equal(14, files.Count);
    }

    [Fact]
    public void A_wiped_camera_card_gives_back_the_usual_names()
    {
        var fat = new Fat16();
        for (int i = 0; i < 3; i++) { fat.Write(10 + i, [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4]); fat.Deleted($"XSC_000{i}JPG", 10 + i, 400); }
        var files = fat.Scan();
        Assert.Equal(["DSC_0000.JPG", "DSC_0001.JPG", "DSC_0002.JPG"], files.Select(f => f.Name).Order());
        Assert.All(files, f => Assert.True(f.LetterTold));
        Assert.Equal('1', FirstLetter.Find([new("_00CANON", true, true)])[0]);
        Assert.Equal('D', FirstLetter.Find([new("_CIM", true, true)])[0]);
        Assert.Null(FirstLetter.Find([new("_OTOS", true, true)])[0]);
    }

    private static byte[] Jpeg(int width)
    {
        var picture = System.Windows.Media.Imaging.BitmapSource.Create(width, 40, 96, 96, System.Windows.Media.PixelFormats.Gray8, null, new byte[width * 40], width);
        var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
        using var to = new MemoryStream();
        encoder.Save(to);
        return to.ToArray();
    }

    [Fact]
    public void The_picture_inside_a_raw_photo_is_the_last_resort_and_says_so()
    {
        byte[] small = Jpeg(160), screen = Jpeg(1600), full = Jpeg(4000), lossless = [0xFF, 0xD8, 0xFF, 0xC3, 0, 11, 8, 0x10, 0, 0x20, 0, 1, 1, 0x11, 0];
        byte[] raw = [.. new byte[100], .. small, .. lossless, .. full, .. screen, .. new byte[5000]];
        Assert.Equal(screen, EmbeddedPicture.Find(raw)!.Value[..screen.Length].ToArray()); // large enough, and no larger than needed
        Assert.Null(EmbeddedPicture.Find(new byte[] { 1, 2, 3 }));
        static LostFile F(string name, byte[] data) => new() { Name = name, Size = data.Length, Source = LostSource.FileTable, Blocks = new MemorySource(data), Extents = [new(0, data.Length)] };
        var (picture, note) = Volt.Desktop.ViewModels.RecoveryViewModel.Load(F("a.nef", raw)); // no codec can open this one
        Assert.NotNull(picture);
        Assert.NotEmpty(note);
        Assert.Null(Volt.Desktop.ViewModels.RecoveryViewModel.Load(F("a.jpg", raw)).Picture); // a broken JPEG must not be replaced by its thumbnail
        Assert.Empty(Volt.Desktop.ViewModels.RecoveryViewModel.Load(F("b.jpg", screen)).Text);
    }

    /// <summary>Without its extension Windows opens no HEIC, and the empty preview looked as if every photo of an iPhone were lost.</summary>
    [Theory]
    [InlineData("a.heic", "heic", true)]
    [InlineData("a.avif", "avif", true)]
    [InlineData("a.heic", "\0\0\0\0", false)] // its beginning is gone: nothing to be hopeful about
    public void An_empty_preview_of_a_phone_picture_is_explained(string name, string brand, bool explained)
    {
        var data = new byte[5000];
        if (brand[0] != '\0') { data[3] = 24; System.Text.Encoding.ASCII.GetBytes("ftyp" + brand).CopyTo(data, 4); }
        var (picture, text) = Volt.Desktop.ViewModels.RecoveryViewModel.Load(new LostFile { Name = name, Size = data.Length, Source = LostSource.FileTable, Blocks = new MemorySource(data), Extents = [new(0, data.Length)] });
        Assert.Null(picture);
        Assert.Equal(explained, text.Length > 0);
    }

    /// <summary>Saving to the searched drive overwrites what is to be saved. A share of this PC is the same drive in disguise.</summary>
    [Fact]
    public void The_searched_drive_is_recognised_behind_a_share()
    {
        string here = Path.GetTempPath(), share = @"\\localhost\" + here[0] + "$" + here[2..];
        Assert.True(FileRecovery.SameVolume(here[..3], here));
        Assert.NotNull(FileRecovery.VolumeNumber(here));
        Assert.Null(FileRecovery.VolumeNumber(@"\\localhost\no-such-share-of-volt\x"));
        bool reachable = Directory.Exists(share); // needs administrator rights
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") Assert.True(reachable, "the servers of GitHub should be able to try this");
        if (reachable) Assert.True(FileRecovery.SameVolume(here[..3], share));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_file_and_a_folder_of_the_same_name_both_come_back(bool fileFirst)
    {
        string root = Directory.CreateTempSubdirectory("volt-same").FullName, image = Path.Combine(root, "empty.img"), target = Path.Combine(root, "out");
        try
        {
            File.WriteAllBytes(image, new byte[4096]);
            byte[] data = [1, 2, 3, 4, 5];
            LostFile F(string name, string folder) => new() { Name = name, Folder = folder, Size = data.Length, Source = LostSource.FileTable, Blocks = new MemorySource(data), Extents = [new(0, data.Length)] };
            LostFile[] files = [F("data", ""), F("one.bin", "data"), F("two.bin", @"data\deeper")];
            if (!fileFirst) Array.Reverse(files);
            using var recovery = new FileRecovery(image);
            var r = recovery.Restore(files, target, keepFolders: true, null, default);
            Assert.Equal((3, 0), (r.Written, r.Failed));
            Assert.Equal(3, Directory.GetFiles(target, "*", SearchOption.AllDirectories).Length);
            Assert.Single(Directory.GetDirectories(target)); // both files of the folder stay together
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_clone_is_another_drive_and_a_share_is_the_same_one()
    {
        Assert.True(FileRecovery.Same("v1", 7, "V1", 7));
        Assert.False(FileRecovery.Same("v1", 7, "v2", 7)); // a clone keeps the number of the original
        Assert.True(FileRecovery.Same("v1", 7, null, 7)); // a share has no name of its own
        Assert.False(FileRecovery.Same("v1", 7, null, 8));
        Assert.False(FileRecovery.Same("v1", null, null, null)); // nobody tells: the paths themselves are compared next
    }
}
