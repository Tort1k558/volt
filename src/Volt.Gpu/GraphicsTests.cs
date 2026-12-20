using Volt.Bench;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Volt.Gpu;

/// <summary>Shaders for the rasterisation tests. Geometry is generated from SV_VertexID, so no vertex buffers are needed.</summary>
internal static class GraphicsShaders
{
    /// <summary>One triangle that covers the whole target.</summary>
    public const string FullScreenVs = """
        float4 main(uint id : SV_VertexID) : SV_Position
        {
            float2 uv = float2((id << 1) & 2, id & 2);
            return float4(uv * float2(2, -2) + float2(-1, 1), 0.5, 1);
        }
        """;

    /// <summary>Many small triangles in a grid: about 8 pixels each, so the test measures geometry, not pixels.</summary>
    public const string SmallTrianglesVs = """
        float4 main(uint id : SV_VertexID) : SV_Position
        {
            uint tri = id / 3, corner = id % 3;
            uint cols = 1024;
            float2 cell = float2(tri % cols, (tri / cols) % 1024) / 1024.0;
            float2 offset = corner == 0 ? float2(0, 0) : corner == 1 ? float2(4.0 / 4096, 0) : float2(0, 4.0 / 4096);
            float2 p = cell + offset;
            return float4(p * float2(2, -2) + float2(-1, 1), 0.5, 1);
        }
        """;

    /// <summary>Cheap colour so the test is limited by the raster/output units, not by shading.</summary>
    public const string ColorPs = """
        float4 main(float4 pos : SV_Position) : SV_Target { return float4(frac(pos.x * 0.001), frac(pos.y * 0.001), 0.5, 1); }
        """;
}

/// <summary>Shared render target and pipeline objects for the rasterisation tests.</summary>
internal abstract class GraphicsTestBase(GpuBench.SharedDevice shared) : BenchTest
{
    protected const int Size = 4096;
    protected GpuDevice Gpu = null!;
    protected ID3D11Texture2D? Target;
    protected ID3D11RenderTargetView? Rtv;
    protected ID3D11PixelShader? Ps;
    protected ID3D11BlendState? Opaque;

    public override BenchCategory Category => BenchCategory.Gpu;

    public override void Prepare(BenchContext context)
    {
        Gpu = shared.Acquire();
        var d = Gpu.Device;
        Target = d.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, Size, Size, 1, 1, BindFlags.RenderTarget));
        Rtv = d.CreateRenderTargetView(Target);
        Ps = d.CreatePixelShader(Compiler.Compile(GraphicsShaders.ColorPs, "main", "ps.hlsl", "ps_5_0", ShaderFlags.OptimizationLevel3, EffectFlags.None).Span);
        Opaque = d.CreateBlendState(BlendDescription.Opaque);
    }

    protected ID3D11VertexShader CompileVs(string source, string name) =>
        Gpu.Device.CreateVertexShader(Compiler.Compile(source, "main", name, "vs_5_0", ShaderFlags.OptimizationLevel3, EffectFlags.None).Span);

    protected void Bind(ID3D11VertexShader vs)
    {
        var ctx = Gpu.Context;
        ctx.ClearState();
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(vs);
        ctx.PSSetShader(Ps);
        ctx.RSSetViewport(new Viewport(0, 0, Size, Size));
        ctx.OMSetRenderTargets(Rtv!);
        ctx.OMSetBlendState(Opaque);
        ctx.ClearRenderTargetView(Rtv!, new Color4(0, 0, 0, 1));
    }

    protected double Timed(double seconds, Func<double> batch, CancellationToken cancellation)
    {
        Gpu.WaitIdle();
        double units = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            units += batch();
            Gpu.WaitIdle(cancellation);
            cancellation.ThrowIfCancellationRequested();
        } while (sw.Elapsed.TotalSeconds < seconds);
        return units / sw.Elapsed.TotalSeconds;
    }

    public override void Cleanup()
    {
        Gpu.Context.ClearState();
        Opaque?.Dispose(); Ps?.Dispose(); Rtv?.Dispose(); Target?.Dispose();
        shared.Release();
    }
}

/// <summary>Pixel fill rate: full-screen triangles into a 4096×4096 RGBA8 target, opaque writes.</summary>
internal sealed class GpuFillRateTest(GpuBench.SharedDevice shared) : GraphicsTestBase(shared)
{
    private ID3D11VertexShader? _vs;
    public override string Id => "gpu.fill";
    /// <summary>Billions of pixels written per second.</summary>
    public override string Unit => "GPix/s";

    public override void Prepare(BenchContext context)
    {
        base.Prepare(context);
        _vs = CompileVs(GraphicsShaders.FullScreenVs, "fs.hlsl");
    }

    public override double Measure(BenchContext context)
    {
        Bind(_vs!);
        const int draws = 256;
        return Timed(context.RunSeconds, () =>
        {
            for (int i = 0; i < draws; i++) Gpu.Context.Draw(3, 0);
            return (double)draws * Size * Size;
        }, context.Cancellation) / 1e9;
    }

    public override void Cleanup() { _vs?.Dispose(); base.Cleanup(); }
}

/// <summary>Geometry throughput: 1 million small triangles per draw, generated in the vertex shader.</summary>
internal sealed class GpuTriangleTest(GpuBench.SharedDevice shared) : GraphicsTestBase(shared)
{
    private ID3D11VertexShader? _vs;
    public override string Id => "gpu.tris";
    /// <summary>Billions of triangles per second.</summary>
    public override string Unit => "GTri/s";

    public override void Prepare(BenchContext context)
    {
        base.Prepare(context);
        _vs = CompileVs(GraphicsShaders.SmallTrianglesVs, "tris.hlsl");
    }

    public override double Measure(BenchContext context)
    {
        Bind(_vs!);
        const uint triangles = 1u << 20;
        const int draws = 8;
        return Timed(context.RunSeconds, () =>
        {
            for (int i = 0; i < draws; i++) Gpu.Context.Draw(triangles * 3, 0);
            return (double)draws * triangles;
        }, context.Cancellation) / 1e9;
    }

    public override void Cleanup() { _vs?.Dispose(); base.Cleanup(); }
}
