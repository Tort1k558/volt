using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>Saving found files while something goes wrong. The drives are pretended.</summary>
public class RestoreTests
{
    private sealed class Drive(byte[] data) : IBlockSource
    {
        public long Length => data.Length;
        public long BadBytes { get; private set; }
        /// <summary>From here on nothing can be read: damaged sectors, or the drive has been pulled out.</summary>
        public long BadFrom = long.MaxValue, GoneFrom = long.MaxValue;
        public void Read(long offset, Span<byte> buffer)
        {
            if (offset + buffer.Length > GoneFrom) throw new DriveGoneException();
            buffer.Clear();
            if (offset + buffer.Length > BadFrom) { BadBytes += buffer.Length; return; }
            data.AsSpan((int)offset, Math.Min(buffer.Length, data.Length - (int)offset)).CopyTo(buffer);
        }
        public void Dispose() { }
    }

    private const int Size = 3000;
    private static byte[] Data() { var d = new byte[10 * Size]; new Random(4).NextBytes(d); return d; }
    private static LostFile File_(Drive drive, int i) => new() { Name = $"file{i}.dat", Size = Size, Source = LostSource.FileTable, State = LostState.Whole, Blocks = drive, Extents = [new(i * Size, Size)] };

    private static (RestoreResult Result, string Target) Save(TempDir dir, Drive drive, Action<FileRecovery>? prepare = null, CancellationToken token = default, IEnumerable<int>? which = null)
    {
        string image = Path.Combine(dir.Path, "image"), target = Path.Combine(dir.Path, "out");
        System.IO.File.WriteAllBytes(image, [0]);
        using var recovery = new FileRecovery(image);
        prepare?.Invoke(recovery);
        return (recovery.Restore((which ?? Enumerable.Range(0, 5)).Select(i => File_(drive, i)).ToList(), target, true, null, token), target);
    }

    [Fact]
    public void A_file_with_unreadable_places_is_never_called_whole()
    {
        using var dir = new TempDir();
        var (r, _) = Save(dir, new Drive(Data()) { BadFrom = 3 * Size });
        Assert.Equal((5, 0, 2), (r.Written, r.Complete, r.Broken)); // the other three are random bytes: nobody can say that they are whole
    }

    [Fact]
    public void When_the_searched_drive_is_pulled_out_saving_ends_and_no_zeros_are_written()
    {
        using var dir = new TempDir();
        var (r, target) = Save(dir, new Drive(Data()) { GoneFrom = 2 * Size });
        Assert.Equal(("source", 2, 0), (r.Stopped, r.Written, r.Failed));
        Assert.Equal(["file0.dat", "file1.dat"], Directory.GetFiles(target).Select(Path.GetFileName).Order());
    }

    /// <summary>Takes so many bytes, then fails like a full drive or a FAT32 file that has become too large.</summary>
    private sealed class Limited(string path, int room, int error) : FileStream(path, FileMode.CreateNew, FileAccess.Write)
    {
        private int _left = room;
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count > _left) { base.Write(buffer, offset, _left); throw new IOException("no", unchecked((int)0x80070000) | error); }
            _left -= count;
            base.Write(buffer, offset, count);
        }
    }

    [Fact]
    public void A_full_drive_ends_the_saving_without_a_stump_and_the_rest_can_follow()
    {
        using var dir = new TempDir();
        var data = Data();
        var (r, target) = Save(dir, new Drive(data), x => x.Create = p => new Limited(p, Path.GetFileName(p) == "file2.dat" ? 1000 : Size, 112));
        Assert.Equal(("full", 2, 0), (r.Stopped, r.Written, r.Failed));
        Assert.Equal(["file0.dat", "file1.dat"], Directory.GetFiles(target).Select(Path.GetFileName).Order());
        Assert.Equal(["file0.dat", "file1.dat"], r.Saved.Select(f => f.Name));
        // Later only the missing ones: nothing exists twice.
        Save(dir, new Drive(data), which: [2, 3, 4]);
        Assert.Equal(Enumerable.Range(0, 5).Select(i => $"file{i}.dat"), Directory.GetFiles(target).Select(Path.GetFileName).Order());
        for (int i = 0; i < 5; i++) Assert.Equal(data[(i * Size)..((i + 1) * Size)], System.IO.File.ReadAllBytes(Path.Combine(target, $"file{i}.dat")));
    }

    [Fact]
    public void One_file_too_large_for_fat32_does_not_end_the_others()
    {
        using var dir = new TempDir();
        var (r, target) = Save(dir, new Drive(Data()), x => x.Create = p => new Limited(p, Path.GetFileName(p) == "file2.dat" ? 1000 : Size, 223));
        Assert.Equal((null, 4, 1, 1), (r.Stopped, r.Written, r.Failed, r.TooLarge));
        Assert.False(System.IO.File.Exists(Path.Combine(target, "file2.dat")));
    }

    [Fact]
    public void Stopping_tells_what_has_been_saved()
    {
        using var dir = new TempDir();
        using var stop = new CancellationTokenSource();
        var (r, target) = Save(dir, new Drive(Data()), x => x.Create = p => { if (Path.GetFileName(p) == "file3.dat") stop.Cancel(); return new FileStream(p, FileMode.CreateNew, FileAccess.Write); }, stop.Token);
        Assert.Equal(("user", 3), (r.Stopped, r.Written));
        Assert.Equal(3, Directory.GetFiles(target).Length);
    }
}
