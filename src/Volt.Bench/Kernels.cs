using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Volt.Bench;

/// <summary>
/// Deterministic compute kernels. Each returns a checksum that depends on every step, so the JIT cannot
/// drop the work and the stress test can compare it with a known-good value.
/// </summary>
public static class Kernels
{
    /// <summary>Iterations of one integer chunk: four independent xorshift/multiply chains.</summary>
    public const int IntChunk = 1 << 20;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static ulong Integer(ulong seed, int iterations)
    {
        ulong a = seed | 1, b = seed * 0x9E3779B97F4A7C15UL | 1, c = ~seed | 1, d = seed ^ 0xD1B54A32D192ED03UL | 1;
        ulong acc = 0;
        for (int i = 0; i < iterations; i++)
        {
            a ^= a << 13; a ^= a >> 7; a ^= a << 17;
            b ^= b << 13; b ^= b >> 7; b ^= b << 17;
            c = c * 0xD6E8FEB86659FD93UL + 0x9E3779B97F4A7C15UL;
            d = BitOperations.RotateLeft(d ^ (d >> 31), 27) * 0x94D049BB133111EBUL;
            acc += (a ^ b) + BitOperations.RotateLeft(c ^ d, 19) + (uint)i;
        }
        return acc ^ a ^ b ^ c ^ d;
    }

    /// <summary>Pixels of one Mandelbrot chunk (64×64 pixels, up to 256 iterations each).</summary>
    public const int FloatSide = 64;
    public const int FloatMaxIter = 256;

    /// <summary>Renders a 64×64 Mandelbrot tile in double precision. Returns (checksum, iterations performed).</summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static (ulong Checksum, long Iterations) Mandelbrot(int tile)
    {
        // Tiles walk along the border of the set where the work per pixel varies the most.
        double cx0 = -0.75 + 0.002 * (tile % 97), cy0 = 0.10 + 0.0015 * (tile % 89);
        const double step = 0.0009;
        ulong checksum = 1469598103934665603UL;
        long total = 0;
        for (int py = 0; py < FloatSide; py++)
        {
            double cy = cy0 + py * step;
            for (int px = 0; px < FloatSide; px++)
            {
                double cx = cx0 + px * step;
                double x = 0, y = 0, x2 = 0, y2 = 0;
                int n = 0;
                while (n < FloatMaxIter && x2 + y2 <= 4.0)
                {
                    y = 2 * x * y + cy;
                    x = x2 - y2 + cx;
                    x2 = x * x;
                    y2 = y * y;
                    n++;
                }
                total += n;
                checksum = (checksum ^ (ulong)BitConverter.DoubleToInt64Bits(x2 + y2) ^ (uint)n) * 1099511628211UL;
            }
        }
        return (checksum, total);
    }

    /// <summary>Values that <see cref="Chaos"/> works on: ten registers of four doubles; two registers with the traces follow.</summary>
    public const int ChaosLanes = 40, ChaosState = 48;

    public static double[] ChaosStart(int seed) => Enumerable.Range(0, ChaosState).Select(i => i >= ChaosLanes ? 0 : 0.15 + 0.7 * ((seed * 40 + i) * 0.6180339887498949 % 1)).ToArray();

    /// <summary>
    /// The logistic map x → r·x·(1−x) with 256-bit multiply and fused multiply-add, the instructions on which unstable
    /// processors fail first. The map is chaotic: errors double at every step instead of being rounded away. The few that
    /// vanish in the very next step are kept in a trace, an exclusive-or over all intermediate values.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static void Chaos(double[] state, int iterations)
    {
        ref double s = ref MemoryMarshal.GetArrayDataReference(state);
        var r = Vector256.Create(3.99);
        Vector256<double> a = Vector256.LoadUnsafe(ref s, 0), b = Vector256.LoadUnsafe(ref s, 4), c = Vector256.LoadUnsafe(ref s, 8), d = Vector256.LoadUnsafe(ref s, 12), e = Vector256.LoadUnsafe(ref s, 16),
            f = Vector256.LoadUnsafe(ref s, 20), g = Vector256.LoadUnsafe(ref s, 24), h = Vector256.LoadUnsafe(ref s, 28), i = Vector256.LoadUnsafe(ref s, 32), j = Vector256.LoadUnsafe(ref s, 36), y = Vector256.LoadUnsafe(ref s, 40), z = Vector256.LoadUnsafe(ref s, 44);
        if (Fma.IsSupported)
            for (int n = 0; n < iterations; n++)
            {
                // t = r·x, then t − t·x
                y ^= a; var t = r * a; a = Fma.MultiplyAddNegated(t, a, t);
                z ^= b; t = r * b; b = Fma.MultiplyAddNegated(t, b, t);
                y ^= c; t = r * c; c = Fma.MultiplyAddNegated(t, c, t);
                z ^= d; t = r * d; d = Fma.MultiplyAddNegated(t, d, t);
                y ^= e; t = r * e; e = Fma.MultiplyAddNegated(t, e, t);
                z ^= f; t = r * f; f = Fma.MultiplyAddNegated(t, f, t);
                y ^= g; t = r * g; g = Fma.MultiplyAddNegated(t, g, t);
                z ^= h; t = r * h; h = Fma.MultiplyAddNegated(t, h, t);
                y ^= i; t = r * i; i = Fma.MultiplyAddNegated(t, i, t);
                z ^= j; t = r * j; j = Fma.MultiplyAddNegated(t, j, t);
            }
        else
            for (int n = 0; n < iterations; n++)
            {
                y ^= a; var t = r * a; a = t - t * a;
                z ^= b; t = r * b; b = t - t * b;
                y ^= c; t = r * c; c = t - t * c;
                z ^= d; t = r * d; d = t - t * d;
                y ^= e; t = r * e; e = t - t * e;
                z ^= f; t = r * f; f = t - t * f;
                y ^= g; t = r * g; g = t - t * g;
                z ^= h; t = r * h; h = t - t * h;
                y ^= i; t = r * i; i = t - t * i;
                z ^= j; t = r * j; j = t - t * j;
            }
        a.StoreUnsafe(ref s, 0); b.StoreUnsafe(ref s, 4); c.StoreUnsafe(ref s, 8); d.StoreUnsafe(ref s, 12); e.StoreUnsafe(ref s, 16);
        f.StoreUnsafe(ref s, 20); g.StoreUnsafe(ref s, 24); h.StoreUnsafe(ref s, 28); i.StoreUnsafe(ref s, 32); j.StoreUnsafe(ref s, 36); y.StoreUnsafe(ref s, 40); z.StoreUnsafe(ref s, 44);
    }

    /// <summary>
    /// Two of these states at once with 512-bit instructions. Some processors fail with these alone: they draw the most current, and video
    /// encoders and emulators use them. Every value must come out exactly as with the narrow ones.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static void ChaosWide(double[] low, double[] high, int iterations)
    {
        Vector512<double> Both(int at) => Vector512.Create(Vector256.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(low), (nuint)at), Vector256.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(high), (nuint)at));
        void Put(Vector512<double> v, int at) { v.GetLower().StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(low), (nuint)at); v.GetUpper().StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(high), (nuint)at); }
        var r = Vector512.Create(3.99);
        Vector512<double> a = Both(0), b = Both(4), c = Both(8), d = Both(12), e = Both(16), f = Both(20), g = Both(24), h = Both(28), i = Both(32), j = Both(36), y = Both(40), z = Both(44);
        for (int n = 0; n < iterations; n++)
        {
            y ^= a; var t = r * a; a = Avx512F.FusedMultiplyAddNegated(t, a, t);
            z ^= b; t = r * b; b = Avx512F.FusedMultiplyAddNegated(t, b, t);
            y ^= c; t = r * c; c = Avx512F.FusedMultiplyAddNegated(t, c, t);
            z ^= d; t = r * d; d = Avx512F.FusedMultiplyAddNegated(t, d, t);
            y ^= e; t = r * e; e = Avx512F.FusedMultiplyAddNegated(t, e, t);
            z ^= f; t = r * f; f = Avx512F.FusedMultiplyAddNegated(t, f, t);
            y ^= g; t = r * g; g = Avx512F.FusedMultiplyAddNegated(t, g, t);
            z ^= h; t = r * h; h = Avx512F.FusedMultiplyAddNegated(t, h, t);
            y ^= i; t = r * i; i = Avx512F.FusedMultiplyAddNegated(t, i, t);
            z ^= j; t = r * j; j = Avx512F.FusedMultiplyAddNegated(t, j, t);
        }
        Put(a, 0); Put(b, 4); Put(c, 8); Put(d, 12); Put(e, 16);
        Put(f, 20); Put(g, 24); Put(h, 28); Put(i, 32); Put(j, 36);
        Put(y, 40); Put(z, 44);
    }

    public static bool HasWide => Avx512F.IsSupported;

    public static ulong Checksum(double[] state)
    {
        ulong sum = 1469598103934665603UL;
        foreach (double v in state) sum = (sum ^ (ulong)BitConverter.DoubleToInt64Bits(v)) * 1099511628211UL;
        return sum;
    }

    /// <summary>Floats in the SIMD working set: 16 KB, stays in L1 data cache.</summary>
    public const int SimdLength = 4096;

    /// <summary>
    /// Fused multiply-add over an L1-resident array with eight independent accumulators.
    /// Returns the sum; every element contributes 2 floating-point operations per pass.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static float Simd(float[] data, int passes)
    {
        int width = Vector<float>.Count;
        var a0 = Vector<float>.Zero; var a1 = a0; var a2 = a0; var a3 = a0; var a4 = a0; var a5 = a0; var a6 = a0; var a7 = a0;
        var mul = new Vector<float>(0.999f);
        var span = MemoryMarshal.Cast<float, Vector<float>>(data.AsSpan());
        for (int p = 0; p < passes; p++)
        {
            for (int i = 0; i + 7 < span.Length; i += 8)
            {
                a0 = Vector.FusedMultiplyAdd(span[i], mul, a0);
                a1 = Vector.FusedMultiplyAdd(span[i + 1], mul, a1);
                a2 = Vector.FusedMultiplyAdd(span[i + 2], mul, a2);
                a3 = Vector.FusedMultiplyAdd(span[i + 3], mul, a3);
                a4 = Vector.FusedMultiplyAdd(span[i + 4], mul, a4);
                a5 = Vector.FusedMultiplyAdd(span[i + 5], mul, a5);
                a6 = Vector.FusedMultiplyAdd(span[i + 6], mul, a6);
                a7 = Vector.FusedMultiplyAdd(span[i + 7], mul, a7);
            }
        }
        _ = width;
        return Vector.Sum(a0 + a1 + a2 + a3 + a4 + a5 + a6 + a7);
    }

    /// <summary>Sums 64-bit words with 256-bit loads and four accumulators. Returns the sum.</summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static unsafe long ReadSum(byte* start, long bytes)
    {
        var p = (Vector256<long>*)start;
        long count = bytes / 32;
        Vector256<long> s0 = default, s1 = default, s2 = default, s3 = default;
        long i = 0;
        for (; i + 3 < count; i += 4)
        {
            s0 += p[i];
            s1 += p[i + 1];
            s2 += p[i + 2];
            s3 += p[i + 3];
        }
        for (; i < count; i++) s0 += p[i];
        return Vector256.Sum(s0 + s1 + s2 + s3);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static unsafe void Write(byte* start, long bytes, long value)
    {
        var p = (Vector256<long>*)start;
        var v = Vector256.Create(value);
        long count = bytes / 32;
        long i = 0;
        for (; i + 3 < count; i += 4)
        {
            p[i] = v;
            p[i + 1] = v;
            p[i + 2] = v;
            p[i + 3] = v;
        }
        for (; i < count; i++) p[i] = v;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static unsafe void Copy(byte* source, byte* destination, long bytes) =>
        Buffer.MemoryCopy(source, destination, bytes, bytes);

    /// <summary>
    /// Builds a random cyclic chain over cache lines in the block: the 8-byte word at the start of every
    /// 64-byte line holds the address of the next line. Random order defeats hardware prefetchers.
    /// </summary>
    public static unsafe void BuildChain(byte* start, long bytes, int seed)
    {
        long lines = bytes / 64;
        var order = new long[lines];
        for (long i = 0; i < lines; i++) order[i] = i;
        var rnd = new Random(seed);
        for (long i = lines - 1; i > 0; i--)
        {
            long j = rnd.NextInt64(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        for (long i = 0; i < lines; i++)
        {
            long from = order[i], to = order[(i + 1) % lines];
            *(byte**)(start + from * 64) = start + to * 64;
        }
    }

    /// <summary>Follows the chain for the given number of steps. Each load depends on the previous one.</summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static unsafe byte* Chase(byte* start, long steps)
    {
        byte* p = start;
        long i = 0;
        for (; i + 7 < steps; i += 8)
        {
            p = *(byte**)p; p = *(byte**)p; p = *(byte**)p; p = *(byte**)p;
            p = *(byte**)p; p = *(byte**)p; p = *(byte**)p; p = *(byte**)p;
        }
        for (; i < steps; i++) p = *(byte**)p;
        return p;
    }
}

/// <summary>Page-aligned native memory that is freed deterministically.</summary>
public sealed unsafe class NativeBuffer : IDisposable
{
    public NativeBuffer(long bytes, int alignment = 4096)
    {
        Length = bytes;
        Pointer = (byte*)NativeMemory.AlignedAlloc((nuint)bytes, (nuint)alignment);
        if (Pointer == null) throw new OutOfMemoryException();
        GC.AddMemoryPressure(bytes);
    }

    public byte* Pointer { get; private set; }
    public long Length { get; }

    /// <summary>Touches every page so that page faults are not measured as memory speed.</summary>
    public void Commit(byte value = 1)
    {
        for (long i = 0; i < Length; i += 4096) Pointer[i] = value;
    }

    public Span<byte> AsSpan(long offset, int length) => new(Pointer + offset, length);

    public void Dispose()
    {
        if (Pointer == null) return;
        NativeMemory.AlignedFree(Pointer);
        Pointer = null;
        GC.RemoveMemoryPressure(Length);
    }
}
