using Volt.Bench;

namespace Volt.Tests;

public class DiskSpeedTests
{
    private static readonly DiskSpeedOptions Short = new() { FileBytes = 32L << 20, Runs = 1, RunTime = TimeSpan.FromMilliseconds(150) };

    [Fact]
    public void All_lines_are_measured_and_the_file_is_gone()
    {
        using var temp = new TempDir();
        var seen = new List<double>();
        var r = DiskSpeed.Run(temp.Path, Short, report: p => seen.Add(p.Done));
        Assert.Equal(4, r.Lines.Count);
        foreach (var line in r.Lines)
            foreach (var v in new[] { line.Read, line.Write })
            {
                Assert.NotNull(v);
                Assert.True(v.MBps > 0 && v.LatencyUs > 0 && v.P99Us > 0);
                Assert.Equal(v.MBps * 1e6 / line.Pattern.Block, v.Iops, v.Iops * 0.01);
            }
        Assert.Equal(seen.Order(), seen);
        Assert.Equal(1, seen[^1]);
        Assert.Empty(Directory.GetFiles(temp.Path));
        // The file itself and at most two passes per written line.
        Assert.InRange(r.WrittenBytes, r.FileBytes, r.FileBytes * (1 + 4 * DiskSpeedOptions.MaxWritePasses) + (4L << 23));
    }

    [Fact]
    public void Reading_only_writes_nothing_but_the_file()
    {
        using var temp = new TempDir();
        var r = DiskSpeed.Run(temp.Path, Short with { Write = false }, [new("RND4K Q4T2", 4096, true, 4, 2)]);
        Assert.Null(r.Lines[0].Write);
        Assert.Equal(r.FileBytes, r.WrittenBytes);
    }

    [Fact]
    public void Cancelling_removes_the_file()
    {
        using var temp = new TempDir();
        using var source = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => DiskSpeed.Run(temp.Path, Short with { RunTime = TimeSpan.FromSeconds(20) }, report: p => { if (p.Pattern is not null) source.CancelAfter(100); }, token: source.Token));
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    [Fact]
    public void A_file_larger_than_the_free_space_is_refused()
    {
        using var temp = new TempDir();
        Assert.Throws<IOException>(() => DiskSpeed.Run(temp.Path, Short with { FileBytes = 1L << 50 }));
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    private static DiskSpeedResult Result(double large, double small, bool uneven = false)
    {
        DiskSpeedValue V(double mb, bool u = false) => new(mb, mb, 1, 1, u);
        return new([new(DiskPattern.Standard[0], V(large), null), new(DiskPattern.Standard[2], V(small, uneven), null)], 1, 1);
    }

    [Theory]
    [InlineData("NVMe", "SSD", 3700, 113, "ok")]
    [InlineData("NVMe", "SSD", 420, 113, "slow")]
    [InlineData("SATA", "SSD", 550, 122, "ok")]
    [InlineData("SATA", "SSD", 550, 3, "slowSmall")]
    [InlineData("SATA", "SSD", 260, 90, "slow")]
    [InlineData("SATA", "HDD", 68, 0.8, "ok")]
    [InlineData("USB", "", 40, 2, "unknown")]
    public void Drives_are_compared_with_their_own_kind(string bus, string media, double large, double small, string expected) =>
        Assert.Equal(expected, DiskSpeed.Judge(bus, media, Result(large, small)));

    [Fact]
    public void Large_differences_between_runs_are_said_first() => Assert.Equal("uneven", DiskSpeed.Judge("SATA", "SSD", Result(550, 122, uneven: true)));
}
