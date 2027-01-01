using Volt.Core.Model;
using Volt.Gpu;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed partial class SystemViewModel
{
    private static void AddDriverValues(InfoSection gpu, IReadOnlyList<GpuAdapterInfo> adapters)
    {
        if (adapters.Any(a => a.VendorId == 0x10DE))
        {
            foreach (var card in NvidiaTelemetry.Read())
            {
                gpu.Add("NVML", card.Name, "hw.detail");
                if (card.LimitMilliwatts is { } mw) gpu.Add(Loc.T("hw.powerLimit"), Loc.Said($"{mw / 1000d:0.##} W"), "hw.detail");
                if (card.DefaultMilliwatts is { } def) gpu.Add("Default", Loc.Said($"{def / 1000d:0.##} W"), "hw.detail");
                if (card.BusBits is { } bits) gpu.Add(Loc.T("hw.bus"), Loc.Said($"{bits} bit"), "hw.detail");
                gpu.Add(Loc.T("hw.limits"), card.Events, "hw.detail");
            }
        }
        if (!adapters.Any(a => a.VendorId == 0x1002) || AmdTuning.Shared?.Read() is not { } amd) return;
        gpu.Add("ADLX", amd.GpuName, "hw.detail");
        if (amd.PowerLimit is int limit) gpu.Add(Loc.T("hw.powerOffset"), $"{limit:+0;-0;0} %", "hw.detail");
        if (amd.MaxClock > 0) gpu.Add(Loc.T("hw.clockLimit"), Loc.Said($"{amd.MaxClock} MHz"), "hw.detail");
        if (amd.VramClock > 0) gpu.Add(Loc.T("hw.clockMem"), Loc.Said($"{amd.VramClock} MHz"), "hw.detail");
        if (amd.Voltage > 0) gpu.Add(Loc.T("hw.voltage"), Loc.Said($"{amd.Voltage} mV"), "hw.detail");
    }

    private static void AddReference(Dictionary<string, InfoSection> map, ConfigSnapshot snap)
    {
        var catalog = ReferenceCatalog.Default.Value;
        void Describe(string section, string name, long vram = 0)
        {
            var target = map[section];
            var spec = catalog.Find(section, name, vram);
            const string group = "hw.reference";
            if (spec == null)
            {
                target.Add(name, Loc.T("hw.nomatch"), group);
                return;
            }

            void Field(string key, string label, string suffix = "")
            {
                if (spec.TryGetValue(key, out string? value)) target.Add(label, value + suffix, group);
            }

            Field("name", Loc.T("hw.model"));
            if (section == "cpu")
            {
                Field("code", Loc.T("hw.code"));
                Field("process", Loc.T("hw.process"));
                Field("socket", Loc.T("system.socket"));
                Field("base", Loc.T("hw.base"));
                Field("boost", Loc.T("hw.boost"));
                Field("tdp", "TDP");
                Field("pbp", "Processor Base Power");
                Field("mtp", "Maximum Turbo Power");
                Field("memory", Loc.T("hw.memory"));
                Field("channels", Loc.T("hw.channels"));
                Field("pcie", "PCIe");
                Field("graphics", "iGPU");
                target.Add(Loc.T("hw.source"), "cpu-spec-dataset · " + spec["vendor"], group);
            }
            else
            {
                Field("architecture", Loc.T("hw.arch"));
                Field("gpuName", Loc.T("hw.code"));
                Field("processSize", Loc.T("hw.process"), Loc.Unit(" nm"));
                Field("shaders", "Shaders");
                Field("tmus", "TMU");
                Field("rops", "ROP");
                Field("rtCores", "RT");
                Field("baseClock", Loc.T("hw.base"), Loc.Unit(" MHz"));
                Field("boostClock", Loc.T("hw.boost"), Loc.Unit(" MHz"));
                Field("memoryClock", Loc.T("hw.clockMem"), Loc.Unit(" MHz"));
                Field("memoryType", Loc.T("hw.memoryType"));
                Field("memorySize", Loc.T("system.vram"), " " + Volt.Core.Localization.ValueFormatter.Unit("GB", Loc.Instance.Localizer.Culture));
                Field("memoryBus", Loc.T("hw.bus"), Loc.Unit(" bit"));
                Field("memoryBandwidth", Loc.T("hw.bandwidth"), Loc.Unit(" GB/s"));
                Field("tdp", "TDP", Loc.Unit(" W"));
                Field("busInterface", "PCIe");
                Field("directX", "DirectX");
                Field("vulkan", "Vulkan");
                Field("openGL", "OpenGL");
                target.Add(Loc.T("hw.source"), "RightNow GPU Database", group);
            }
        }
        Describe("cpu", snap.Cpu.Name);
        foreach (var adapter in snap.Gpus) Describe("gpu", adapter.Name, adapter.DedicatedMemoryBytes);
        map["board"].Add(Loc.T("hw.mark"), ReferenceCatalog.ChipsetMark(snap.Board.Product), "hw.reference");
    }
}
