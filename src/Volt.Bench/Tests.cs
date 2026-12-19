using System.Diagnostics;
using Microsoft.Win32.SafeHandles;

namespace Volt.Bench;

public sealed class CpuIntegerTest(bool multi) : BenchTest
{
    public override string Id => multi ? "cpu.int.mt" : "cpu.int.1t";
    public override BenchCategory Category => BenchCategory.Cpu;
    /// <summary>Millions of loop iterations per second; one iteration is about 20 integer operations.</summary>
    public override string Unit => "M iter/s";
    public override bool MultiThreaded => multi;

    public override double Measure(BenchContext context) =>
        BenchRunner.Rate(multi ? context.Threads : 1, context.RunSeconds, t =>
        {
            Consume((long)Kernels.Integer((ulong)(t + 1) * 7919, Kernels.IntChunk));
            return Kernels.IntChunk;
        }, context.Cancellation) / 1e6;
}

public sealed class CpuFloatTest(bool multi) : BenchTest
{
    public override string Id => multi ? "cpu.fp.mt" : "cpu.fp.1t";
    public override BenchCategory Category => BenchCategory.Cpu;
    /// <summary>Millions of Mandelbrot iterations per second, scalar double precision (about 7 FLOP each).</summary>
    public override string Unit => "M iter/s";
    public override bool MultiThreaded => multi;

    public override double Measure(BenchContext context)
    {
        var tiles = new int[Math.Max(1, context.Threads)];
        return BenchRunner.Rate(multi ? context.Threads : 1, context.RunSeconds, t =>
        {
            var (checksum, iterations) = Kernels.Mandelbrot(tiles[t]++);
            Consume((long)checksum);
            return iterations;
        }, context.Cancellation) / 1e6;
    }
}

public sealed class CpuSimdTest : BenchTest
{
    private const int Passes = 64;
    private float[][] _data = [];

    public override string Id => "cpu.simd.mt";
    public override BenchCategory Category => BenchCategory.Cpu;
    /// <summary>Single-precision GFLOPS from fused multiply-add on L1-resident data, all threads.</summary>
    public override string Unit => "GFLOPS";
    public override bool MultiThreaded => true;

    public override void Prepare(BenchContext context)
    {
        _data = new float[context.Threads][];
        for (int t = 0; t < _data.Length; t++)
            _data[t] = Enumerable.Range(0, Kernels.SimdLength).Select(i => 1f + (i % 13) * 0.01f).ToArray();
    }

    public override double Measure(BenchContext context) =>
        BenchRunner.Rate(context.Threads, context.RunSeconds, t =>
        {
            Consume((long)Kernels.Simd(_data[t], Passes));
            return 2L * Kernels.SimdLength * Passes;
        }, context.Cancellation) / 1e9;

    public override void Cleanup() => _data = [];
}

public enum MemoryOp { Read, Write, Copy }

/// <summary>
/// Bandwidth over a 512 MB block, far larger than any cache, split between all threads.
/// Reported in decimal GB/s (10^9 bytes); copy counts bytes copied once.
/// </summary>
public sealed unsafe class MemoryBandwidthTest(MemoryOp op) : BenchTest
{
    public const long BlockBytes = 512L << 20;
    private NativeBuffer? _a, _b;

    public override string Id => op switch { MemoryOp.Read => "mem.read", MemoryOp.Write => "mem.write", _ => "mem.copy" };
    public override BenchCategory Category => BenchCategory.Memory;
    public override string Unit => "GB/s";
    public override bool MultiThreaded => true;

    public override void Prepare(BenchContext context)
    {
        long size = op == MemoryOp.Copy ? BlockBytes / 2 : BlockBytes;
        _a = new NativeBuffer(size);
        _a.Commit();
        if (op == MemoryOp.Copy)
        {
            _b = new NativeBuffer(size);
            _b.Commit();
        }
    }

    public override double Measure(BenchContext context)
    {
        var a = _a!;
        var b = _b;
        int threads = context.Threads;
        long slice = a.Length / threads / 4096 * 4096;
        return BenchRunner.Rate(threads, context.RunSeconds, t =>
        {
            byte* start = a.Pointer + t * slice;
            switch (op)
            {
                case MemoryOp.Read: Consume(Kernels.ReadSum(start, slice)); break;
                case MemoryOp.Write: Kernels.Write(start, slice, t); break;
                default: Kernels.Copy(start, b!.Pointer + t * slice, slice); break;
            }
            return slice;
        }, context.Cancellation) / 1e9;
    }

    public override void Cleanup()
    {
        _a?.Dispose();
        _b?.Dispose();
        _a = _b = null;
    }
}

public enum CacheLevel { L1, L2, L3, Memory }

/// <summary>Read bandwidth with a per-thread block that fits in the given cache level.</summary>
public sealed unsafe class CacheReadTest(CacheLevel level) : BenchTest
{
    private NativeBuffer[] _buffers = [];
    private long _block;

    public override string Id => $"cache.{level.ToString().ToLowerInvariant()}.read";
    public override BenchCategory Category => BenchCategory.Cache;
    public override string Unit => "GB/s";
    public override bool MultiThreaded => true;

    internal static long BlockFor(CacheLevel level, CacheSizes caches, int threads) => level switch
    {
        // Half of the cache leaves room for the stack, code and the other hyper-thread.
        CacheLevel.L1 => Math.Max(4096, caches.L1Data / 2),
        CacheLevel.L2 => Math.Max(caches.L1Data * 2, caches.L2 / 2),
        // L3 is shared: every thread gets an equal part of half of all L3 instances, but never less than twice L2.
        _ => Math.Max(caches.L2 * 2, caches.L3 * Math.Max(1, caches.L3Instances) / 2 / Math.Max(1, threads)),
    } / 4096 * 4096;

    public override void Prepare(BenchContext context)
    {
        _block = BlockFor(level, context.Caches, context.Threads);
        _buffers = new NativeBuffer[context.Threads];
        for (int t = 0; t < _buffers.Length; t++)
        {
            _buffers[t] = new NativeBuffer(_block);
            _buffers[t].Commit();
        }
    }

    public override double Measure(BenchContext context)
    {
        // Many passes per chunk keep timer overhead out of small blocks.
        int passes = (int)Math.Max(1, (64L << 20) / _block);
        return BenchRunner.Rate(context.Threads, context.RunSeconds, t =>
        {
            var buffer = _buffers[t];
            long sum = 0;
            for (int p = 0; p < passes; p++) sum += Kernels.ReadSum(buffer.Pointer, _block);
            Consume(sum);
            return _block * passes;
        }, context.Cancellation) / 1e9;
    }

    public override void Cleanup()
    {
        foreach (var b in _buffers) b.Dispose();
        _buffers = [];
    }
}

/// <summary>
/// Load-to-use latency by dependent pointer chasing over a random cyclic chain of cache lines.
/// The memory variant uses a 256 MB block with regular 4 KB pages, so TLB misses are part of the result.
/// </summary>
public sealed unsafe class LatencyTest(CacheLevel level) : BenchTest
{
    public const long MemoryBlock = 256L << 20;
    private const long Steps = 1 << 20;
    private NativeBuffer? _buffer;

    public override string Id => level == CacheLevel.Memory ? "mem.latency" : $"cache.{level.ToString().ToLowerInvariant()}.latency";
    public override BenchCategory Category => level == CacheLevel.Memory ? BenchCategory.Memory : BenchCategory.Cache;
    public override string Unit => "ns";
    public override bool HigherIsBetter => false;

    public override void Prepare(BenchContext context)
    {
        long size = level == CacheLevel.Memory ? MemoryBlock : level switch
        {
            CacheLevel.L1 => Math.Max(4096, context.Caches.L1Data / 2),
            CacheLevel.L2 => Math.Max(context.Caches.L1Data * 2, context.Caches.L2 / 2),
            // Single thread: half of its own L3 instance but at least four times L2, so most loads miss L2.
            _ => Math.Max(context.Caches.L2 * 4, context.Caches.L3 / 2),
        } / 4096 * 4096;
        _buffer = new NativeBuffer(size);
        _buffer.Commit();
        Kernels.BuildChain(_buffer.Pointer, size, 12345);
    }

    public override double Measure(BenchContext context)
    {
        // A thread that migrates between cores (or between L3 slices) would measure the wrong cache.
        using var pin = ThreadPin.ToProcessor(Math.Min(2, Environment.ProcessorCount - 1));
        var buffer = _buffer!;
        long steps = 0;
        var sw = Stopwatch.StartNew();
        byte* p = buffer.Pointer;
        do
        {
            p = Kernels.Chase(p, Steps);
            steps += Steps;
            context.Cancellation.ThrowIfCancellationRequested();
        } while (sw.Elapsed.TotalSeconds < context.RunSeconds);
        Consume((long)p);
        return sw.Elapsed.TotalSeconds * 1e9 / steps;
    }

    public override void Cleanup()
    {
        _buffer?.Dispose();
        _buffer = null;
    }
}

public enum DiskOp { SequentialWrite, SequentialRead, Random4KRead, Random4KReadT8, Random4KWrite }

/// <summary>
/// Disk throughput through unbuffered I/O (FILE_FLAG_NO_BUFFERING), so the Windows file cache is not measured.
/// Sequential tests use 1 MiB blocks, random tests 4 KiB blocks at queue depth 1 per thread.
/// Results are decimal MB/s (10^6 bytes).
/// </summary>
public sealed unsafe class DiskTest(DiskOp op) : BenchTest
{
    private const int SeqBlock = 1 << 20;
    private const int RandomBlock = 4096;

    public override string Id => op switch
    {
        DiskOp.SequentialWrite => "disk.seq.write",
        DiskOp.SequentialRead => "disk.seq.read",
        DiskOp.Random4KRead => "disk.4k.read",
        DiskOp.Random4KReadT8 => "disk.4k.read.t8",
        _ => "disk.4k.write",
    };
    public override BenchCategory Category => BenchCategory.Disk;
    public override string Unit => "MB/s";
    public override int Runs => 3;
    public override bool MultiThreaded => op == DiskOp.Random4KReadT8;

    public override void Prepare(BenchContext context)
    {
        context.DiskFile ??= DiskTestFile.Create(context.DiskDirectory, context.DiskFileBytes, context.Cancellation);
    }

    public override double Measure(BenchContext context)
    {
        var file = context.DiskFile!;
        double seconds = Math.Max(1.5, context.RunSeconds * 2);
        long blocksSeq = file.Length / SeqBlock;
        long blocksRandom = file.Length / RandomBlock;
        return op switch
        {
            DiskOp.SequentialWrite or DiskOp.SequentialRead => Run(1, SeqBlock, i => i % blocksSeq * SeqBlock, op == DiskOp.SequentialWrite),
            DiskOp.Random4KReadT8 => Run(8, RandomBlock, null, false),
            _ => Run(1, RandomBlock, null, op == DiskOp.Random4KWrite),
        };

        double Run(int threads, int block, Func<long, long>? sequentialOffset, bool write)
        {
            var buffers = Enumerable.Range(0, threads).Select(_ => new NativeBuffer(block)).ToArray();
            // A synchronous handle serialises its I/O, so every thread gets its own handle to reach queue depth > 1.
            var handles = Enumerable.Range(0, threads).Select(t => t == 0 ? file.Handle : file.OpenExtraHandle()).ToArray();
            try
            {
                foreach (var b in buffers) Random.Shared.NextBytes(b.AsSpan(0, block));
                var positions = new long[threads];
                var random = Enumerable.Range(0, threads).Select(t => new Random(1000 + t)).ToArray();
                return BenchRunner.Rate(threads, seconds, t =>
                {
                    long offset = sequentialOffset is null ? random[t].NextInt64(blocksRandom) * RandomBlock : sequentialOffset(positions[t]++);
                    var span = buffers[t].AsSpan(0, block);
                    if (write) RandomAccess.Write(handles[t], span, offset);
                    else if (RandomAccess.Read(handles[t], span, offset) != block) throw new IOException("Short read.");
                    return block;
                }, context.Cancellation) / 1e6;
            }
            finally
            {
                foreach (var b in buffers) b.Dispose();
                foreach (var h in handles.Skip(1)) h.Dispose();
            }
        }
    }
}

/// <summary>A temporary test file filled with incompressible data, deleted when disposed.</summary>
internal sealed class DiskTestFile : IDisposable
{
    private const FileOptions NoBuffering = (FileOptions)0x20000000;

    private DiskTestFile(SafeFileHandle handle, string path, long length)
    {
        Handle = handle;
        FilePath = path;
        Length = length;
    }

    public SafeFileHandle Handle { get; }
    public string FilePath { get; }
    public long Length { get; }

    public static unsafe DiskTestFile Create(string directory, long bytes, CancellationToken cancellation)
    {
        Directory.CreateDirectory(directory);
        long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(directory))!).AvailableFreeSpace;
        // Never fill the disk: keep at least 2 GB plus the file itself free.
        if (free < bytes + (2L << 30)) throw new IOException("Not enough free space for the disk test file.");
        bytes = bytes / (1 << 20) * (1 << 20);

        string path = Path.Combine(directory, $"volt-disktest-{Environment.ProcessId}-{Guid.NewGuid():N}.tmp");
        var handle = File.OpenHandle(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete,
            NoBuffering | FileOptions.WriteThrough | FileOptions.DeleteOnClose, bytes);
        var file = new DiskTestFile(handle, path, bytes);
        try
        {
            using var block = new NativeBuffer(1 << 20);
            var rnd = new Random(42);
            for (long offset = 0; offset < bytes; offset += 1 << 20)
            {
                cancellation.ThrowIfCancellationRequested();
                rnd.NextBytes(block.AsSpan(0, 1 << 20));
                RandomAccess.Write(handle, block.AsSpan(0, 1 << 20), offset);
            }
        }
        catch
        {
            file.Dispose();
            throw;
        }
        return file;
    }

    public SafeFileHandle OpenExtraHandle() =>
        File.OpenHandle(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, NoBuffering | FileOptions.WriteThrough);

    public void Dispose()
    {
        Handle.Dispose();
        try { if (File.Exists(FilePath)) File.Delete(FilePath); }
        catch (IOException) { /* DeleteOnClose removes it anyway */ }
    }
}
