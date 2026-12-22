using Volt.Windows.Inventory;
using Volt.Windows.Space;

namespace Volt.Tests;

public class SpaceHistoryTests
{
    private const long GB = 1L << 30;

    private static SpaceNode File(string name, long bytes) => new() { Name = name, Bytes = bytes, Files = 1 };
    private static SpaceNode Folder(string name, long small, params SpaceNode[] children)
    {
        var node = new SpaceNode { Name = name, Folder = true, Children = children, SmallBytes = small, Bytes = small + children.Sum(c => c.Bytes) };
        foreach (var c in children) c.Parent = node;
        return node;
    }
    private static SpaceReport Report(SpaceNode root, DateTime at) => new(new(1, root.Bytes, 0), root, at);

    [Fact]
    public void Growth_is_reported_where_it_happened_and_only_once()
    {
        var before = Folder(@"C:\", 0, File("pagefile.sys", 22 * GB), Folder("Users", 0, Folder("lolod", 0, Folder("cache", 3 * GB), File("old.iso", 4 * GB))));
        var now = Folder(@"C:\", 0, File("pagefile.sys", 29 * GB), Folder("Users", 0, Folder("lolod", 0, Folder("cache", 5 * GB), Folder("new", 0, File("a.bin", 2 * GB)))));
        var r = SpaceHistory.Compare(before, now, GB);
        Assert.Equal([@"C:\Users\lolod\cache", @"C:\Users\lolod\new", @"C:\Users\lolod\old.iso", @"C:\pagefile.sys"], r.Select(c => c.Path).Order(StringComparer.Ordinal));
        Assert.Equal((7 * GB, @"C:\pagefile.sys"), (r[0].Change, r[0].Path));
        Assert.Equal(now.Bytes - before.Bytes, r.Sum(c => c.Change)); // everything is explained
        Assert.True(r[^1].Change < 0);
    }

    [Fact]
    public void Many_small_changes_are_summed_in_their_folder()
    {
        var before = Folder(@"C:\", 0, Folder("logs", 0, File("a", GB), File("b", GB)));
        var now = Folder(@"C:\", 0, Folder("logs", 0, File("a", GB + GB * 6 / 10), File("b", GB + GB * 6 / 10)));
        var change = Assert.Single(SpaceHistory.Compare(before, now, GB));
        Assert.Equal(@"C:\logs", change.Path);
        Assert.Equal(GB * 6 / 10 * 2, change.Change);
    }

    [Fact]
    public void Snapshots_survive_a_round_trip_and_do_not_pile_up()
    {
        using var temp = new TempDir();
        var history = new SpaceHistory(temp.Path);
        var root = Folder(@"C:\", 7, Folder("папка", 1, File("файл с пробелом.bin", 3 * GB)), File("x", 2 * GB));
        var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        history.Save(Report(root, start));
        var loaded = SpaceHistory.Load(Assert.Single(history.List(@"C:\", false)).File)!;
        Assert.Equal(root.Bytes, loaded.Bytes);
        Assert.Equal(@"C:\папка\файл с пробелом.bin", loaded.Children[0].Children[0].Path);
        Assert.Empty(SpaceHistory.Compare(loaded, root, 1));
        for (int day = 1; day <= 20; day++) history.Save(Report(root, start.AddDays(day)));
        Assert.Equal(SpaceHistory.Keep, history.List(@"C:\", false).Count);
        Assert.Empty(history.List(@"D:\", false));
        Assert.Empty(history.List(@"C:\", true)); // scans of the other kind are kept apart
        // Repeated scans within an hour do not push out the older ones.
        for (int minute = 1; minute <= 30; minute++) history.Save(Report(root, start.AddDays(20).AddMinutes(minute)));
        Assert.True(history.List(@"C:\", false).Count(s => s.TakenUtc < start.AddDays(20)) >= SpaceHistory.Keep - 3);
    }

    [Fact]
    public void A_damaged_snapshot_is_ignored()
    {
        using var temp = new TempDir();
        string file = Path.Combine(temp.Path, "space-Cf-20261201-000000.gz");
        System.IO.File.WriteAllText(file, "broken");
        Assert.Empty(SpaceHistory.Compare(file, Folder(@"C:\", 0), 1));
    }
}

public class MftScannerTests
{
    [Fact]
    public void Runs_are_decoded_including_backward_jumps_and_holes()
    {
        var a = new byte[80];
        a[32] = 64;
        // 0x18 clusters at 0x5634; 8 clusters 16 back; a hole of 4.
        new byte[] { 0x21, 0x18, 0x34, 0x56, 0x11, 0x08, 0xF0, 0x01, 0x04, 0x00 }.CopyTo(a, 64);
        Assert.Equal([new(0x5634, 0x18), new(0x5624, 8), new(-1, 4)], MftScanner.Runs(a));
    }

    [Fact]
    public void A_record_that_was_being_written_is_refused()
    {
        var r = new byte[1024];
        r[4] = 48; r[6] = 3;
        r[48] = 7; r[50] = 0xAA; r[52] = 0xBB;
        r[510] = 7; r[1022] = 7;
        Assert.True(MftScanner.Repair(r, 512));
        Assert.Equal((0xAA, 0xBB), (r[510], r[1022]));
        r[510] = 9;
        Assert.False(MftScanner.Repair(r, 512));
    }

    [Fact]
    public void Only_whole_drives_are_read_this_way() => Assert.False(MftScanner.Supports(Path.GetTempPath()));
}
