using Volt.Windows.Recovery;

namespace Volt.Tests;

public class DriveImageTests
{
    private const int Mb = 1 << 20;

    /// <summary>A pretended failing drive with random content, damaged places and a moment at which it disappears.</summary>
    private sealed class Failing : ICopySource
    {
        private readonly byte[] _data;
        private readonly (long From, long To)[] _bad;
        private readonly GentleReader _reader;
        public int GoneAfter = int.MaxValue, Reads, SaidAfter;
        public readonly Dictionary<long, int> Dying = [];
        public Failing(byte[] data, params (long, long)[] bad)
        {
            (_data, _bad) = (data, bad);
            _reader = new(Raw, () => Reads <= (long)GoneAfter + SaidAfter);
        }
        private void Raw(long offset, Span<byte> buffer)
        {
            long end = offset + buffer.Length;
            if (++Reads > GoneAfter) throw new IOException("gone");
            if (_bad.Any(b => offset < b.To && end > b.From)) { if (buffer.Length <= 4096) Dying[offset] = Dying.GetValueOrDefault(offset) + 1; throw new IOException("bad"); }
            _data.AsSpan((int)offset, buffer.Length).CopyTo(buffer);
        }
        public long Length => _data.Length;
        public long BadBytes => _reader.Zeros;
        public void Read(long offset, Span<byte> buffer) => _reader.Read(offset, buffer);
        public bool Closely { get => _reader.Closely; set => _reader.Closely = value; }
        public IReadOnlyList<(long From, long To)> Dead => _reader.Dead;
        public IReadOnlyList<(long From, long To)> Skipped => _reader.Skipped;
        public void Assume(IEnumerable<(long From, long To)> dead) => _reader.Assume(dead);
        public IReadOnlyList<(long From, long To)> TakeBack() => _reader.TakeBack();
        public void MakeSure() => _reader.MakeSure();
        public void Dispose() { }
    }

    private static byte[] Data(int megabytes) { var d = new byte[megabytes * Mb]; new Random(5).NextBytes(d); d.AsSpan(20 * Mb, 6 * Mb).Clear(); return d; }

    private static void Same(byte[] data, string image, params (long From, long To)[] lost)
    {
        var copy = File.ReadAllBytes(image);
        Assert.Equal(data.Length, copy.Length);
        var expected = data.ToArray();
        foreach (var (from, to) in lost) expected.AsSpan((int)from, (int)(to - from)).Clear();
        Assert.True(expected.AsSpan().SequenceEqual(copy));
    }

    [Fact]
    public void A_sound_drive_is_copied_byte_for_byte()
    {
        using var dir = new TempDir();
        var data = Data(33);
        var r = DriveImage.Copy(new Failing(data), Path.Combine(dir.Path, "a.img"), null, default);
        Assert.Equal((0L, null, 1d), (r.Missing, r.Stopped, r.Done));
        Same(data, r.Path);
        // Another copy never writes over a finished one.
        Assert.EndsWith("a (2).img", DriveImage.Copy(new Failing(data), Path.Combine(dir.Path, "a.img"), null, default).Path);
    }

    /// <summary>
    /// The copy was deleted or moved away and the small note beside it stayed. The next copy of the dying drive was a file of zeros, and Volt
    /// called it complete.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_note_without_its_copy_is_not_believed(bool cut)
    {
        using var dir = new TempDir();
        var data = Data(33);
        string path = Path.Combine(dir.Path, "a.img");
        using var stop = new CancellationTokenSource();
        DriveImage.Copy(new Failing(data), path, p => { if (cut && p.Done > 0.4) stop.Cancel(); }, stop.Token);
        Assert.True(File.Exists(path + DriveImage.MapSuffix));
        File.Delete(path);
        var r = DriveImage.Copy(new Failing(data), path, null, default);
        Assert.Null(r.Stopped);
        Same(data, r.Path);
    }

    [Fact]
    public void A_copy_that_has_lost_its_end_is_not_continued()
    {
        using var dir = new TempDir();
        var data = Data(33);
        string path = Path.Combine(dir.Path, "a.img");
        using var stop = new CancellationTokenSource();
        DriveImage.Copy(new Failing(data), path, p => { if (p.Done > 0.4) stop.Cancel(); }, stop.Token);
        using (var f = new FileStream(path, FileMode.Open)) f.SetLength(5 * Mb);
        Same(data, DriveImage.Copy(new Failing(data), path, null, default).Path);
    }

    [Fact]
    public void Only_the_damaged_sectors_are_missing_and_the_copy_knows_them()
    {
        using var dir = new TempDir();
        var data = Data(40);
        (long, long)[] lost = [(9 * Mb + 4096, 9 * Mb + 8192), (12 * Mb, 15 * Mb)];
        var drive = new Failing(data, (9 * Mb + 5000, 9 * Mb + 5100), (12 * Mb, 15 * Mb));
        var r = DriveImage.Copy(drive, Path.Combine(dir.Path, "a.img"), null, default);
        Assert.Equal((3 * Mb + 4096L, null), (r.Missing, r.Stopped));
        Same(data, r.Path, lost);
        Assert.All(drive.Dying.Values, n => Assert.Equal(1, n));
        // A search in the copy must not take the zeros for content.
        using var image = new ImageSource(r.Path);
        var buffer = new byte[8192];
        image.Read(Mb, buffer);
        Assert.Equal(0, image.BadBytes);
        image.Read(9 * Mb, buffer);
        Assert.Equal(4096, image.BadBytes);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(25)]
    [InlineData(60)]
    public void A_drive_that_disappears_can_go_on_later_until_everything_is_there(int reads)
    {
        using var dir = new TempDir();
        string path = Path.Combine(dir.Path, "a.img");
        var data = Data(40);
        (long, long)[] bad = [(6 * Mb, 6 * Mb + 4096), (12 * Mb, 15 * Mb)];
        var tried = new Dictionary<long, int>();
        ImageResult r;
        int times = 0;
        do
        {
            // It lives a little longer each time, as after a rest.
            var drive = new Failing(data, bad) { GoneAfter = reads * ++times };
            r = DriveImage.Copy(drive, path, null, default);
            Assert.Equal(path, r.Path);
            Assert.True(r.Stopped is null or "source");
            foreach (var (at, n) in drive.Dying) tried[at] = tried.GetValueOrDefault(at) + n;
        }
        while (r.Stopped is not null && times < 200);
        Assert.Null(r.Stopped);
        Assert.True(times > 1 || reads == 60);
        Same(data, path, bad);
        Assert.Equal(3 * Mb + 4096, r.Missing);
    }

    /// <summary>
    /// Seen with a real volume on a server: Windows went on saying that the drive was there, 47 MB were noted as dead, and the
    /// next attempt with the sound drive never looked at them.
    /// </summary>
    [Theory]
    [InlineData(1, 100_000)]
    [InlineData(5, 100_000)]
    [InlineData(5, 40)]
    [InlineData(9, 300)]
    [InlineData(9, 3)]
    public void What_fails_while_the_drive_disappears_is_no_damage(int reads, int saidAfter)
    {
        using var dir = new TempDir();
        string path = Path.Combine(dir.Path, "a.img");
        var data = Data(40);
        (long, long)[] bad = [(2 * Mb, 2 * Mb + 4096)];
        var r = DriveImage.Copy(new Failing(data, bad) { GoneAfter = reads, SaidAfter = saidAfter }, path, null, default);
        Assert.Equal("source", r.Stopped);
        Assert.InRange(r.Done, 0, 0.95);
        r = DriveImage.Copy(new Failing(data, bad), path, null, default);
        Assert.Equal((path, null, 4096L), (r.Path, r.Stopped, r.Missing));
        Same(data, path, bad);
    }

    [Fact]
    public void Stopping_keeps_what_is_there_and_the_rest_counts_as_missing()
    {
        using var dir = new TempDir();
        var data = Data(40);
        using var stop = new CancellationTokenSource();
        var r = DriveImage.Copy(new Failing(data), Path.Combine(dir.Path, "a.img"), p => { if (p.Done > 0.4) stop.Cancel(); }, stop.Token);
        Assert.Equal("user", r.Stopped);
        Assert.InRange(r.Done, 0.4, 0.6);
        using var image = new ImageSource(r.Path);
        var buffer = new byte[Mb];
        image.Read(39 * Mb, buffer);
        Assert.Equal(Mb, image.BadBytes);
        // Another drive of the same size is not mixed into this copy.
        var other = Data(40);
        other[5] ^= 1;
        Assert.EndsWith("(2).img", DriveImage.Copy(new Failing(other), Path.Combine(dir.Path, "a.img"), null, default).Path);
    }

    /// <summary>Windows writes to a drive that comes back; that must not make hours of copying begin anew.</summary>
    [Theory]
    [InlineData("EXFAT   ", 106)]
    [InlineData("MSDOS5.0", 65)]
    [InlineData("NTFS    ", -1)]
    public void A_drive_is_recognised_although_windows_has_written_to_it(string system, int changing)
    {
        var first = new byte[64 << 10];
        new Random(2).NextBytes(first.AsSpan(4096));
        System.Text.Encoding.ASCII.GetBytes(system).CopyTo(first, 3);
        (first[11], first[12], first[13], first[14], first[16], first[36], first[45], first[72 + 2], first[108], first[109], first[510], first[511]) = (0, 2, 8, 32, 2, 1, 1, 1, 9, 3, 0x55, 0xAA);
        first[34] = 1; // sectors of FAT32
        string before = DriveImage.Marks(first).Mark;
        first[9000]++;
        if (changing >= 0) first[changing]++;
        Assert.Equal(before, DriveImage.Marks(first).Mark);
        first[system.StartsWith('M') ? 67 : system.StartsWith('E') ? 100 : 72 + 2]++; // the number given by formatting
        Assert.NotEqual(before, DriveImage.Marks(first).Mark);
        // A copy an older version has begun goes on as well, and a drive nobody can tell is recognised by its whole beginning.
        var unknown = new byte[64 << 10];
        Assert.Equal(DriveImage.Marks(unknown).Mark, DriveImage.Marks(unknown).Earlier);
        unknown[9000]++;
        Assert.NotEqual(DriveImage.Marks(new byte[64 << 10]).Mark, DriveImage.Marks(unknown).Mark);
    }
}
