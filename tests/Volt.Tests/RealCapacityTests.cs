using System.IO;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"How to tell if you have a fake SD card" (superuser.com/questions/631633, 834124, 1655339).</summary>
public class RealCapacityTests
{
    private const long Gb = 1L << 30;

    /// <summary>A stick that says it is larger than it is.</summary>
    /// <param name="where">Where something written to an address really lands; null = nowhere.</param>
    private sealed class Stick(Func<long, long?> where)
    {
        private readonly Dictionary<long, byte[]> _held = [];
        public void Write(long at, ReadOnlySpan<byte> data) { for (int i = 0; i < data.Length; i += 4096) if (where(at + i) is { } p) _held[p] = data.Slice(i, 4096).ToArray(); }
        public void Read(long at, Span<byte> data) { for (int i = 0; i < data.Length; i += 4096) if (where(at + i) is { } p && _held.TryGetValue(p, out var b)) b.CopyTo(data[i..]); else data.Slice(i, 4096).Clear(); }
    }

    private static CapacityResult Of(long claimed, Func<long, long?> where, long begin = 5 << 20)
    {
        var stick = new Stick(where);
        long step = RealCapacity.StepFor(claimed);
        var places = new List<long>();
        for (long at = begin; at + RealCapacity.Mark <= claimed; at += step) places.Add(at);
        return RealCapacity.Check(places, claimed, (i, d) => stick.Write(places[i], d), (i, d) => stick.Read(places[i], d), null, default);
    }

    [Theory]
    [InlineData(128)]
    [InlineData(1024)]
    public void An_honest_stick_is_not_accused(int gb) => Assert.Equal(("ok", gb * Gb, 0), Of(gb * Gb, a => a) is var r ? (r.Verdict, r.Good, r.Failed) : default);

    [Theory]
    [InlineData(128, 8, true)]
    [InlineData(1024, 32, true)]
    [InlineData(1024, 64, false)]
    [InlineData(2048, 16, false)]
    public void A_forged_one_is_found_with_its_real_size(int claimed, int real, bool wraps)
    {
        // Either the upper bits of an address are dropped, and the beginning is overwritten, or it goes nowhere at all.
        var r = Of(claimed * Gb, a => a < real * Gb ? a : wraps ? a % (real * Gb) : null);
        Assert.Equal("forged", r.Verdict);
        Assert.InRange(r.Good, real * Gb - RealCapacity.StepFor(claimed * Gb), real * Gb);
    }

    [Fact]
    public void Single_bad_places_are_no_forgery()
    {
        var r = Of(128 * Gb, a => a / Gb is 20 or 77 ? null : a);
        Assert.Equal("broken", r.Verdict);
        Assert.InRange(r.Failed, 2, 4);
        Assert.Equal("broken", RealCapacity.Judge([0, 1, 2, 3], [false, false, false, false], 4).Verdict); // nothing works: no size to tell
    }

    [Fact]
    public void Errors_the_drive_reports_count_as_well()
    {
        var places = Enumerable.Range(0, 10).Select(i => i * Gb).ToList();
        var stick = new Stick(a => a);
        var r = RealCapacity.Check(places, 10 * Gb, (i, d) => { if (i >= 4) throw new IOException(); stick.Write(places[i], d); }, (i, d) => stick.Read(places[i], d), null, default);
        Assert.Equal(("forged", 6), (r.Verdict, r.Failed));
    }

    /// <summary>A forged drive would put the marks over the files that lie there.</summary>
    [Fact]
    public void A_drive_with_files_is_refused_before_anything_is_written()
    {
        using var dir = new TempDir();
        string root = Path.GetDirectoryName(dir.Path) is { } ? Directory.CreateDirectory(dir.Path + "-stick").FullName : "";
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "System Volume Information"));
            string bin = Directory.CreateDirectory(Path.Combine(root, "$RECYCLE.BIN", "S-1-5-21")).FullName;
            File.WriteAllText(Path.Combine(bin, "desktop.ini"), "x");
            Assert.True(RealCapacity.Empty(root));
            File.WriteAllText(Path.Combine(bin, "$R123.jpg"), "x");
            Assert.False(RealCapacity.Empty(root));
            File.Delete(Path.Combine(bin, "$R123.jpg"));
            File.WriteAllText(Path.Combine(root, "photo.jpg"), "x");
            Assert.False(RealCapacity.Empty(root));
            Assert.Throws<NotEmptyException>(() => RealCapacity.Run(root));
            Assert.False(Directory.Exists(Path.Combine(root, RealCapacity.Folder)));
        }
        finally { Directory.Delete(root, true); }
    }
}
