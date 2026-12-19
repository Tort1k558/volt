using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Volt.Bench;

public readonly record struct LatencyPoint(long Bytes, double Nanoseconds);

/// <summary>Latency measurements beyond the benchmark: a latency-versus-size curve and core-to-core latency.</summary>
public static class LatencyProbe
{
    /// <summary>Block sizes from 4 KB to <paramref name="maxBytes"/>, two points per doubling.</summary>
    public static List<long> CurveSizes(long maxBytes = 512L << 20)
    {
        var sizes = new List<long>();
        for (long s = 4096; s <= maxBytes; s *= 2)
        {
            sizes.Add(s);
            long mid = s + s / 2;
            if (mid <= maxBytes && s >= 8192) sizes.Add(mid / 4096 * 4096);
        }
        return sizes.Distinct().Order().ToList();
    }

    /// <summary>
    /// Load-to-use latency for each block size by dependent pointer chasing over a random chain of 64-byte lines,
    /// on one pinned thread. Steps in the latency curve show the L1, L2, L3 and memory boundaries.
    /// </summary>
    public static unsafe List<LatencyPoint> MeasureCurve(IReadOnlyList<long> sizes, double secondsPerPoint = 0.15,
        IProgress<(int Index, int Count)>? progress = null, CancellationToken cancellation = default)
    {
        var result = new List<LatencyPoint>();
        using var pin = ThreadPin.ToProcessor(Math.Min(2, Environment.ProcessorCount - 1));
        for (int i = 0; i < sizes.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Report((i, sizes.Count));
            long size = sizes[i];
            using var buffer = new NativeBuffer(size);
            buffer.Commit();
            Kernels.BuildChain(buffer.Pointer, size, 4242 + i);
            Kernels.Chase(buffer.Pointer, Math.Max(size / 64 * 2, 1 << 16)); // warm caches and TLB
            long steps = 0;
            byte* p = buffer.Pointer;
            var sw = Stopwatch.StartNew();
            do
            {
                p = Kernels.Chase(p, 1 << 18);
                steps += 1 << 18;
            } while (sw.Elapsed.TotalSeconds < secondsPerPoint);
            result.Add(new LatencyPoint(size, sw.Elapsed.TotalSeconds * 1e9 / steps));
            GC.KeepAlive((nint)p);
        }
        progress?.Report((sizes.Count, sizes.Count));
        return result;
    }

    /// <summary>
    /// One-way latency between two logical processors: two pinned threads bounce a counter through one cache line.
    /// Returns a matrix in nanoseconds; the diagonal is NaN. Processors are limited to the first 64.
    /// </summary>
    public static double[,] MeasureCoreToCore(int processors, int roundTrips = 4000,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken cancellation = default)
    {
        processors = Math.Min(processors, 64);
        var matrix = new double[processors, processors];
        int total = processors * (processors - 1) / 2, done = 0;
        for (int i = 0; i < processors; i++)
        {
            matrix[i, i] = double.NaN;
            for (int j = i + 1; j < processors; j++)
            {
                cancellation.ThrowIfCancellationRequested();
                double best = double.MaxValue;
                for (int attempt = 0; attempt < 3; attempt++) best = Math.Min(best, PingPong(i, j, roundTrips));
                matrix[i, j] = matrix[j, i] = best;
                progress?.Report((++done, total));
            }
        }
        return matrix;
    }

    /// <summary>The shared counter sits alone in the middle of 128 bytes, so no other data shares its cache line.</summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 128)]
    private struct PaddedValue
    {
        [System.Runtime.InteropServices.FieldOffset(64)] public long Value;
    }

    private sealed class Line
    {
        public PaddedValue Slot;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double PingPong(int a, int b, int roundTrips)
    {
        var line = new Line();
        using var ready = new Barrier(2);
        double nanoseconds = 0;
        var responder = new Thread(() =>
        {
            using var pin = ThreadPin.ToProcessor(b);
            ready.SignalAndWait();
            for (long n = 1; n < 2L * roundTrips; n += 2)
            {
                while (Volatile.Read(ref line.Slot.Value) != n) { }
                Volatile.Write(ref line.Slot.Value, n + 1);
            }
        }) { IsBackground = true, Priority = ThreadPriority.Highest };
        var initiator = new Thread(() =>
        {
            using var pin = ThreadPin.ToProcessor(a);
            ready.SignalAndWait();
            long start = Stopwatch.GetTimestamp();
            for (long n = 1; n < 2L * roundTrips; n += 2)
            {
                Volatile.Write(ref line.Slot.Value, n);
                while (Volatile.Read(ref line.Slot.Value) != n + 1) { }
            }
            double seconds = (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;
            nanoseconds = seconds * 1e9 / roundTrips / 2;
        }) { IsBackground = true, Priority = ThreadPriority.Highest };
        responder.Start();
        initiator.Start();
        if (!initiator.Join(TimeSpan.FromSeconds(10)) || !responder.Join(TimeSpan.FromSeconds(10)))
            return double.NaN;
        return nanoseconds;
    }
}
