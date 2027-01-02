using System.Diagnostics;
using SharpGen.Runtime;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Volt.Gpu;

public sealed record GpuAdapterInfo(int Index, string Name, long DedicatedBytes, long SharedBytes, uint VendorId, bool Integrated);

/// <summary>
/// A Direct3D 11 compute device on one hardware adapter. Every dispatch is kept short (well under the 2 s
/// Windows GPU timeout), so a slow card is never reset by the driver watchdog.
/// </summary>
public sealed class GpuDevice : IDisposable
{
    private readonly ID3D11Query _event;
    private readonly Dictionary<string, ID3D11ComputeShader> _shaders = [];
    private readonly IDXGIAdapter1 _adapter;

    private GpuDevice(IDXGIAdapter1 adapter, ID3D11Device device, ID3D11DeviceContext context, GpuAdapterInfo info)
    {
        _adapter = adapter;
        Device = device;
        Context = context;
        Info = info;
        _event = device.CreateQuery(new QueryDescription(QueryType.Event));
    }

    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }
    public GpuAdapterInfo Info { get; }

    /// <summary>The adapter that computes on the processor; only for tests.</summary>
    internal static GpuAdapterInfo? SoftwareAdapter()
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
            using (adapter)
                if ((adapter.Description1.Flags & AdapterFlags.Software) != 0) return new((int)i, adapter.Description1.Description, 0, 0, adapter.Description1.VendorId, true);
        return null;
    }

    /// <summary>Hardware adapters, discrete first. The Microsoft Basic Render Driver is skipped.</summary>
    public static List<GpuAdapterInfo> Enumerate()
    {
        var list = new List<GpuAdapterInfo>();
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
        {
            using (adapter)
            {
                var d = adapter.Description1;
                if ((d.Flags & AdapterFlags.Software) != 0 || d.VendorId == 0x1414) continue;
                // Integrated GPUs share system memory and report little or no dedicated VRAM.
                long dedicated = (long)(ulong)(nuint)d.DedicatedVideoMemory, shared = (long)(ulong)(nuint)d.SharedSystemMemory;
                bool integrated = dedicated < 512L << 20;
                list.Add(new GpuAdapterInfo((int)i, d.Description.Trim(), dedicated, shared, d.VendorId, integrated));
            }
        }
        return list.OrderBy(a => a.Integrated).ThenByDescending(a => a.DedicatedBytes).ToList();
    }

    public static GpuDevice Create(GpuAdapterInfo info) => Create(info, 0);

    /// <param name="level">Only this feature level; 0 = the best of those Volt uses. For tests.</param>
    internal static GpuDevice Create(GpuAdapterInfo info, int level)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        factory.EnumAdapters1((uint)info.Index, out var adapter).CheckError();
        D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.None,
            level == 0 ? [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0] : [(FeatureLevel)level], out ID3D11Device device, out ID3D11DeviceContext context).CheckError();
        return new GpuDevice(adapter, device, context, info);
    }

    /// <summary>Free video memory the OS budget allows this process to use, or the dedicated size if unknown.</summary>
    public long AvailableVideoMemory()
    {
        try
        {
            using var a3 = _adapter.QueryInterfaceOrNull<IDXGIAdapter3>();
            if (a3 is not null)
            {
                var info = a3.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local);
                return (long)Math.Max(0, (long)info.Budget - (long)info.CurrentUsage);
            }
        }
        catch (SharpGenException)
        {
            // fall through
        }
        return Info.DedicatedBytes;
    }

    /// <summary>What Volt has in the memory of the PC for this card at this moment; null when Windows does not tell.</summary>
    public long? InPc()
    {
        try { using var a3 = _adapter.QueryInterfaceOrNull<IDXGIAdapter3>(); return a3 is null ? null : (long)a3.QueryVideoMemoryInfo(0, MemorySegmentGroup.NonLocal).CurrentUsage; }
        catch (SharpGenException) { return null; }
    }

    public ID3D11ComputeShader Shader(string name, string hlsl)
    {
        if (_shaders.TryGetValue(name, out var cached)) return cached;
        var bytecode = Compiler.Compile(hlsl, "main", name + ".hlsl", "cs_5_0", ShaderFlags.OptimizationLevel3, EffectFlags.None);
        var shader = Device.CreateComputeShader(bytecode.Span);
        _shaders[name] = shader;
        return shader;
    }

    public ID3D11Buffer StructuredBuffer(long bytes, int stride, bool uav = true) =>
        Device.CreateBuffer(new BufferDescription((uint)bytes, uav ? BindFlags.UnorderedAccess | BindFlags.ShaderResource : BindFlags.ShaderResource,
            ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, (uint)stride));

    public ID3D11UnorderedAccessView Uav(ID3D11Buffer buffer) => Device.CreateUnorderedAccessView(buffer, null);

    public ID3D11Buffer Staging(long bytes, bool read) =>
        Device.CreateBuffer(new BufferDescription((uint)bytes, BindFlags.None, ResourceUsage.Staging,
            read ? CpuAccessFlags.Read : CpuAccessFlags.Write, ResourceOptionFlags.None, 0));

    public ID3D11Buffer Constants<T>(T value) where T : unmanaged =>
        Device.CreateBuffer(in value, new BufferDescription((uint)((System.Runtime.CompilerServices.Unsafe.SizeOf<T>() + 15) / 16 * 16),
            BindFlags.ConstantBuffer, ResourceUsage.Default));

    /// <summary>Blocks until the GPU has finished all submitted work.</summary>
    public void WaitIdle(CancellationToken cancellation = default)
    {
        Context.End(_event);
        Context.Flush();
        var sw = Stopwatch.StartNew();
        while (!Context.IsDataAvailable(_event))
        {
            if (sw.ElapsedMilliseconds > 10_000) throw new TimeoutException("The GPU did not finish its work within 10 s.");
            if (sw.ElapsedMilliseconds > 2) Thread.Sleep(0);
        }
    }

    /// <summary>Reads back a small buffer of uints.</summary>
    public uint[] Read(ID3D11Buffer buffer, int count)
    {
        // Both buffers must have the same size: Direct3D silently ignores CopyResource otherwise and the result stays zero.
        using var staging = Staging(buffer.Description.ByteWidth, read: true);
        Context.CopyResource(staging, buffer);
        var map = Context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        var result = new uint[count];
        unsafe { new ReadOnlySpan<uint>((void*)map.DataPointer, count).CopyTo(result); }
        Context.Unmap(staging, 0);
        return result;
    }

    /// <summary>Copies from the card into memory of the PC. Both buffers have the same size.</summary>
    public unsafe void ReadInto(ID3D11Buffer staging, Span<uint> target)
    {
        var map = Context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        new ReadOnlySpan<uint>((void*)map.DataPointer, target.Length).CopyTo(target);
        Context.Unmap(staging, 0);
    }

    public void Dispose()
    {
        foreach (var s in _shaders.Values) s.Dispose();
        _shaders.Clear();
        _event.Dispose();
        Context.ClearState();
        Context.Flush();
        Context.Dispose();
        Device.Dispose();
        _adapter.Dispose();
    }
}
