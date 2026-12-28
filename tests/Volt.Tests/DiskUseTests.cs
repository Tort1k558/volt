using Volt.Core.Analysis;

namespace Volt.Tests;

public class DiskUseTests
{
    private static DiskRequest R(string process, double start, double end, string file = "", long offset = 0, int size = 4096, int id = 1) => new(0, process, id, file, size, false, offset, start, end);

    [Fact]
    public void Waiting_side_by_side_is_divided_and_never_counted_twice()
    {
        // a alone for 100 ms, then both for 100 ms, nothing for the rest of the second.
        var load = Assert.Single(DiskUse.Analyze([R("a", 0, 200), R("b", 100, 200)], 1000));
        Assert.Equal(0.2, load.Busy, 6);
        Assert.Equal([("a", 0.75), ("b", 0.25)], load.Users.Select(u => (u.Name, Math.Round(u.Share, 6))));
        Assert.False(load.IsBusy);
        // Thirty requests in the queue all the time: busy to 100 %, not to 3000 %.
        Assert.Equal(1, DiskUse.Analyze(Enumerable.Range(0, 30).Select(i => R("a", 0, 1000, id: i)).ToList(), 1000)[0].Busy, 6);
    }

    [Fact]
    public void A_build_on_a_hard_disk_is_named_by_its_folder()
    {
        var random = new Random(2);
        var list = Enumerable.Range(0, 200).Select(i => R("clang", i * 5, i * 5 + 40, $@"D:\Work\src\part{i % 9}\file{i}.h", random.NextInt64(400L << 30), id: i % 12)).ToList();
        var load = DiskUse.Analyze(list, 1040)[0];
        Assert.True(load.IsBusy && load.Scattered && !load.Paging);
        Assert.Equal((@"D:\Work\src", 12), (load.Users[0].Folder, load.Users[0].Processes));
    }

    [Fact]
    public void A_single_file_is_named_itself_and_the_page_file_is_recognised()
    {
        var load = DiskUse.Analyze([R("System", 0, 900, @"C:\pagefile.sys"), R("x", 900, 1000, @"C:\a\b.txt")], 1000)[0];
        Assert.Equal(@"C:\pagefile.sys", load.Users[0].Folder);
        Assert.True(load.Paging);
    }

    [Fact]
    public void Without_names_nothing_is_claimed()
    {
        Assert.Equal("", DiskUse.Place([("", 9), (@"C:\a\b.txt", 1)]));
        Assert.Equal("", DiskUse.Place([]));
        Assert.Empty(DiskUse.Analyze([], 1000));
    }

    [Fact]
    public void Reading_one_large_file_is_not_scattered()
    {
        var load = DiskUse.Analyze(Enumerable.Range(0, 100).Select(i => R("copy", i * 10, i * 10 + 10, @"D:\film.mkv", i * (1L << 20), 1 << 20)).ToList(), 1000)[0];
        Assert.True(load.IsBusy);
        Assert.False(load.Scattered);
    }

    /// <summary>An SSD at 97 % with 20 MB/s, 7.5 ms for an answer and good health: the driver of the controller was to blame (superuser.com/questions/1941615).</summary>
    [Theory]
    [InlineData(320, 7.5, 65536, true)]      // that one: three requests side by side
    [InlineData(620, 1.6, 32768, true)]
    [InlineData(9000, 0.11, 4096, false)]    // small requests one after the other on a sound drive
    [InlineData(9000, 3.5, 4096, false)]     // the same with a queue of 32: each waits long, the drive is quick
    [InlineData(480, 2.05, 1 << 20, false)]  // a large copy at full speed
    [InlineData(480, 2.0, 4096, false, true)] // a database that wants every write confirmed
    [InlineData(150, 6.0, 4096, true, true)]
    [InlineData(80, 12.0, 1 << 20, false)]   // writing after the quick part of a simple SSD is full
    public void A_drive_that_answers_slowly_is_told_from_one_that_has_much_to_do(int perSecond, double ms, int size, bool slow, bool write = false)
    {
        var load = DiskUse.Analyze(Enumerable.Range(0, perSecond).Select(i => { double at = i * 1000.0 / perSecond; return R("a", at, at + ms, @"C:\x", i * 9_000_000L, size) with { Write = write }; }).ToList(), 1000)[0];
        Assert.True(load.IsBusy);
        Assert.Equal(slow, load.AnswersSlowly);
    }
}
