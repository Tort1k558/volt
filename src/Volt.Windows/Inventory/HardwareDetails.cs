using System.Globalization;
using System.Management;
using System.Runtime.Intrinsics.X86;
using Microsoft.Win32;
using Volt.Core.Localization;

namespace Volt.Windows.Inventory;

public sealed record HardwareFact(string Section, string Label, string Value);
public sealed record MemorySlot(string Name, long Bytes, int Speed);

/// <summary>Read-only inventory. Instance IDs are join keys only and never go into the report.</summary>
public sealed partial class HardwareDetails(Localizer loc)
{
    public List<HardwareFact> Facts { get; } = [];
    public List<MemorySlot> Slots { get; } = [];
    public int SlotCount { get; private set; }

    private string T(string key) => loc["hw." + key];

    private void Add(string section, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) Facts.Add(new(section, name, value.Trim()));
    }

    public static HardwareDetails Read(Localizer loc)
    {
        // Windows answers each of these questions slowly and without needing the processor, so they are asked at the same time.
        // Every part has its own list; joined in this order the result is the same as one after the other.
        var parts = Parts.Select(read => Task.Run(() =>
        {
            var part = new HardwareDetails(loc);
            try { read(part); }
            catch (Exception e) when (IsProviderError(e)) { System.Diagnostics.Debug.WriteLine(e.GetType().Name); }
            return part;
        })).ToArray();
        var result = new HardwareDetails(loc);
        foreach (var part in parts)
        {
            var p = part.GetAwaiter().GetResult();
            result.Facts.AddRange(p.Facts);
            result.Slots.AddRange(p.Slots);
            result.SlotCount += p.SlotCount;
        }
        return result;
    }

    internal static readonly Action<HardwareDetails>[] Parts = [d => d.Processor(), d => d.Topology(), d => d.Board(), d => d.Memory(), d => d.Graphics(),
        d => d.Storage(), d => d.Monitors(), d => d.Network(), d => d.Audio(), d => d.Usb(), d => d.Windows()];

    private static bool IsProviderError(Exception e) => e is ManagementException or UnauthorizedAccessException
        or System.Runtime.InteropServices.COMException or System.Security.SecurityException or IOException
        or System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException or TimeoutException;

    /// <summary>
    /// Soon after a start Windows may need longer than four seconds for its first answers. Taking that for "nothing there" left
    /// two thirds of the page out on a server that had just been started, so whoever stays silent is asked once more, with patience.
    /// </summary>
    private static void Query(string query, Action<ManagementBaseObject> visit, string scope = @"\\.\root\cimv2")
    {
        bool any = false;
        foreach (int patience in new[] { 4, 25 })
            try
            {
                using var search = new ManagementObjectSearcher(scope, query,
                    new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(patience), Rewindable = false });
                using var items = search.Get();
                foreach (ManagementBaseObject item in items)
                {
                    any = true;
                    using (item) visit(item);
                }
                return;
            }
            catch (ManagementException e) when (e.ErrorCode == ManagementStatus.Timedout && !any) { /* once more; what has begun is not told twice */ }
            catch (Exception e) when (IsProviderError(e)) { System.Diagnostics.Debug.WriteLine(e.GetType().Name); return; }
    }

    private static bool Elevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    private static string Text(ManagementBaseObject item, string key) => item[key]?.ToString()?.Trim() ?? "";
    private static long Number(ManagementBaseObject item, string key) =>
        long.TryParse(Text(item, key), CultureInfo.InvariantCulture, out var value) ? value : 0;

    private void Processor()
    {
        if (X86Base.IsSupported)
        {
            int id = X86Base.CpuId(1, 0).Eax;
            int family = (id >> 8) & 15, model = (id >> 4) & 15;
            if (family is 6 or 15) model |= (id >> 12) & 0xF0;
            if (family == 15) family += (id >> 20) & 255;
            Add("cpu", "CPUID", $"Family {family} · Model {model} · Stepping {id & 15}");
        }
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        if (key?.GetValue("Update Revision") is byte[] { Length: 4 or 8 } raw)
        {
            ulong revision = raw.Length == 4 ? BitConverter.ToUInt32(raw) : BitConverter.ToUInt64(raw);
            if (revision != 0) Add("cpu", T("microcode"), $"0x{(revision % (1UL << 32) == 0 ? revision >> 32 : revision):X}");
        }
    }

    private void Board()
    {
        Query("SELECT Version FROM Win32_BaseBoard", o => Add("board", T("revision"), Text(o, "Version")));
        Query("SELECT SMBIOSMajorVersion, SMBIOSMinorVersion, Manufacturer FROM Win32_BIOS", o =>
        {
            Add("board", "BIOS", Text(o, "Manufacturer"));
            if (Number(o, "SMBIOSMajorVersion") > 0)
                Add("board", "SMBIOS", $"{o["SMBIOSMajorVersion"]}.{o["SMBIOSMinorVersion"]}");
        });
        Query("SELECT SlotDesignation, CurrentUsage FROM Win32_SystemSlot", o =>
            Add("board", T("slot") + " · " + Text(o, "SlotDesignation"),
                T(Number(o, "CurrentUsage") switch { 3 => "free", 4 => "occupied", _ => "unknown" })));
        // Without administrator rights Windows refuses this namespace only after ~5 s; do not ask in vain.
        if (!Elevated()) return;
        Query("SELECT SpecVersion, ManufacturerVersion FROM Win32_Tpm", o =>
            Add("security", "TPM", $"{Text(o, "SpecVersion")} · {Text(o, "ManufacturerVersion")}"),
            @"\\.\root\CIMV2\Security\MicrosoftTpm");
    }

    private void Memory()
    {
        Query("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray WHERE Use=3", o =>
        {
            if (Number(o, "MemoryDevices") is > 0 and <= 256) SlotCount += (int)Number(o, "MemoryDevices");
        });
        Query("SELECT DeviceLocator, Capacity, ConfiguredClockSpeed, SMBIOSMemoryType, Attributes, ConfiguredVoltage, DataWidth, PartNumber FROM Win32_PhysicalMemory", o =>
        {
            string slot = Text(o, "DeviceLocator");
            if (slot.Length == 0) slot = $"{T("module")} {Slots.Count + 1}";
            int speed = (int)Number(o, "ConfiguredClockSpeed");
            Slots.Add(new(slot, Number(o, "Capacity"), speed));
            var parts = new List<string>();
            string? type = Number(o, "SMBIOSMemoryType") switch
            {
                24 => "DDR3", 26 => "DDR4", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5", _ => null
            };
            if (type != null) parts.Add(type);
            long ranks = Number(o, "Attributes") & 15;
            if (ranks is > 0 and < 15) parts.Add($"{T("ranks")}: {ranks}");
            long mv = Number(o, "ConfiguredVoltage");
            if (mv is > 0 and < 5000) parts.Add($"{mv} mV");
            long width = Number(o, "DataWidth");
            if (width is > 0 and < 65535) parts.Add($"{width} bit");
            Add("ram", slot, string.Join(" · ", parts));
            var (rated, _) = MemoryModules.RatedSpeed(Text(o, "PartNumber"));
            if (rated > 0 && speed > 0)
                Add("ram", slot + " · MT/s", $"{T("rated")}: {rated} · {T("configured")}: {speed} ({speed - rated:+0;-0;0})");
        });
        if (SlotCount >= Slots.Count && SlotCount > 0) Add("ram", T("slots"), $"{Slots.Count} / {SlotCount}");
        if (Slots.Count > 0) Add("ram", T("note"), T("ramNote"));
    }

    private void Graphics()
    {
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Query("SELECT Name, VideoProcessor, PNPDeviceID FROM Win32_VideoController", o =>
        {
            string name = Text(o, "Name");
            active.Add(name);
            Add("gpu", name, Text(o, "VideoProcessor"));
            string id = Text(o, "PNPDeviceID");
            if (!id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)) return;
            if (PciLink.Read(id) is not { } link) return;
            string label = link.BehindInternalSwitch ? T("internal") : T("link");
            Add("gpu", label, $"{PciLinkInfo.Generation(link.CurrentSpeed)} ×{link.CurrentWidth} / {PciLinkInfo.Generation(link.MaxSpeed)} ×{link.MaxWidth}");
        });
        using var display = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        if (display == null) return;
        foreach (var sub in display.GetSubKeyNames().Where(s => s.Length == 4 && s.All(char.IsAsciiDigit)))
        {
            using var card = display.OpenSubKey(sub);
            if (card?.GetValue("DriverDesc") is not string name || !active.Contains(name)) continue;
            Add("gpu", "VBIOS \u00b7 " + name, DecodeFirmware(card.GetValue("HardwareInformation.BiosString")));
        }
    }

    internal static string? DecodeFirmware(object? data)
    {
        string? value = data switch
        {
            string s => s,
            byte[] { Length: > 1 and <= 512 } b when b[1] == 0 => System.Text.Encoding.Unicode.GetString(b),
            byte[] { Length: > 0 and <= 256 } b => System.Text.Encoding.ASCII.GetString(b),
            _ => null
        };
        value = value?.TrimEnd('\0').Trim();
        return value is { Length: > 0 and <= 128 } && value.All(c => c is >= ' ' and <= '~' && c != '?') ? value : null;
    }

    private void Storage()
    {
        Query("SELECT FriendlyName, FirmwareVersion, LogicalSectorSize, PhysicalSectorSize FROM MSFT_PhysicalDisk", o =>
        {
            string name = Text(o, "FriendlyName");
            Add("storage", name + " · FW", Text(o, "FirmwareVersion"));
            if (Number(o, "LogicalSectorSize") > 0 && Number(o, "PhysicalSectorSize") > 0)
                Add("storage", name, $"{T("sector")}: {o["LogicalSectorSize"]} / {o["PhysicalSectorSize"]} B");
        }, @"\\.\root\Microsoft\Windows\Storage");
        Query("SELECT Name, PNPDeviceID FROM Win32_SCSIController", o =>
        {
            string id = Text(o, "PNPDeviceID");
            if (id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) && PciLink.Read(id) is { } p)
                Add("storage", Text(o, "Name"), $"{PciLinkInfo.Generation(p.CurrentSpeed)} ×{p.CurrentWidth} / {PciLinkInfo.Generation(p.MaxSpeed)} ×{p.MaxWidth}");
        });
    }
}
