using Volt.Windows.Crashes;
using Volt.Windows.Optimization;

namespace Volt.Tests;

public class MemoryWatchTests
{
    private const string File = @"C:\pagefile.sys";
    private static PageFileState State(int allocatedMB, bool automatic = false, int? initial = null, int maximum = 0, long ramMB = 24488) => new()
    {
        AutomaticAllDrives = automatic, RamMB = ramMB, Usage = [new(File, allocatedMB, 0, 0)], Settings = initial is { } i ? [new(File.ToLowerInvariant(), i, maximum)] : [],
    };
    private static double Growth(PageFileState s, long total = 487_800, long free = 36_000) => MemoryWatch.GrowthMB(s, _ => (total, free));

    [Fact]
    public void A_managed_page_file_grows_to_an_eighth_of_the_drive()
    {
        // The development PC: memory 23.9 GB, drive 476 GB. Windows itself noted a limit of 83.4 GB there.
        double most = 24488 + 30254 + Growth(State(30254, initial: 0));
        Assert.InRange(most / 1024, 83.0, 84.0);
        Assert.Equal(Growth(State(30254, initial: 0)), Growth(State(30254, automatic: true)));
    }

    [Fact]
    public void Free_space_and_a_fixed_maximum_limit_the_growth()
    {
        Assert.Equal(4000 - 1024, Growth(State(30254, initial: 0), free: 4000));
        Assert.Equal(0, Growth(State(6144, initial: 6144, maximum: 6144)));
        Assert.Equal(2048, Growth(State(6144, initial: 6144, maximum: 8192)));
        Assert.Equal(0, Growth(new PageFileState { RamMB = 24488 })); // no page file
    }

    [Fact]
    public void The_same_share_warns_only_when_nothing_can_grow()
    {
        var fixedSize = new MemoryWatch();
        var managed = new MemoryWatch();
        for (int i = 0; i < 20; i++) { fixedSize.Look(29_000, 30_700, 0); managed.Look(52_000, 54_700, 30_700); }
        Assert.True(fixedSize.Warning); // the summer of the development PC: 30 GB and no more
        Assert.False(managed.Warning); // 95 %, but 30 GB can still be added
    }

    [Fact]
    public void One_warning_until_there_is_clearly_more_room()
    {
        var w = new MemoryWatch();
        int warnings = 0;
        void Look(double promised, int times) { for (int i = 0; i < times; i++) if (w.Look(promised, 30_000, 0)) warnings++; }
        Look(29_000, MemoryWatch.Patience - 1); Look(20_000, 1); // a program that started and gave it back
        Assert.Equal(0, warnings);
        Look(29_000, 100); Look(27_500, 10); Look(29_000, 100); // up and down near the limit
        Assert.Equal((1, true), (warnings, w.Warning));
        Look(20_000, 1); Look(29_000, 100);
        Assert.Equal(2, warnings);
    }

    [Fact]
    public void This_pc_can_be_asked()
    {
        Assert.InRange(MemoryWatch.GrowthMB(), 0, 1 << 24);
        Assert.NotNull(MemoryWatch.LargestBesides(-1));
    }
}
