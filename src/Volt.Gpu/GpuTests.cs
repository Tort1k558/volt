using System.Diagnostics;
using System.Runtime.InteropServices;
using Volt.Bench;
using Vortice.Direct3D11;

namespace Volt.Gpu;

[StructLayout(LayoutKind.Sequential)]
internal struct FmaParams { public uint Iter; public float Seed; public uint Pad0, Pad1; }

[StructLayout(LayoutKind.Sequential)]
internal struct KnownParams { public uint Rounds; public uint Seed; public uint Pad0, Pad1; }

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
internal struct PatternParams { public uint Seed; public uint Offset; public uint Pad0, Pad1; }

/// <summary>GPU benchmarks through Direct3D 11 compute shaders. They share one device created on first use.</summary>
public static class GpuBench
{
    public static List<BenchTest> CreateSuite(GpuAdapterInfo adapter)
    {
        var shared = new SharedDevice(adapter);
        return [new GpuFmaTest(shared), new GpuBandwidthTest(shared), new GpuFillRateTest(shared), new GpuTriangleTest(shared),
            new GpuTransferTest(shared, upload: true), new GpuTransferTest(shared, upload: false), new D3D12FmaTest(adapter)];
    }

    /// <summary>Creates the device lazily and disposes it after the last GPU test.</summary>
    internal sealed class SharedDevice(GpuAdapterInfo adapter)
    {
        private GpuDevice? _device;
        private int _users;
        public GpuDevice Acquire() { _users++; return _device ??= GpuDevice.Create(adapter); }
        public void Release() { if (--_users <= 0) { _device?.Dispose(); _device = null; _users = 0; } }
        public GpuAdapterInfo Adapter => adapter;
    }
}

internal abstract class GpuTestBase(GpuBench.SharedDevice shared) : BenchTest
{
    protected GpuDevice Gpu = null!;
    public override BenchCategory Category => BenchCategory.Gpu;
    public override bool MultiThreaded => false;

    public override void Prepare(BenchContext context) => Gpu = shared.Acquire();
    public override void Cleanup() => shared.Release();

    /// <summary>Repeats <paramref name="batch"/> until <paramref name="seconds"/> pass and returns units per second.</summary>
    protected static double Timed(GpuDevice gpu, double seconds, Func<double> batch, CancellationToken cancellation)
    {
        gpu.WaitIdle();
        double units = 0;
        var sw = Stopwatch.StartNew();
        do
        {
            units += batch();
            gpu.WaitIdle(cancellation);
            cancellation.ThrowIfCancellationRequested();
        } while (sw.Elapsed.TotalSeconds < seconds);
        return units / sw.Elapsed.TotalSeconds;
    }
}

/// <summary>Single-precision arithmetic throughput: 8 independent FMA chains per thread.</summary>
internal sealed class GpuFmaTest(GpuBench.SharedDevice shared) : GpuTestBase(shared)
{
    private const uint Groups = 8192, Iterations = 2048;
    private ID3D11Buffer? _out, _cb;
    private ID3D11UnorderedAccessView? _uav;

    public override string Id => "gpu.fp32";
    public override string Unit => "GFLOPS";

    public override void Prepare(BenchContext context)
    {
        base.Prepare(context);
        _out = Gpu.StructuredBuffer(Groups * Shaders.Group * 4L, 4);
        _uav = Gpu.Uav(_out);
        _cb = Gpu.Constants(new FmaParams { Iter = Iterations, Seed = 0.5f });
    }

    public override double Measure(BenchContext context)
    {
        var ctx = Gpu.Context;
        ctx.CSSetShader(Gpu.Shader("fma", Shaders.Fma));
        ctx.CSSetUnorderedAccessView(0, _uav!, 0);
        ctx.CSSetConstantBuffer(0, _cb!);
        double flopPerDispatch = (double)Groups * Shaders.Group * Iterations * 16;
        return Timed(Gpu, context.RunSeconds, () =>
        {
            for (int i = 0; i < 8; i++) ctx.Dispatch(Groups, 1, 1);
            return 8 * flopPerDispatch;
        }, context.Cancellation) / 1e9;
    }

    public override void Cleanup()
    {
        _uav?.Dispose(); _out?.Dispose(); _cb?.Dispose();
        base.Cleanup();
    }
}

/// <summary>Video memory bandwidth: a 2 × 256 MB buffer copy; bytes read plus bytes written are counted.</summary>
internal sealed class GpuBandwidthTest(GpuBench.SharedDevice shared) : GpuTestBase(shared)
{
    private const long Bytes = 256L << 20;
    private ID3D11Buffer? _a, _b;
    private ID3D11UnorderedAccessView? _ua, _ub;

    public override string Id => "gpu.vram.bw";
    public override string Unit => "GB/s";

    public override void Prepare(BenchContext context)
    {
        base.Prepare(context);
        _a = Gpu.StructuredBuffer(Bytes, 16);
        _b = Gpu.StructuredBuffer(Bytes, 16);
        _ua = Gpu.Uav(_a);
        _ub = Gpu.Uav(_b);
    }

    public override double Measure(BenchContext context)
    {
        var ctx = Gpu.Context;
        ctx.CSSetShader(Gpu.Shader("copy", Shaders.Copy));
        ctx.CSSetUnorderedAccessView(0, _ua!, 0);
        ctx.CSSetUnorderedAccessView(1, _ub!, 0);
        // The whole buffer would be 65536 groups, one more than Direct3D allows at once.
        uint groups = Math.Min(65535, (uint)(Bytes / 16 / Shaders.Group));
        double copied = groups * (double)Shaders.Group * 16;
        return Timed(Gpu, context.RunSeconds, () =>
        {
            for (int i = 0; i < 4; i++) ctx.Dispatch(groups, 1, 1);
            return 4 * 2.0 * copied;
        }, context.Cancellation) / 1e9;
    }

    public override void Cleanup()
    {
        _ua?.Dispose(); _ub?.Dispose(); _a?.Dispose(); _b?.Dispose();
        base.Cleanup();
    }
}

/// <summary>Host ↔ GPU transfer over PCIe (or the shared bus of an integrated GPU) through staging buffers.</summary>
internal sealed class GpuTransferTest(GpuBench.SharedDevice shared, bool upload) : GpuTestBase(shared)
{
    private const long Bytes = 128L << 20;
    private ID3D11Buffer? _staging, _gpu;

    public override string Id => upload ? "gpu.upload" : "gpu.download";
    public override string Unit => "GB/s";

    public override void Prepare(BenchContext context)
    {
        base.Prepare(context);
        _staging = Gpu.Staging(Bytes, read: !upload);
        _gpu = Gpu.StructuredBuffer(Bytes, 16);
    }

    public override double Measure(BenchContext context)
    {
        var ctx = Gpu.Context;
        return Timed(Gpu, context.RunSeconds, () =>
        {
            if (upload)
            {
                // Touch the staging memory from the CPU so the copy is a real transfer.
                var map = ctx.Map(_staging!, 0, MapMode.Write, MapFlags.None);
                unsafe { new Span<byte>((void*)map.DataPointer, 4096).Fill(1); }
                ctx.Unmap(_staging!, 0);
                ctx.CopyResource(_gpu!, _staging!);
            }
            else
            {
                ctx.CopyResource(_staging!, _gpu!);
                var map = ctx.Map(_staging!, 0, MapMode.Read, MapFlags.None);
                unsafe { Consume(((byte*)map.DataPointer)[0]); }
                ctx.Unmap(_staging!, 0);
            }
            return Bytes;
        }, context.Cancellation) / 1e9;
    }

    public override void Cleanup()
    {
        _staging?.Dispose(); _gpu?.Dispose();
        base.Cleanup();
    }
}
