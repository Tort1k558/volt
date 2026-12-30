using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Volt.Bench;

/// <summary>One line of the test: block size, order and how many requests are under way at the same time.</summary>
public sealed record DiskPattern(string Id, int Block, bool Random, int Queue, int Threads)
{
    /// <summary>The four lines of CrystalDiskMark's default profile.</summary>
    public static readonly DiskPattern[] Standard =
    [
        new("SEQ1M Q8T1", 1 << 20, false, 8, 1), new("SEQ1M Q1T1", 1 << 20, false, 1, 1),
        new("RND4K Q32T1", 4096, true, 32, 1), new("RND4K Q1T1", 4096, true, 1, 1),
    ];
}

/// <param name="MBps">Decimal megabytes per second, like CrystalDiskMark.</param>
/// <param name="LatencyUs">Mean time of one request in microseconds.</param>
/// <param name="P99Us">99 of 100 requests were at least this fast.</param>
/// <param name="Uneven">The slowest run reached less than half of the best one.</param>
/// <param name="OthersMBps">What other programs read and wrote on the drive meanwhile.</param>
/// <param name="Disturbed">Others had a noticeable share of the drive even in the best run.</param>
public sealed record DiskSpeedValue(double MBps, double Iops, double LatencyUs, double P99Us, bool Uneven = false, double OthersMBps = 0, bool Disturbed = false);

public sealed record DiskSpeedLine(DiskPattern Pattern, DiskSpeedValue? Read, DiskSpeedValue? Write);

public sealed record DiskSpeedOptions
{
    public long FileBytes { get; init; } = 1L << 30;
    public int Runs { get; init; } = 3;
    public TimeSpan RunTime { get; init; } = TimeSpan.FromSeconds(3);
    public bool Write { get; init; } = true;
    /// <summary>Free space that must remain next to the test file.</summary>
    public const long Reserve = 2L << 30;
    /// <summary>A run also ends after this many passes over the file: fast SSDs would otherwise be worn for nothing.</summary>
    public const int MaxWritePasses = 2;
}

/// <param name="Done">Finished parts of the whole test, 0..1.</param>
public sealed record DiskSpeedProgress(DiskPattern? Pattern, bool Write, double Done, IReadOnlyList<DiskSpeedLine> Lines);

/// <param name="WrittenBytes">Everything the test wrote, including the test file itself.</param>
public sealed record DiskSpeedResult(IReadOnlyList<DiskSpeedLine> Lines, long FileBytes, long WrittenBytes);

/// <summary>
/// Drive speed with overlapped, unbuffered, write-through requests on a temporary file of random data — the way DiskSpd,
/// and with it CrystalDiskMark, measures. The best of several runs counts: everything that disturbs a run can only make
/// it slower. The file is removed by Windows even when Volt is killed.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public static unsafe partial class DiskSpeed
{
    /// <summary>Volt's own folder on every drive but the one with the temporary files.</summary>
    public const string Folder = "VoltDiskTest";
    private const uint NoBuffering = 0x20000000, WriteThrough = 0x80000000, Overlapped = 0x40000000, DeleteOnClose = 0x04000000;

    public static DiskSpeedResult Run(string directory, DiskSpeedOptions options, IReadOnlyList<DiskPattern>? patterns = null, Action<DiskSpeedProgress>? report = null, CancellationToken token = default)
    {
        patterns ??= DiskPattern.Standard;
        long size = options.FileBytes / (1 << 20) * (1 << 20), written = 0;
        CleanUp(directory);
        Directory.CreateDirectory(directory);
        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(directory))!).AvailableFreeSpace < size + DiskSpeedOptions.Reserve) throw new IOException("Not enough free space for the test file.");

        string path = Path.Combine(directory, $"volt-diskspeed-{Guid.NewGuid():N}.tmp");
        // This handle keeps the file alive; every measurement opens its own.
        using var owner = Open(path, create: true);
        var lines = patterns.Select(p => new DiskSpeedLine(p, null, null)).ToList();
        int parts = patterns.Count * (options.Write ? 2 : 1) * options.Runs + 2, done = 0; // the file counts as two parts
        void Report(DiskPattern? p, bool write) => report?.Invoke(new(p, write, Math.Min(1, done / (double)parts), lines.ToList()));

        using var counters = DriveCounters.For(directory);
        Report(null, true);
        Fill(path, size, token);
        written += size;
        done += 2;

        foreach (bool write in options.Write ? new[] { false, true } : [false])
            for (int i = 0; i < patterns.Count; i++)
            {
                DiskSpeedValue? best = null;
                double slowest = double.PositiveInfinity;
                for (int run = 0; run < options.Runs; run++)
                {
                    token.ThrowIfCancellationRequested();
                    Report(patterns[i], write);
                    var before = counters?.Read();
                    long began = Stopwatch.GetTimestamp();
                    var (value, bytes) = Measure(path, size, patterns[i], write, options.RunTime, token);
                    if (before is { } b && counters!.Read() is { } a)
                        value = WithOthers(value, patterns[i], bytes, a.Bytes - b.Bytes, unchecked(a.Requests - b.Requests), Stopwatch.GetElapsedTime(began).TotalSeconds);
                    if (write) written += bytes;
                    if (best is null || value.MBps > best.MBps) best = value;
                    slowest = Math.Min(slowest, value.MBps);
                    done++;
                }
                if (slowest < best!.MBps * 0.5) best = best with { Uneven = true };
                lines[i] = write ? lines[i] with { Write = best } : lines[i] with { Read = best };
                Report(patterns[i], write);
            }
        return new(lines, size, written);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\Avolt-diskspeed-[0-9a-f]{32}\.tmp\z")] private static partial System.Text.RegularExpressions.Regex TestName();

    /// <summary>
    /// Test files stay behind when their drive is pulled out or the PC loses its power: Windows deletes them when they are closed, and
    /// that it cannot do then. A running test, also of another Volt, keeps its file open; so nothing that is in use is named here.
    /// </summary>
    private static List<FileInfo> Leftovers(string directory)
    {
        var folder = new DirectoryInfo(directory);
        // A link would lead to a place that is not ours. That of the temporary files belongs to Windows and may be one.
        if (!folder.Exists || folder.Name.Equals(Folder, StringComparison.OrdinalIgnoreCase) && folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) return [];
        return [.. folder.EnumerateFiles("volt-diskspeed-*.tmp").Where(f => TestName().IsMatch(f.Name) && !f.Attributes.HasFlag(FileAttributes.ReparsePoint) && Free(f.FullName))];
    }

    /// <summary>Two looks at the same moment would take each other for a running test.</summary>
    private static readonly Lock Looking = new();

    private static bool Free(string file)
    {
        // An antivirus program may hold it for a moment, above all when the drive has just been connected.
        for (int attempt = 0; ; attempt++)
            try { using (File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.None)) return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { if (attempt == 3) return false; Thread.Sleep(50); }
    }

    /// <summary>Bytes that test files of earlier times take; 0 when there are none.</summary>
    public static long LeftBehind(string directory)
    {
        lock (Looking)
        try { return Leftovers(directory).Sum(f => Math.Max(1, f.Length)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Deletes them and nothing else; the folder too when it is Volt's own and empty then.</summary>
    public static void CleanUp(string directory)
    {
        lock (Looking)
        try
        {
            foreach (var f in Leftovers(directory))
                // Opened for nobody else and deleted by closing: a test that began in this moment would have it open.
                try { File.OpenHandle(f.FullName, FileMode.Open, FileAccess.Read, FileShare.None, FileOptions.DeleteOnClose).Dispose(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* next time */ }
            if (Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)).Equals(Folder, StringComparison.OrdinalIgnoreCase) && Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* next time */ }
    }

    /// <summary>
    /// Everything on the drive minus the test itself. A tenth is the limit: below it the best run is hardly affected. Small
    /// requests are compared by number, because a few megabytes of them can keep a drive as busy as the test does. The number of
    /// large ones says nothing, since Windows splits them.
    /// </summary>
    internal static DiskSpeedValue WithOthers(DiskSpeedValue value, DiskPattern pattern, long own, long allBytes, long allRequests, double seconds)
    {
        long others = Math.Max(0, allBytes - own), requests = pattern.Block <= 4096 ? Math.Max(0, allRequests - own / pattern.Block) : 0;
        return value with { OthersMBps = others / 1e6 / Math.Max(0.001, seconds), Disturbed = others > allBytes * 0.1 && others > 1 << 20 || requests > allRequests * 0.1 && requests > 100 };
    }

    /// <summary>
    /// Compares with what drives of the same kind usually reach. The limits are deliberately low: only a drive that is
    /// clearly slower than its kind is called slow. Drives of unknown kind (USB, RAID) are not judged.
    /// </summary>
    /// <returns>ok, slow, slowSmall, uneven, busy or unknown.</returns>
    public static string Judge(string bus, string media, DiskSpeedResult result)
    {
        string verdict = JudgeDrive(bus, media, result);
        // A bad result proves nothing about the drive when others were using it; a good one is good all the same.
        return verdict is "slow" or "slowSmall" or "uneven" && result.Lines.Any(l => l.Read?.Disturbed == true) ? "busy" : verdict;
    }

    private static string JudgeDrive(string bus, string media, DiskSpeedResult result)
    {
        if (result.Lines.Any(l => l.Read?.Uneven == true)) return "uneven";
        double large = result.Lines.Where(l => !l.Pattern.Random).Max(l => l.Read?.MBps ?? 0), small = result.Lines.Where(l => l.Pattern.Random).Max(l => l.Read?.MBps ?? 0);
        double expected = (bus, media) switch { ("SATA" or "ATA", "HDD") => 50, ("SATA" or "ATA", "SSD") => 350, ("NVMe", _) => 1000, _ => 0 };
        if (expected == 0) return "unknown";
        if (large < expected) return "slow";
        return media != "HDD" && small < 30 ? "slowSmall" : "ok";
    }

    private static SafeFileHandle Open(string path, bool create = false)
    {
        var handle = CreateFile(path, 0xC0000000 | (create ? 0x00010000u : 0), 7, IntPtr.Zero, create ? 1u : 3u, NoBuffering | WriteThrough | Overlapped | (create ? DeleteOnClose : 0), IntPtr.Zero);
        if (handle.IsInvalid) { int error = Marshal.GetLastWin32Error(); handle.Dispose(); throw new IOException($"The test file could not be opened (error {error})."); }
        return handle;
    }

    /// <summary>
    /// Random data: some controllers compress, and zeros would then look faster than anything real. The whole space is
    /// reserved first: a file that grows piece by piece was read thirty times slower on one tested SSD, which says
    /// something about the file and nothing about the drive.
    /// </summary>
    private static void Fill(string path, long size, CancellationToken token)
    {
        const int piece = 1 << 20;
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, (FileOptions)NoBuffering);
        RandomAccess.SetLength(handle, size);
        using var buffer = new NativeBuffer(piece);
        var random = new Random(7);
        for (long at = 0; at < size;)
        {
            token.ThrowIfCancellationRequested();
            int n = (int)Math.Min(piece, size - at);
            random.NextBytes(buffer.AsSpan(0, n));
            RandomAccess.Write(handle, buffer.AsSpan(0, n), at);
            at += n;
        }
        RandomAccess.FlushToDisk(handle);
    }

    private static (DiskSpeedValue Value, long Bytes) Measure(string path, long size, DiskPattern pattern, bool write, TimeSpan time, CancellationToken token)
    {
        if (pattern.Threads == 1) return Combine([Worker(path, size, pattern, write, time, 0, token)]);
        var tasks = Enumerable.Range(0, pattern.Threads).Select(t => Task.Factory.StartNew(() => Worker(path, size, pattern, write, time, t, token), token, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        try { return Combine(Task.WhenAll(tasks).GetAwaiter().GetResult()); }
        catch (AggregateException ex) when (ex.InnerException is not null) { throw ex.InnerException; }
    }

    private readonly record struct Part(long Bytes, double Seconds, List<long> Ticks);

    private static (DiskSpeedValue, long) Combine(Part[] parts)
    {
        long bytes = parts.Sum(p => p.Bytes);
        double perSecond = parts.Sum(p => p.Bytes / p.Seconds), requests = parts.Sum(p => p.Ticks.Count / p.Seconds);
        var ticks = parts.SelectMany(p => p.Ticks).ToArray();
        Array.Sort(ticks);
        double us = 1e6 / Stopwatch.Frequency;
        return (new(perSecond / 1e6, requests, ticks.Average() * us, ticks[Math.Min(ticks.Length - 1, (int)Math.Ceiling(ticks.Length * 0.99) - 1)] * us), bytes);
    }

    /// <summary>Keeps a fixed number of requests under way: as soon as one is finished, the next one starts.</summary>
    private static Part Worker(string path, long size, DiskPattern pattern, bool write, TimeSpan time, int index, CancellationToken token)
    {
        int queue = pattern.Queue, block = pattern.Block;
        using var handle = Open(path);
        IntPtr port = CreateIoCompletionPort(handle, IntPtr.Zero, 0, 1);
        if (port == IntPtr.Zero) throw new IOException($"No completion port (error {Marshal.GetLastWin32Error()}).");
        using var buffer = new NativeBuffer((long)block * queue);
        var random = new Random(100 + index);
        if (write) for (int q = 0; q < queue; q++) random.NextBytes(buffer.AsSpan((long)q * block, block));
        var slots = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)queue, (nuint)sizeof(NativeOverlapped));
        var started = new long[queue];
        var ticks = new List<long>(1 << 16);
        long blocks = size / block, next = blocks / pattern.Threads * index, bytes = 0;
        long limit = write ? size * DiskSpeedOptions.MaxWritePasses / pattern.Threads : long.MaxValue;
        int active = 0;
        try
        {
            void Issue(int q)
            {
                long offset = (pattern.Random ? random.NextInt64(blocks) : next++ % blocks) * block;
                slots[q] = new NativeOverlapped { OffsetLow = (int)(uint)offset, OffsetHigh = (int)(offset >> 32) };
                started[q] = Stopwatch.GetTimestamp();
                byte* data = buffer.Pointer + (long)q * block;
                bool ok = write ? WriteFile(handle, data, (uint)block, null, slots + q) : ReadFile(handle, data, (uint)block, null, slots + q);
                int error = ok ? 0 : Marshal.GetLastWin32Error();
                if (!ok && error != 997) throw new IOException($"The drive refused a request (error {error}).");
                active++; // finished at once or not: the completion arrives at the port in both cases
            }

            long begin = Stopwatch.GetTimestamp(), end = begin + (long)(time.TotalSeconds * Stopwatch.Frequency), now = begin;
            for (int q = 0; q < queue; q++) Issue(q);
            while (active > 0)
            {
                if (!GetQueuedCompletionStatus(port, out uint got, out _, out NativeOverlapped* slot, 30_000))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (slot is null) throw new IOException("The drive has not answered for 30 seconds.");
                    active--;
                    throw new IOException($"A request failed (error {error}).");
                }
                active--;
                if (got != block) throw new IOException("A request was cut short.");
                int q = (int)(slot - slots);
                now = Stopwatch.GetTimestamp();
                ticks.Add(now - started[q]);
                bytes += got;
                if (now < end && bytes < limit && !token.IsCancellationRequested) Issue(q);
            }
            token.ThrowIfCancellationRequested();
            return new(bytes, (now - begin) / (double)Stopwatch.Frequency, ticks);
        }
        finally
        {
            // The drive may still write into the buffers: they must not be freed before every request has ended.
            if (active > 0)
            {
                CancelIoEx(handle, null);
                while (active > 0)
                {
                    bool ok = GetQueuedCompletionStatus(port, out _, out _, out NativeOverlapped* slot, 10_000);
                    if (!ok && slot is null) break;
                    active--;
                }
            }
            CloseHandle(port);
            if (active == 0) NativeMemory.Free(slots);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateIoCompletionPort(SafeFileHandle file, IntPtr existing, nuint key, uint threads);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetQueuedCompletionStatus(IntPtr port, out uint bytes, out nuint key, out NativeOverlapped* slot, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadFile(SafeFileHandle file, byte* buffer, uint count, uint* done, NativeOverlapped* slot);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteFile(SafeFileHandle file, byte* buffer, uint count, uint* done, NativeOverlapped* slot);
    [DllImport("kernel32.dll")] private static extern bool CancelIoEx(SafeFileHandle file, NativeOverlapped* slot);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
