using System.Globalization;
using System.Text.Json;
using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Optimization;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>Found in the review before beta.35.</summary>
public class FourthReviewTests
{
    // ---- stutters ----
    /// <summary>As beta.34 has written it: the kinds are kept as numbers, and a new one in the middle gave all behind it another meaning.</summary>
    [Fact]
    public void Findings_of_older_versions_keep_their_meaning()
    {
        const string old = """{"Key":"device","Program":"game.exe","Culprit":"game.exe","Detail":"","Path":["game.exe"],"TotalMs":200,"MainMs":150,"Frame":true,"Parts":[{"Kind":3,"Who":"game.exe","Ms":150},{"Kind":5,"Who":"","Ms":30},{"Kind":4,"Who":"game.exe","Ms":20},{"Kind":2,"Who":"game.exe","Ms":10}],"Blames":false}""";
        var f = JsonSerializer.Deserialize<FreezeFinding>(old)!;
        Assert.Equal([ChainKind.Device, ChainKind.Unknown, ChainKind.Idle, ChainKind.Disk], f.Parts.Select(p => p.Kind));
    }

    /// <summary>The numbers that are in the recordings of everybody, and the two that came later.</summary>
    [Fact]
    public void Kinds_keep_their_numbers() => Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], new[] { ChainKind.Cpu, ChainKind.Queue, ChainKind.Disk, ChainKind.Device, ChainKind.Idle, ChainKind.Unknown, ChainKind.DiskBusy, ChainKind.Driver }.Select(k => (int)k));

    // ---- drivers ----
    /// <summary>Each call kept by itself filled the memory on a PC with many interrupts.</summary>
    [Fact]
    public void Many_short_calls_are_added_up_and_not_kept_one_by_one()
    {
        var b = new BlockedStretches(200, 5000);
        for (int i = 0; i < 100_000; i++) b.Add(i % 2, i * 20, i * 20 + 4, (ulong)(i % 3)); // two seconds
        b.Add(0, 2_100_000, 2_101_000, 9);
        b.Finish();
        Assert.Equal(1000, Assert.Single(b.Found).LengthUs, 3);
        Assert.InRange(b.Pooled.Count(), 1, 802);
        Assert.Equal(400_000, b.Pooled.Sum(p => p.Parts.Values.Sum()), 0);
    }

    [Fact]
    public void Short_and_long_calls_together_take_no_more_than_there_was()
    {
        var d = new TraceData { Threads = { [Game] = new(100, "game.exe") }, End = 200, DriversSeen = true };
        d.Switches.Add(new(0, 0, 0, Game, true, false));
        d.Drivers.Add(new(0, 20, 120, [("long.sys", 100)]));
        // A fifth of the time in every five ms, also beside the long one.
        for (int t = 0; t < 200; t += 5) d.Drivers.Add(new(0, t, t + 5, [("short.sys", 1)], Many: true));
        double Of(double from, double to, string driver) => new WaitChain(d).Explain(Game, from, to).Parts.Where(p => p.Detail == driver).Sum(p => p.Ms);
        Assert.Equal(20, Of(130, 200, "short.sys") + Of(0, 20, "short.sys") + Of(120, 130, "short.sys"), 3);
        Assert.InRange(Of(50, 60, "long.sys"), 8, 10); // in the middle of the long one: it must be found
        var whole = new WaitChain(d).Explain(Game, 50, 60);
        Assert.Equal(10, whole.Parts.Sum(p => p.Ms), 3);
        Assert.Equal(("long.sys", 200d), (new WaitChain(d).Explain(Game, 0, 200).Parts.Where(p => p.Kind == ChainKind.Driver).MaxBy(p => p.Ms)!.Detail, new WaitChain(d).Explain(Game, 0, 200).Parts.Sum(p => p.Ms)));
    }

    [Fact]
    public void Nobody_is_told_to_remove_a_driver_that_is_not_known()
    {
        FreezeFinding f = new("driver", "game.exe", "", "", ["game.exe"], 200, 150, true, [], true);
        Assert.Equal(Loc.T("frz.advice.driver.unknown"), FreezeReport.AdviceFor(f));
        Assert.Equal(Loc.T("dpc.advice.windows"), FreezeReport.AdviceFor(f with { Culprit = "ntoskrnl.exe" }));
    }

    [Fact]
    public void A_thread_number_that_two_programs_have_used_accuses_neither()
    {
        var threads = new Dictionary<int, ThreadOwner> { [7] = new(100, "game.exe") };
        HashSet<int> alive = [7];
        Dictionary<int, string> programs = new() { [100] = "game.exe", [200] = "other.exe" };
        void Note(int thread, params int[] processes) { foreach (int p in processes) Volt.Windows.Latency.FlightRecorder.Note(threads, alive, programs, thread, p); }
        Note(7, 200); // exists: Windows itself has told whose it is
        Note(8, 200, 200);
        Note(9, 200, 100, 200);
        Note(10, 300, 200); // the first program has ended and is known by its number only
        Note(11, 300);
        Assert.Equal(["game.exe", "other.exe", "", "", ""], Enumerable.Range(7, 5).Select(i => threads[i].Name));
    }

    private const int Game = 1, Other = 2, Windows = 50;
    private static ChainKind Waited(params DiskEvent[] others)
    {
        var d = new TraceData { Threads = { [Game] = new(100, "game.exe"), [Other] = new(200, "other.exe"), [Windows] = new(4, "System") }, End = 110 };
        d.Switches.Add(new(0, 0, 0, Game, true, false));
        d.Switches.Add(new(10, 0, Game, 0, true, false));
        d.Disk.Add(new(10, 99.9, Game, @"D:\game\a.pak", 64 << 10, false));
        d.Disk.AddRange(others);
        d.Readies.Add(new(100, 3, Game, true));
        d.Switches.Add(new(100, 0, 0, Game, true, false));
        return new WaitChain(d).Explain(Game, 0, 110).Main!.Kind;
    }

    /// <summary>Whoever reads a file from front to back gets most of it from Windows, which reads ahead for him.</summary>
    [Fact]
    public void What_Windows_reads_ahead_for_the_game_is_no_other_program()
    {
        DiskEvent[] Ahead(string file) => [.. Enumerable.Range(0, 11).Select(i => new DiskEvent(i * 10, i * 10 + 10, Windows, file, 1 << 20, false))];
        Assert.Equal(ChainKind.Disk, Waited(Ahead(@"D:\game\a.pak")));
        Assert.Equal(ChainKind.DiskBusy, Waited(Ahead(@"D:\other.bin")));
    }

    /// <summary>The drive itself stood still, and somebody else waited for it just like the game.</summary>
    [Fact]
    public void One_request_that_got_stuck_as_well_keeps_no_drive_busy()
    {
        Assert.Equal(ChainKind.Disk, Waited(new DiskEvent(5, 100, Other, @"D:\log.txt", 300 << 10, true)));
        // Many small ones do: a hard disk has to move its head for each.
        Assert.Equal(ChainKind.DiskBusy, Waited([.. Enumerable.Range(0, 11).Select(i => new DiskEvent(i * 10, i * 10 + 10, Other, @"D:\x", 32 << 10, false))]));
    }

    [Theory]
    [InlineData("svchost.exe")] // eighty of them count as one and take more than a gigabyte together
    [InlineData("explorer.exe")]
    [InlineData("lsass.exe")]
    [InlineData("audiodg.exe")]
    public void Nobody_is_told_to_close_what_Windows_needs(string name)
    {
        Assert.Equal(Loc.T("stut.advice.Paging"), FreezeReport.PagingAdvice(name));
        Assert.Equal(Loc.T("frz.advice.part.system"), FreezeReport.AdviceFor(new("other", "game.exe", name, "", ["game.exe", name], 200, 200, true, [])));
    }

    /// <summary>Windows gives the numbers of ended threads again. The time of the new one is less than that of the old one, and the difference was counted as work of the game.</summary>
    [Fact]
    public void A_thread_number_used_again_makes_nobody_busy()
    {
        static double Busiest(long all, (long, long)[] now, params (long, long)[] before) => Volt.Windows.Frames.ActivitySampler.Busiest(now.ToDictionary(x => x.Item1, x => x.Item2), before.ToDictionary(x => x.Item1, x => x.Item2), all);
        Assert.Equal(30, Busiest(40, [(1, 1030), (2, 10)], (1, 1000), (2, 90_000)));
        Assert.Equal(25, Busiest(40, [(1, 1015), (3, 25)], (1, 1000))); // a new one
        Assert.Equal(70, Busiest(100, [(1, 1030)], (1, 1000), (2, 5))); // one that has ended meanwhile
        Assert.Equal(0, Busiest(40, [(1, 1030)])); // the first look
    }

    // ---- languages ----
    /// <summary>The programs of Windows write in the character set of Windows, whatever language Volt speaks.</summary>
    [Theory]
    [InlineData("ru-RU")]
    [InlineData("en-US")]
    public void What_Windows_says_is_read_in_its_own_character_set(string language)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
            // A letter that this Windows can write.
            string letter = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "ru" ? "\u0436" : "\u00E9";
            Assert.Equal(letter, Shell.Run("cmd.exe", "/c echo " + letter).Trim());
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    // ---- finds by day ----
    /// <summary>A date of 1601 is an empty field, and one of 2098 a clock that was wrong. Neither may stand on top of the album.</summary>
    [Fact]
    public void Impossible_days_are_no_days()
    {
        static LostFile F(string name, DateTime? at) => new() { Name = name, Size = 1, Source = LostSource.FileTable, State = LostState.Whole, ModifiedUtc = at };
        var now = DateTime.UtcNow;
        LostFile[] all = [F("empty", new DateTime(1601, 1, 1, 0, 0, 1, DateTimeKind.Utc)), F("later", now.AddYears(70)), F("none", null), F("today", now), F("old", new DateTime(1965, 5, 5, 12, 0, 0, DateTimeKind.Utc))];
        var (days, _) = LostDays.Open(all, "");
        Assert.Equal([1, 1, 3], days.Select(d => d.Files.Count));
        Assert.Equal("today", days[0].Files[0].Name);
        Assert.Equal(LostFolders.Unknown, days[^1].Path);
        Assert.Equal(["empty", "later", "none"], LostDays.Open(all, LostFolders.Unknown).Files.Select(f => f.Name).Order());
    }
}
