using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Volt.Gpu;

/// <summary>Graphics features that matter for games and are visible to Windows without vendor tools.</summary>
public static class GpuFeatures
{
    /// <summary>
    /// Resizable BAR (AMD Smart Access Memory): the CPU can map all video memory. Windows 11 reports it through
    /// D3D12 as "GPU upload heap supported". Returns null when D3D12 or the flag is not available (older Windows or
    /// driver), so "off" is never claimed without evidence.
    /// </summary>
    public static bool? ResizableBar(GpuAdapterInfo adapter)
    {
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            if (factory.EnumAdapters1((uint)adapter.Index, out var dxgiAdapter).Failure) return null;
            using (dxgiAdapter)
            {
                if (D3D12.D3D12CreateDevice(dxgiAdapter, FeatureLevel.Level_11_0, out ID3D12Device? device).Failure || device is null) return null;
                using (device)
                {
                    var options = new FeatureDataD3D12Options16();
                    return device.CheckFeatureSupport(Vortice.Direct3D12.Feature.Options16, ref options) ? options.GPUUploadHeapSupported : null;
                }
            }
        }
        catch (Exception) { return null; }
    }
}
