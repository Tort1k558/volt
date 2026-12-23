using Volt.Windows.Crashes;

namespace Volt.Tests;

public class MemoryShortageTests
{
    private const long Gb = 1L << 30;
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
    private static MemoryShortage S(int daysAgo, long limit, string name, long gb, long ram = 24) => new(Now.AddDays(-daysAgo), limit * Gb, ram * Gb, [(name, gb * Gb), ("other.exe", Gb)]);

    [Fact]
    public void The_event_of_windows_is_read()
    {
        // Shortened from a real one.
        const string xml = """
            <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event"><System><EventID>2004</EventID></System><UserData>
            <MemoryExhaustionInfo xmlns="http://www.microsoft.com/Windows/Resource/Exhaustion/Detector/Events"><SystemInfo><SystemCommitLimit>32212254720</SystemCommitLimit><SystemCommitCharge>32100000000</SystemCommitCharge><PhysicalMemorySize>25677709312</PhysicalMemorySize></SystemInfo>
            <ProcessInfo><Process_1><Name>GTA5.exe</Name><ID>1</ID><CommitCharge>18790481920</CommitCharge></Process_1><Process_2><Name>Code.exe</Name><ID>2</ID><CommitCharge>1073741824</CommitCharge></Process_2><Process_3><Name></Name><CommitCharge>0</CommitCharge></Process_3></ProcessInfo></MemoryExhaustionInfo></UserData></Event>
            """;
        var s = MemoryShortages.Parse(Now, xml)!;
        Assert.Equal((30 * Gb, 25677709312L, 2), (s.LimitBytes, s.RamBytes, s.Largest.Count));
        Assert.Equal(("GTA5.exe", 18790481920L), s.Largest[0]);
        Assert.Null(MemoryShortages.Parse(Now, "<Event><System/></Event>"));
    }

    [Fact]
    public void A_small_page_file_is_named_and_so_are_the_games()
    {
        var r = MemoryShortages.Report([S(1, 30, "GTA5.exe", 17), S(5, 30, "GTA5.exe", 14), S(50, 30, "cs2.exe", 15)], Now, 30 * Gb)!;
        Assert.Equal((3, 2, "small"), (r.Count, r.RecentCount, r.Advice));
        Assert.Equal(("GTA5.exe", 2, 17 * Gb), r.Programs[0]);
    }

    [Fact]
    public void A_limit_that_has_grown_since_is_no_longer_a_problem()
    {
        // The case of the development PC: a whole summer at 30 GB, one exception later at 83.
        var events = Enumerable.Range(80, 100).Select(d => S(d, 30, "GTA5.exe", 15)).Append(S(0, 83, "testhost.exe", 37)).ToList();
        var r = MemoryShortages.Report(events, Now, 54 * Gb)!;
        Assert.Equal((101, 1, 30 * Gb, "grown"), (r.Count, r.RecentCount, r.LimitBytes, r.Advice));
    }

    [Fact]
    public void With_a_generous_limit_the_programs_are_too_large()
    {
        Assert.Equal("programs", MemoryShortages.Report([S(1, 60, "x.exe", 50)], Now, 60 * Gb)!.Advice);
        Assert.Null(MemoryShortages.Report([], Now, 60 * Gb));
    }

    [Fact]
    public void The_present_limit_is_at_least_the_physical_memory() => Assert.InRange(MemoryShortages.LimitNow(), Gb, long.MaxValue);

    [Fact]
    public void The_health_check_warns_only_of_a_habit_that_goes_on()
    {
        static List<Volt.Windows.Inventory.HealthItem> Items(params MemoryShortage[] s) { var list = new List<Volt.Windows.Inventory.HealthItem>(); Volt.Windows.Inventory.HealthCheck.Shortage(list, MemoryShortages.Report(s, Now, 30 * Gb)); return list; }
        Assert.Equal("memory.shortSmall", Assert.Single(Items(S(1, 30, "a.exe", 9), S(2, 30, "a.exe", 9))).Key);
        Assert.Empty(Items(S(1, 30, "a.exe", 9)));
        Assert.Empty(Items(S(40, 30, "a.exe", 9), S(41, 30, "a.exe", 9)));
        Assert.Empty(Items());
    }

    /// <summary>The advice that would have brought the crashes back: 3 GB of the page file were filled, so "it can be smaller".</summary>
    [Fact]
    public void The_page_file_is_judged_by_what_was_promised_and_not_by_what_is_filled()
    {
        var past = MemoryShortages.Report([S(90, 30, "GTA5.exe", 17), S(95, 30, "GTA5.exe", 15)], Now, 43 * Gb);
        double most = MemoryShortages.MostPromisedMB(double.NaN, 43 * Gb, past);
        Assert.Equal(43 * 1024, most);
        Assert.Equal("short", Volt.Windows.Optimization.PageFile.Advice(19456, 24488, most, past!.Count));
        // The size Volt sets by its button covers it as well: before, it was half of the memory.
        Assert.True(24488 + Volt.Windows.Optimization.PageFile.Recommend(24488, most).InitialMB >= most * 1.2);
    }

    [Theory]
    [InlineData(40960, 32768, 20000, 0, "spare")] // 40 GB of page file, never more than 20 GB asked for
    [InlineData(19456, 32768, 45000, 0, "needed")]
    [InlineData(40960, 32768, 20000, 5, "short")]
    [InlineData(40960, 32768, double.NaN, 0, "needed")] // nothing known: no advice to make it smaller
    public void Making_it_smaller_is_suggested_only_with_reason(long allocated, long ram, double most, int shortages, string advice) =>
        Assert.Equal(advice, Volt.Windows.Optimization.PageFile.Advice(allocated, ram, most, shortages));
}
