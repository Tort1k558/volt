namespace Volt.Core.Model;

/// <summary>
/// Hardware and software configuration captured at start and on request.
/// By design it holds no serial numbers, MAC/IP addresses, computer or user names.
/// </summary>
public sealed class ConfigSnapshot
{
    public DateTime TakenUtc { get; set; }
    public OsInfo Os { get; set; } = new();
    public CpuInfo Cpu { get; set; } = new();
    public BoardInfo Board { get; set; } = new();
    public List<RamModule> RamModules { get; set; } = [];
    public long RamTotalBytes { get; set; }
    public List<GpuInfo> Gpus { get; set; } = [];
    public List<DiskInfo> Disks { get; set; } = [];
    public RunConditions Conditions { get; set; } = new();
    /// <summary>Device drivers at the time of the snapshot ("device|provider|version"), for comparing two runs.</summary>
    public List<string> Drivers { get; set; } = [];

    /// <summary>The graphics card for games; laptops list the one inside the processor as well.</summary>
    public GpuInfo? LargestGpu() => Gpus.MaxBy(g => g.DedicatedMemoryBytes);

    /// <summary>The same PC under the conditions of this moment.</summary>
    public ConfigSnapshot With(RunConditions conditions) => new()
    {
        TakenUtc = TakenUtc, Os = Os, Cpu = Cpu, Board = Board, RamModules = RamModules, RamTotalBytes = RamTotalBytes, Gpus = Gpus, Disks = Disks, Drivers = Drivers, Conditions = conditions,
    };
}

public sealed class OsInfo
{
    public string Name { get; set; } = "";
    public string DisplayVersion { get; set; } = "";
    public string Build { get; set; } = "";
    public string Architecture { get; set; } = "";
}

public sealed class CpuInfo
{
    public string Name { get; set; } = "";
    public int Cores { get; set; }
    public int Threads { get; set; }
    public int BaseMhz { get; set; }
}

public sealed class BoardInfo
{
    public string Manufacturer { get; set; } = "";
    public string Product { get; set; } = "";
    public string BiosVersion { get; set; } = "";
    public string BiosDate { get; set; } = "";
}

public sealed class RamModule
{
    public string Slot { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string PartNumber { get; set; } = "";
    public long CapacityBytes { get; set; }
    /// <summary>Configured speed in MT/s as reported by SMBIOS; 0 when unknown.</summary>
    public int ConfiguredSpeed { get; set; }
}

public sealed class GpuInfo
{
    public string Name { get; set; } = "";
    public string DriverVersion { get; set; } = "";
    public string DriverDate { get; set; } = "";
    public long DedicatedMemoryBytes { get; set; }
}

public sealed class DiskInfo
{
    public string Model { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Interface { get; set; } = "";
    public string MediaType { get; set; } = "";
}

/// <summary>Conditions that change results without changing hardware. Compared between two sessions.</summary>
public sealed class RunConditions
{
    public string PowerPlan { get; set; } = "";
    /// <summary>true = mains, false = battery, null = unknown.</summary>
    public bool? OnAcPower { get; set; }
    public int DisplayWidth { get; set; }
    public int DisplayHeight { get; set; }
    public int DisplayRefreshHz { get; set; }
    public bool Elevated { get; set; }
    /// <summary>Whether the PawnIO kernel driver was usable; without it CPU temperature, power and fans are unavailable.</summary>
    public bool KernelDriverAvailable { get; set; }
}
