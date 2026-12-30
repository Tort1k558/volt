using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Windows.Inventory;

/// <param name="Claimed">Bytes of the drive as it presents itself.</param>
/// <param name="Good">Up to here everything came back as it was written.</param>
/// <param name="Marks">How many places were written and read.</param>
public sealed record CapacityResult(long Claimed, long Good, int Marks, int Failed, string Verdict);

/// <summary>There is something on the drive, and a forged one would destroy it.</summary>
public sealed class NotEmptyException : IOException;

/// <summary>The drive went away in the middle: pulled out, a loose contact, or the PC slept. That says nothing about its size.</summary>
public sealed class DriveLostException : IOException;

/// <summary>
/// "1 TB" sticks that hold 32 GB take every file without a word and lose most of them. Marks all over the free space show it in
/// minutes: the room between them is only reserved, by files that are never written. A forged drive puts what is written far
/// behind over what lies in front, therefore only an empty one is checked.
/// </summary>
public static partial class RealCapacity
{
    internal const int Mark = 1 << 20;
    private const int Sector = 4096;
    private const long LargestFile = (4L << 30) - (1 << 20), Reserve = 24L << 20;
    public const string Folder = "VoltCapacityTest";

    /// <summary>
    /// Always a power of two: forged drives mostly drop the upper bits of an address, and then a mark far behind falls exactly
    /// on one in front instead of somewhere between two of them, where nobody would notice.
    /// </summary>
    /// <param name="unit">The smallest piece of room a file can take there.</param>
    internal static long StepFor(long bytes, long unit = Mark)
    {
        long step = 16L << 20;
        while (bytes / step > 256 || step < unit * 2) step *= 2;
        return step;
    }

    /// <summary>Nothing on the drive but what Windows makes by itself. Files in the recycle bin still belong to somebody.</summary>
    public static bool Empty(string root)
    {
        foreach (var e in new DirectoryInfo(root).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
        {
            if (e.Name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) || IsOurs(e)) continue;
            if (!e.Name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase) || e is not DirectoryInfo bin) return false;
            if (bin.EnumerateFiles("*", new EnumerationOptions { AttributesToSkip = 0, RecurseSubdirectories = true }).Any(f => !f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))) return false;
        }
        return true;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^\d{5}\.tmp$")] private static partial System.Text.RegularExpressions.Regex MarkName();

    /// <summary>The folder of a check that was cut off, with nothing in it but marks.</summary>
    private static bool IsOurs(FileSystemInfo e) => e is DirectoryInfo d && d.Name.Equals(Folder, StringComparison.OrdinalIgnoreCase) && d.EnumerateFileSystemInfos().All(f => f is FileInfo && MarkName().IsMatch(f.Name));

    /// <summary>
    /// What a check has left on a drive that was pulled out in the middle. Windows deletes the marks when they are closed, and that it
    /// cannot do on a drive that is gone: they then fill it to the brim. 0 when there is nothing.
    /// </summary>
    public static long LeftBehind(string root)
    {
        try { return new DirectoryInfo(Path.Combine(root, Folder)) is { Exists: true } d && IsOurs(d) ? Math.Max(1, d.EnumerateFiles().Sum(f => f.Length)) : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Deletes them, and nothing else.</summary>
    public static void CleanUp(string root)
    {
        if (LeftBehind(root) > 0) Directory.Delete(Path.Combine(root, Folder), true);
    }

    /// <param name="root">"E:\".</param>
    /// <param name="between">Trials only: called when everything is written and nothing has been read.</param>
    public static CapacityResult Run(string root, Action<double>? progress = null, CancellationToken token = default, Action<IReadOnlyList<(long Place, SafeFileHandle File)>>? between = null)
    {
        string folder = Path.Combine(root, Folder);
        if (!Empty(root)) throw new NotEmptyException();
        CleanUp(root);
        Directory.CreateDirectory(folder);
        var open = new List<SafeFileHandle>();
        try
        {
            var drive = new DriveInfo(root);
            // exFAT may be formatted with clusters of up to 32 MB. A mark takes a whole one, and counted as 1 MB it pushed all others out
            // of their distance, so that a forged drive could pass.
            long unit = Math.Max(Mark, ClusterOf(root)), step = StepFor(drive.TotalSize, unit), last = 0, largest = LargestFile / unit * unit, reserve = Math.Max(Reserve, unit * 2);
            var marks = new List<(long Place, SafeFileHandle File)>();
            // Everything is deleted by closing it, also when Volt ends in the middle. Not one byte of the room between is written.
            SafeFileHandle Make(long length)
            {
                var file = File.OpenHandle(Path.Combine(folder, $"{open.Count:00000}.tmp"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose | FileOptions.WriteThrough | (FileOptions)0x20000000);
                open.Add(file);
                RandomAccess.SetLength(file, length);
                return file;
            }
            while (true)
            {
                token.ThrowIfCancellationRequested();
                bool more = drive.AvailableFreeSpace > step + reserve;
                // The last mark lies at the very end, wherever that is.
                long gap = more ? step - unit : drive.AvailableFreeSpace - reserve - unit;
                for (long left = gap; marks.Count > 0 && left > 0; left -= largest) Make(Math.Min(left, largest));
                if (marks.Count > 0 && !more && gap <= 0) break;
                var mark = Make(Mark);
                last = PlaceOf(mark, root) ?? (marks.Count == 0 ? 0 : last + step);
                marks.Add((last, mark));
                if (!more) break;
            }
            marks.Sort((a, b) => a.Place.CompareTo(b.Place));
            bool placed = PlaceOf(marks[0].File, root) is not null;
            return Check(marks.Select(m => m.Place).ToList(), drive.TotalSize,
                (i, data) => RandomAccess.Write(marks[i].File, data, 0),
                (i, data) => { if (RandomAccess.Read(marks[i].File, data, 0) < data.Length) throw new IOException("The end came too early."); },
                progress, token, between is null ? null : () => between(marks), () => Mounted(marks[0].File) && (!placed || PlaceOf(marks[0].File, root) is not null));
        }
        finally
        {
            foreach (var f in open) f.Dispose();
            try { Directory.Delete(folder); } catch (IOException) { /* a forged drive may have lost its own folder */ } catch (UnauthorizedAccessException) { }
        }
    }

    public delegate void Transfer(int mark, Span<byte> data);

    /// <summary>
    /// Writes from the end to the beginning, so that on a forged drive the marks in front are the ones that survive, and reads all of
    /// them only then. How far everything is right is how large the drive really is.
    /// </summary>
    internal static unsafe CapacityResult Check(IReadOnlyList<long> places, long claimed, Transfer write, Transfer read, Action<double>? progress, CancellationToken token, Action? between = null, Func<bool>? there = null)
    {
        // An honest stick that is pulled out fails everywhere from that moment on, and looked exactly like a forged one.
        void StillThere() { if (there?.Invoke() == false) throw new DriveLostException(); }
        void* memory = NativeMemory.AlignedAlloc(Mark * 2, Sector); // unbuffered reading and writing wants it that way
        try
        {
            Span<byte> expected = new(memory, Mark), data = new((byte*)memory + Mark, Mark);
            ulong run = (ulong)Random.Shared.NextInt64();
            var good = new bool[places.Count];
            for (int i = places.Count - 1; i >= 0; i--)
            {
                token.ThrowIfCancellationRequested();
                Fill(expected, run, i);
                try { write(i, expected); good[i] = true; } catch (IOException) { StillThere(); /* it says so itself */ }
                progress?.Invoke((places.Count - i) * 0.5 / places.Count);
            }
            between?.Invoke();
            for (int i = 0; i < places.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (good[i])
                {
                    Fill(expected, run, i);
                    data.Clear();
                    try { read(i, data); good[i] = data.SequenceEqual(expected); } catch (IOException) { StillThere(); good[i] = false; }
                }
                progress?.Invoke(0.5 + (i + 1) * 0.5 / places.Count);
            }
            var result = Judge(places, good, claimed);
            if (result.Verdict != "forged") return result;
            // A worn drive that stops answering in the middle also loses everything from one place on. A forged one still has its beginning.
            Fill(expected, run, 0);
            data.Clear();
            bool answers;
            try { read(0, data); answers = data.SequenceEqual(expected); } catch (IOException) { StillThere(); answers = false; }
            return answers ? result : result with { Verdict = "broken" };
        }
        finally { NativeMemory.AlignedFree(memory); }
    }

    /// <summary>"ok", "forged": from some place on nearly nothing comes back, or "broken": some places fail in the middle of good ones.</summary>
    internal static CapacityResult Judge(IReadOnlyList<long> places, IReadOnlyList<bool> good, long claimed)
    {
        int failed = good.Count(g => !g), first = 0;
        if (failed == 0) return new(claimed, claimed, good.Count, 0, "ok");
        while (good[first]) first++;
        int behind = good.Count - first;
        return new(claimed, first == 0 ? 0 : places[first - 1] + Mark, good.Count, failed, first > 0 && behind >= 3 && failed >= behind * 0.9 ? "forged" : "broken");
    }

    /// <summary>Different for every run, every mark and every sector.</summary>
    private static void Fill(Span<byte> data, ulong run, int mark)
    {
        var words = MemoryMarshal.Cast<byte, ulong>(data);
        ulong x = run ^ ((ulong)(mark + 1) * 0x9E3779B97F4A7C15);
        for (int i = 0; i < words.Length; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; words[i] = x; }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);
    /// <summary>Whether the file still belongs to a drive that is there. One that was connected again has lost all its open files.</summary>
    private static bool Mounted(SafeFileHandle file) => DeviceIoControl(file, 0x00090028, [], 0, [], 0, out _, IntPtr.Zero) || Marshal.GetLastWin32Error() is 1 or 50 or 87; // a file system that does not know the question

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceW(string root, out uint sectors, out uint bytes, out uint free, out uint total);

    private static long ClusterOf(string root) => GetDiskFreeSpaceW(root, out uint sectors, out uint bytes, out _, out _) ? (long)sectors * bytes : 0;

    /// <summary>Where a file begins on the volume; needs no administrator rights.</summary>
    private static long? PlaceOf(SafeFileHandle file, string root)
    {
        var output = new byte[64];
        // More pieces than fit are no error here: only the first one counts.
        bool ok = DeviceIoControl(file, 0x00090073, new byte[8], 8, output, output.Length, out int size, IntPtr.Zero) || Marshal.GetLastWin32Error() == 234;
        if (!ok || size < 32 || BinaryPrimitives.ReadInt32LittleEndian(output) < 1 || !GetDiskFreeSpaceW(root, out uint sectors, out uint bytes, out _, out _)) return null;
        long cluster = BinaryPrimitives.ReadInt64LittleEndian(output.AsSpan(24));
        return cluster < 0 ? null : cluster * sectors * bytes;
    }
}
