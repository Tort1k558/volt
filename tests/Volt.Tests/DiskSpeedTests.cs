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

    [Theory]
    [InlineData("SATA", "SSD", 260, 90, "busy")]
    [InlineData("SATA", "SSD", 550, 3, "busy")]
    [InlineData("SATA", "SSD", 550, 122, "ok")] // fast in spite of the others
    [InlineData("USB", "", 40, 2, "unknown")]
    public void A_drive_in_use_by_others_is_not_called_slow(string bus, string media, double large, double small, string expected)
    {
        var r = Result(large, small);
        Assert.Equal(expected, DiskSpeed.Judge(bus, media, r with { Lines = [r.Lines[0] with { Read = r.Lines[0].Read! with { Disturbed = true } }, r.Lines[1]] }));
    }

    [Theory]
    [InlineData(1000, 1050, 0, false)] // five percent
    [InlineData(1000, 1500, 0, true)]
    [InlineData(1000, 900, 0, false)] // a cache answered: never negative
    public void Large_requests_are_compared_by_bytes(long ownMB, long allMB, long requests, bool disturbed)
    {
        var v = DiskSpeed.WithOthers(new(1, 1, 1, 1), DiskPattern.Standard[0], ownMB << 20, allMB << 20, requests, 2);
        Assert.Equal(disturbed, v.Disturbed);
        Assert.True(v.OthersMBps >= 0);
    }

    [Fact]
    public void Many_small_requests_of_others_disturb_even_with_few_bytes() =>
        Assert.True(DiskSpeed.WithOthers(new(1, 1, 1, 1), DiskPattern.Standard[3], 10_000 * 4096, 10_000 * 4096 + 2000 * 512, 12_000, 2).Disturbed);

    [Fact]
    public void Another_reader_on_the_drive_is_noticed()
    {
        using var temp = new TempDir();
        using (var counters = DriveCounters.For(temp.Path)) if (counters is null) return; // a drive without counters
        string path = Path.Combine(temp.Path, "other.bin");
        File.WriteAllBytes(path, new byte[16 << 20]);
        using var stop = new CancellationTokenSource();
        var other = new Thread(() =>
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, (FileOptions)0x20000000);
            using var buffer = new NativeBuffer(1 << 20);
            while (!stop.IsCancellationRequested) for (int i = 0; i < 16; i++) RandomAccess.Read(file.SafeFileHandle, buffer.AsSpan(0, 1 << 20), (long)i << 20);
        }) { IsBackground = true };
        other.Start();
        var r = DiskSpeed.Run(temp.Path, Short with { Write = false, RunTime = TimeSpan.FromSeconds(1) }, [DiskPattern.Standard[1]]);
        stop.Cancel();
        other.Join();
        Assert.True(r.Lines[0].Read!.Disturbed, $"others {r.Lines[0].Read!.OthersMBps:0} MB/s, own {r.Lines[0].Read!.MBps:0} MB/s");
    }
}
