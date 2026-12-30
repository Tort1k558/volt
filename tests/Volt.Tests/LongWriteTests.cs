using Volt.Bench;
using Volt.Desktop.Controls;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"Starts copying fast, then dramatically drops in speed" (superuser.com/questions/1561385, 1534561).</summary>
public class LongWriteTests
{
    /// <param name="speed">MB/s at a second.</param>
    private static List<WriteSample> Copy(double seconds, Func<double, double> speed, double every = 0.25)
    {
        var list = new List<WriteSample> { new(0, 0) };
        for (double t = every; t <= seconds + 0.001; t += every) list.Add(new(t, list[^1].Bytes + (long)(speed(t - every / 2) * 1e6 * every)));
        return list;
    }

    [Theory]
    [InlineData(3000, 420, 14)] // an NVMe drive with three bits per cell
    [InlineData(1700, 95, 8)] // one with four
    [InlineData(520, 160, 40)] // SATA
    [InlineData(160, 18, 12)] // a stick
    public void A_full_fast_part_is_found_with_its_size(double fast, double slow, double after)
    {
        var random = new Random(3);
        var v = LongWrite.Judge(Copy(after + 20, t => (t < after ? fast : slow) * (0.9 + random.NextDouble() * 0.2)));
        Assert.Equal("drop", v.Key);
        Assert.InRange(v.StartMBps, fast * 0.9, fast * 1.1);
        Assert.InRange(v.EndMBps, slow * 0.85, slow * 1.15);
        Assert.InRange(v.DropAt, fast * (after - 1.5) * 1e6 * 0.9, fast * (after + 1.5) * 1e6 * 1.1);
    }

    [Fact]
    public void A_drive_that_keeps_its_speed_is_not_blamed()
    {
        var random = new Random(4);
        Assert.Equal("steady", LongWrite.Judge(Copy(60, _ => 170 + random.Next(-25, 25))).Key);
        Assert.Equal("steady", LongWrite.Judge(Copy(60, t => t is > 20 and < 23 ? 30 : 500)).Key); // one short pause
        Assert.Equal("steady", LongWrite.Judge(Copy(60, t => 200 - t)).Key); // a hard disk gets a little slower towards its inside
    }

    [Fact]
    public void Up_and_down_is_no_full_cache()
    {
        var v = LongWrite.Judge(Copy(60, t => t % 10 < 5 ? 400 : 20));
        Assert.Equal(("uneven", 0L), (v.Key, v.DropAt));
        Assert.True(v.EndMBps < v.StartMBps);
    }

    [Fact]
    public void A_stick_with_requests_of_seconds_is_judged_too()
    {
        // 8 MB at once, and each takes one and a half seconds.
        var v = LongWrite.Judge(Copy(60, _ => 5.3, every: 1.5));
        Assert.Equal("steady", v.Key);
        Assert.InRange(v.EndMBps, 5, 5.6);
        Assert.Equal("short", LongWrite.Judge(Copy(1, _ => 5000)).Key);
        Assert.Equal("short", LongWrite.Judge([new(0, 0)]).Key);
    }

    [Fact]
    public void It_stops_when_the_answer_is_known_and_not_before()
    {
        double Speed(double t) => t < 10 ? 2000 : 300;
        Assert.False(LongWrite.Known(Copy(9, Speed)));
        Assert.False(LongWrite.Known(Copy(18, Speed)));
        Assert.True(LongWrite.Known(Copy(27, Speed)));
        Assert.False(LongWrite.Known(Copy(100, _ => 300)));
    }

    [Fact]
    public void The_time_of_a_copy_counts_both_parts()
    {
        var v = new LongWriteVerdict("drop", 2000, 100, 10_000_000_000);
        Assert.Equal(5 + 400, v.TimeFor(50_000_000_000).TotalSeconds, 1);
        Assert.Equal(2, v.TimeFor(4_000_000_000).TotalSeconds, 1); // fits into the fast part
        Assert.Equal(500, new LongWriteVerdict("steady", 100, 100).TimeFor(50_000_000_000).TotalSeconds, 1);
        Assert.Contains("7", DiskSpeedViewModel.Lasting(TimeSpan.FromSeconds(405)));
    }

    [Theory]
    [InlineData(1000L << 30, "NTFS", LongWrite.Most)]
    [InlineData(40L << 30, "NTFS", 20L << 30)]
    [InlineData(100L << 30, "FAT32", (4L << 30) - (8 << 20))]
    [InlineData(3L << 30, "NTFS", 0)]
    public void It_never_fills_the_drive(long free, string system, long expected) => Assert.InRange(LongWrite.SizeFor(free, system), Math.Max(0, expected - (8 << 20)), expected);

    [Fact]
    public void A_real_file_is_written_and_gone()
    {
        using var temp = new TempDir();
        string old = Path.Combine(temp.Path, "volt-diskspeed-0123456789abcdef0123456789abcdef.tmp"), foreign = Path.Combine(temp.Path, "mine.tmp");
        foreach (string f in new[] { old, foreign }) { File.WriteAllText(f, "x"); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddHours(-3)); }
        double last = 0;
        var r = LongWrite.Run(temp.Path, 64 << 20, (_, done) => { Assert.True(done >= last); last = done; }, longest: TimeSpan.FromSeconds(20));
        Assert.Equal(64 << 20, r.Samples[^1].Bytes);
        Assert.Equal([foreign], Directory.GetFiles(temp.Path)); // what a pulled-out drive has kept is removed, and nothing of others
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => LongWrite.Run(temp.Path, 64 << 20, token: source.Token));
        Assert.Equal([foreign], Directory.GetFiles(temp.Path));
    }

    [Theory]
    [InlineData("steady")]
    [InlineData("drop")]
    [InlineData("uneven")]
    [InlineData("short")]
    public void Every_answer_has_its_words(string key)
    {
        Assert.NotEqual("ds.long." + key, Loc.T("ds.long." + key));
        Assert.NotEqual("ds.long." + key + ".text", Loc.T("ds.long." + key + ".text"));
    }

    [Theory]
    [InlineData(3105, 5000)]
    [InlineData(1000, 1000)]
    [InlineData(17, 20)]
    [InlineData(0.4, 1)]
    public void The_scale_has_round_numbers(double most, double top) => Assert.Equal(top, WriteCurveView.NiceTop(most));

    // ---- causes ----
    private static DiskSpeedResult Result(double read, double write)
    {
        DiskSpeedValue V(double mb) => new(mb, mb, 1, 1);
        return new([new(DiskPattern.Standard[0], V(read), V(write)), new(DiskPattern.Standard[3], V(5), V(1))], 1, 1);
    }

    [Fact]
    public void Usb_is_blamed_only_when_it_is_the_limit()
    {
        Assert.Equal("held", DiskSpeedViewModel.UsbWord("held", Result(38, 20)));
        Assert.Equal("old", DiskSpeedViewModel.UsbWord("old", Result(33, 9)));
        Assert.Equal("", DiskSpeedViewModel.UsbWord("old", Result(12, 4))); // slower than the port: that is the stick itself
        Assert.Equal("fast", DiskSpeedViewModel.UsbWord("fast", Result(38, 20)));
        Assert.Equal("usb.fast", DiskSpeedViewModel.TextKey("unknown", "fast", "USB", ""));
        Assert.Contains("10", DiskSpeedViewModel.WritesSlowly(Result(150, 15)));
        Assert.Equal("", DiskSpeedViewModel.WritesSlowly(Result(150, 90)));
        foreach (string key in new[] { "usb.held", "usb.old", "usb.fast", "ok.hdd", "ok.sata" }) Assert.NotEqual($"ds.verdict.{key}.text", Loc.T($"ds.verdict.{key}.text"));
    }

    [Fact]
    public void The_connection_is_read_from_what_the_hub_says()
    {
        var info = new byte[35];
        (info[6], info[7], info[23]) = (0x00, 0x02, 2);
        Assert.Equal("old", UsbLink.PaceOf(info, 0, known: true));
        Assert.Equal("", UsbLink.PaceOf(info, 0, known: false)); // the hub did not answer: nothing is claimed
        Assert.Equal("held", UsbLink.PaceOf(info, 2, known: true));
        info[6] = 0x10; // USB 2.10: may be a USB 3 device behind an old cable
        Assert.Equal("", UsbLink.PaceOf(info, 0, known: true));
        info[23] = 3;
        Assert.Equal("fast", UsbLink.PaceOf(info, 3, known: true));
    }

    [Fact]
    public void A_full_hot_or_ailing_drive_is_named_when_it_is_slow()
    {
        string full = Loc.F("ds.full", "4"), hot = Loc.T("ds.hot"), ailing = Loc.T("ds.ailing");
        Assert.Contains(full, DiskSpeedViewModel.Cause("slow", null, false, free: 0.04, media: "SSD"));
        Assert.DoesNotContain(full, DiskSpeedViewModel.Cause("slow", null, false, free: 0.04, media: "HDD"));
        Assert.Equal("", DiskSpeedViewModel.Cause("ok", null, false, free: 0.04, media: "SSD", ailing: true, hot: true)); // a fast drive needs no excuse
        string both = DiskSpeedViewModel.Cause("slow", null, false, ailing: true, hot: true);
        Assert.True(both.IndexOf(ailing, StringComparison.Ordinal) < both.IndexOf(hot, StringComparison.Ordinal));
        NvmeHealthLog Log(byte warning, long minutes) => new(warning, 70, 100, 10, 1, 1, 1, 1, 1, 1, 0, 0, minutes, 0);
        Assert.True(DiskSpeedViewModel.TooHot(Log(0, 5), Log(0, 6)));
        Assert.True(DiskSpeedViewModel.TooHot(null, Log(2, 5)));
        Assert.False(DiskSpeedViewModel.TooHot(Log(0, 5), Log(0, 5)));
        Assert.False(DiskSpeedViewModel.TooHot(null, null));
    }
}
