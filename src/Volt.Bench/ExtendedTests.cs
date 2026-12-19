using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace Volt.Bench;

/// <summary>
/// "Real work" CPU tests built on the runtime's and Windows' own implementations (zlib, AES-NI, SHA extensions),
/// plus a small ray tracer. They show how a CPU handles typical application workloads rather than raw loops.
/// </summary>
public static class ExtendedData
{
    /// <summary>Text-like data that compresses about 3:1, generated deterministically.</summary>
    public static byte[] Compressible(int bytes, int seed)
    {
        var rnd = new Random(seed);
        string[] words = ["volt", "sensor", "frame", "memory", "latency", "cache", "thermal", "power", "voltage", "driver",
            "session", "benchmark", "the", "and", "of", "to", "in", "is", "for", "with", "core", "thread", "clock", "fan"];
        var data = new byte[bytes];
        int i = 0;
        while (i < bytes)
        {
            string w = words[rnd.Next(words.Length)];
            for (int c = 0; c < w.Length && i < bytes; c++) data[i++] = (byte)w[c];
            if (i < bytes) data[i++] = rnd.Next(12) == 0 ? (byte)rnd.Next(48, 58) : (byte)' ';
        }
        return data;
    }
}

public sealed class CompressionTest(bool decompress) : BenchTest
{
    private const int BlockBytes = 4 << 20;
    private byte[][] _input = [];
    private byte[][] _compressed = [];

    public override string Id => decompress ? "cpux.unzip.mt" : "cpux.zip.mt";
    public override BenchCategory Category => BenchCategory.CpuExtended;
    /// <summary>Uncompressed megabytes per second (10^6 bytes).</summary>
    public override string Unit => "MB/s";
    public override bool MultiThreaded => true;

    public override void Prepare(BenchContext context)
    {
        _input = Enumerable.Range(0, context.Threads).Select(t => ExtendedData.Compressible(BlockBytes, 100 + t)).ToArray();
        _compressed = _input.Select(Compress).ToArray();
    }

    internal static byte[] Compress(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
        return ms.ToArray();
    }

    public override double Measure(BenchContext context) =>
        BenchRunner.Rate(context.Threads, context.RunSeconds, t =>
        {
            if (!decompress)
            {
                Consume(Compress(_input[t]).Length);
            }
            else
            {
                using var z = new ZLibStream(new MemoryStream(_compressed[t]), CompressionMode.Decompress);
                var buffer = new byte[64 * 1024];
                long total = 0;
                int n;
                while ((n = z.Read(buffer)) > 0) total += n;
                Consume(total);
            }
            return BlockBytes;
        }, context.Cancellation) / 1e6;

    public override void Cleanup() { _input = []; _compressed = []; }
}

public sealed class AesTest : BenchTest
{
    private const int ChunkBytes = 1 << 20;
    private byte[][] _data = [];
    private byte[][] _out = [];
    private AesGcm[] _aes = [];

    public override string Id => "cpux.aes.mt";
    public override BenchCategory Category => BenchCategory.CpuExtended;
    /// <summary>AES-256-GCM encryption, decimal GB/s.</summary>
    public override string Unit => "GB/s";
    public override bool MultiThreaded => true;

    public override void Prepare(BenchContext context)
    {
        _data = Enumerable.Range(0, context.Threads).Select(t => { var b = new byte[ChunkBytes]; new Random(t).NextBytes(b); return b; }).ToArray();
        _out = Enumerable.Range(0, context.Threads).Select(_ => new byte[ChunkBytes]).ToArray();
        _aes = Enumerable.Range(0, context.Threads).Select(t => new AesGcm(Enumerable.Repeat((byte)(t + 1), 32).ToArray(), 16)).ToArray();
    }

    public override double Measure(BenchContext context)
    {
        var nonces = new long[context.Threads];
        return BenchRunner.Rate(context.Threads, context.RunSeconds, t =>
        {
            Span<byte> nonce = stackalloc byte[12];
            BitConverter.TryWriteBytes(nonce, ++nonces[t]);
            Span<byte> tag = stackalloc byte[16];
            _aes[t].Encrypt(nonce, _data[t], _out[t], tag);
            Consume(tag[0]);
            return ChunkBytes;
        }, context.Cancellation) / 1e9;
    }

    public override void Cleanup()
    {
        foreach (var a in _aes) a.Dispose();
        _aes = [];
        _data = _out = [];
    }
}

public sealed class Sha256Test : BenchTest
{
    private const int ChunkBytes = 1 << 20;
    private byte[][] _data = [];

    public override string Id => "cpux.sha256.mt";
    public override BenchCategory Category => BenchCategory.CpuExtended;
    public override string Unit => "GB/s";
    public override bool MultiThreaded => true;

    public override void Prepare(BenchContext context) =>
        _data = Enumerable.Range(0, context.Threads).Select(t => { var b = new byte[ChunkBytes]; new Random(t).NextBytes(b); return b; }).ToArray();

    public override double Measure(BenchContext context) =>
        BenchRunner.Rate(context.Threads, context.RunSeconds, t =>
        {
            Span<byte> hash = stackalloc byte[32];
            SHA256.HashData(_data[t], hash);
            Consume(hash[0]);
            return ChunkBytes;
        }, context.Cancellation) / 1e9;

    public override void Cleanup() => _data = [];
}

public sealed class SortTest : BenchTest
{
    private const int Count = 1 << 20;
    private int[] _source = [];

    public override string Id => "cpux.sort.1t";
    public override BenchCategory Category => BenchCategory.CpuExtended;
    /// <summary>Millions of 32-bit integers sorted per second (introsort), one thread.</summary>
    public override string Unit => "M items/s";

    public override void Prepare(BenchContext context)
    {
        var rnd = new Random(7);
        _source = Enumerable.Range(0, Count).Select(_ => rnd.Next()).ToArray();
    }

    public override double Measure(BenchContext context)
    {
        var work = new int[Count];
        return BenchRunner.Rate(1, context.RunSeconds, _ =>
        {
            _source.CopyTo(work, 0);
            Array.Sort(work);
            Consume(work[Count / 2]);
            return Count;
        }, context.Cancellation) / 1e6;
    }

    public override void Cleanup() => _source = [];
}

/// <summary>Small deterministic ray tracer: spheres, one light, shadows and one reflection bounce, single precision.</summary>
public sealed class RayTraceTest : BenchTest
{
    public const int Width = 128, Height = 128;
    private int[] _tiles = [];

    public override string Id => "cpux.raytrace.mt";
    public override BenchCategory Category => BenchCategory.CpuExtended;
    /// <summary>Millions of primary rays (with their shadow and reflection rays) per second.</summary>
    public override string Unit => "M rays/s";
    public override bool MultiThreaded => true;

    public override void Prepare(BenchContext context) => _tiles = new int[context.Threads];

    public override double Measure(BenchContext context) =>
        BenchRunner.Rate(context.Threads, context.RunSeconds, t =>
        {
            Consume(RayTracer.Render(_tiles[t]++ % 16));
            return Width * Height;
        }, context.Cancellation) / 1e6;
}

public static class RayTracer
{
    private readonly record struct Sphere(Vector3 Center, float Radius, Vector3 Color, float Reflect);

    private static readonly Sphere[] Scene =
    [
        new(new Vector3(0, -1000, 0), 999, new Vector3(0.6f, 0.6f, 0.6f), 0.2f),
        new(new Vector3(0, 0, 4), 1, new Vector3(0.9f, 0.2f, 0.2f), 0.4f),
        new(new Vector3(-2.2f, 0, 5), 1, new Vector3(0.2f, 0.9f, 0.2f), 0.3f),
        new(new Vector3(2.2f, 0, 5), 1, new Vector3(0.2f, 0.3f, 0.9f), 0.5f),
        new(new Vector3(0, 2, 6), 1, new Vector3(0.9f, 0.9f, 0.2f), 0.1f),
        new(new Vector3(-1.2f, -0.6f, 2.6f), 0.4f, new Vector3(0.9f, 0.5f, 0.1f), 0.6f),
        new(new Vector3(1.3f, -0.6f, 2.8f), 0.4f, new Vector3(0.5f, 0.1f, 0.9f), 0.6f),
    ];

    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(-1, 2, -1));

    /// <summary>Renders one 128×128 frame with a camera that depends on <paramref name="frame"/>; returns a checksum.</summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static long Render(int frame)
    {
        long sum = 0;
        var origin = new Vector3(0.05f * frame, 0.3f, -1);
        for (int y = 0; y < RayTraceTest.Height; y++)
        {
            for (int x = 0; x < RayTraceTest.Width; x++)
            {
                var dir = Vector3.Normalize(new Vector3((x - RayTraceTest.Width / 2f) / RayTraceTest.Width, (RayTraceTest.Height / 2f - y) / RayTraceTest.Height, 1));
                var c = Trace(origin, dir, 1);
                sum += (int)(c.X * 255) + ((int)(c.Y * 255) << 8) + ((int)(c.Z * 255) << 16);
            }
        }
        return sum;
    }

    private static Vector3 Trace(Vector3 origin, Vector3 dir, int depth)
    {
        if (!Hit(origin, dir, out float t, out int index)) return new Vector3(0.5f, 0.7f, 1.0f) * (0.5f + 0.5f * dir.Y);
        var s = Scene[index];
        var point = origin + dir * t;
        var normal = Vector3.Normalize(point - s.Center);
        float diffuse = MathF.Max(0, Vector3.Dot(normal, Light));
        if (diffuse > 0 && Hit(point + normal * 1e-3f, Light, out _, out _)) diffuse *= 0.2f;
        var color = s.Color * (0.1f + 0.9f * diffuse);
        if (depth > 0 && s.Reflect > 0)
        {
            var r = dir - 2 * Vector3.Dot(dir, normal) * normal;
            color = color * (1 - s.Reflect) + Trace(point + normal * 1e-3f, r, depth - 1) * s.Reflect;
        }
        return Vector3.Clamp(color, Vector3.Zero, Vector3.One);
    }

    private static bool Hit(Vector3 origin, Vector3 dir, out float nearest, out int index)
    {
        nearest = float.MaxValue;
        index = -1;
        for (int i = 0; i < Scene.Length; i++)
        {
            var oc = origin - Scene[i].Center;
            float b = Vector3.Dot(oc, dir);
            float c = Vector3.Dot(oc, oc) - Scene[i].Radius * Scene[i].Radius;
            float h = b * b - c;
            if (h < 0) continue;
            float t = -b - MathF.Sqrt(h);
            if (t > 1e-4f && t < nearest) { nearest = t; index = i; }
        }
        return index >= 0;
    }
}
