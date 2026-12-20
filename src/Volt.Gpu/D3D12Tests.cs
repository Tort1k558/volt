using System.Diagnostics;
using Volt.Bench;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Volt.Gpu;

/// <summary>
/// The same FP32 multiply-add workload as <c>gpu.fp32</c>, submitted through Direct3D 12 compute queues. Comparing the
/// two shows how much the D3D12 path and driver differ from D3D11 on this card; skipped if D3D12 is not available.
/// </summary>
internal sealed class D3D12FmaTest(GpuAdapterInfo adapter) : BenchTest
{
    private const uint Groups = 8192, Iterations = 2048;
    private ID3D12Device? _device;
    private ID3D12CommandQueue? _queue;
    private ID3D12CommandAllocator? _allocator;
    private ID3D12GraphicsCommandList? _list;
    private ID3D12RootSignature? _root;
    private ID3D12PipelineState? _pso;
    private ID3D12Resource? _buffer;
    private ID3D12Fence? _fence;
    private ulong _fenceValue;

    public override string Id => "gpu.d3d12.fp32";
    public override BenchCategory Category => BenchCategory.Gpu;
    public override string Unit => "GFLOPS";

    public override void Prepare(BenchContext context)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        factory.EnumAdapters1((uint)adapter.Index, out var dxgiAdapter).CheckError();
        using (dxgiAdapter)
            D3D12.D3D12CreateDevice(dxgiAdapter, FeatureLevel.Level_11_0, out _device).CheckError();
        var device = _device!;
        _queue = device.CreateCommandQueue(new CommandQueueDescription(CommandListType.Compute));
        _allocator = device.CreateCommandAllocator(CommandListType.Compute);

        // Root signature: u0 as a root UAV, b0 as four root constants (Iter, Seed, padding).
        var parameters = new[]
        {
            new RootParameter1(RootParameterType.UnorderedAccessView, new RootDescriptor1(0, 0, RootDescriptorFlags.None), ShaderVisibility.All),
            new RootParameter1(new RootConstants(0, 0, 4), ShaderVisibility.All),
        };
        _root = device.CreateRootSignature(new VersionedRootSignatureDescription(new RootSignatureDescription1(RootSignatureFlags.None, parameters, [])));
        var bytecode = Compiler.Compile(Shaders.Fma, "main", "fma12.hlsl", "cs_5_0", ShaderFlags.OptimizationLevel3, EffectFlags.None);
        _pso = device.CreateComputePipelineState(new ComputePipelineStateDescription { RootSignature = _root, ComputeShader = bytecode });
        _buffer = device.CreateCommittedResource(new HeapProperties(HeapType.Default), HeapFlags.None,
            ResourceDescription.Buffer(Groups * Shaders.Group * 4UL, ResourceFlags.AllowUnorderedAccess), ResourceStates.UnorderedAccess);
        _list = device.CreateCommandList<ID3D12GraphicsCommandList>(0, CommandListType.Compute, _allocator, _pso);
        _list.Close();
        _fence = device.CreateFence(0, FenceFlags.None);
    }

    private void WaitIdle(CancellationToken cancellation)
    {
        _queue!.Signal(_fence!, ++_fenceValue).CheckError();
        var sw = Stopwatch.StartNew();
        while (_fence!.CompletedValue < _fenceValue)
        {
            if (sw.ElapsedMilliseconds > 10_000) throw new TimeoutException("The GPU did not finish its work within 10 s.");
            cancellation.ThrowIfCancellationRequested();
            Thread.Sleep(0);
        }
    }

    public override double Measure(BenchContext context)
    {
        uint[] constants = [Iterations, BitConverter.SingleToUInt32Bits(0.5f), 0, 0];
        const int dispatches = 8;
        double flopPerBatch = dispatches * (double)Groups * Shaders.Group * Iterations * 16;
        WaitIdle(context.Cancellation);
        double flop = 0;
        var sw = Stopwatch.StartNew();
        do
        {
            _allocator!.Reset();
            _list!.Reset(_allocator, _pso);
            _list.SetComputeRootSignature(_root);
            _list.SetComputeRootUnorderedAccessView(0, _buffer!.GPUVirtualAddress);
            _list.SetComputeRoot32BitConstants<uint>(1, constants.AsSpan(), 0);
            for (int i = 0; i < dispatches; i++) _list.Dispatch(Groups, 1, 1);
            _list.Close();
            _queue!.ExecuteCommandList(_list);
            WaitIdle(context.Cancellation);
            flop += flopPerBatch;
        } while (sw.Elapsed.TotalSeconds < context.RunSeconds);
        return flop / sw.Elapsed.TotalSeconds / 1e9;
    }

    public override void Cleanup()
    {
        _fence?.Dispose(); _list?.Dispose(); _buffer?.Dispose(); _pso?.Dispose(); _root?.Dispose();
        _allocator?.Dispose(); _queue?.Dispose(); _device?.Dispose();
        _fence = null; _list = null; _buffer = null; _pso = null; _root = null; _allocator = null; _queue = null; _device = null;
    }
}
