using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Volt.Core.Model;
using Volt.Windows.Interop;
using Volt.Windows.Sources;

namespace Volt.Windows.Inventory;

/// <summary>
/// Reads the hardware and software configuration through CIM/SMBIOS and the registry.
/// Serial numbers, MAC/IP addresses, computer and user names are never queried.
/// </summary>
public static class InventoryService
{
    public static ConfigSnapshot Capture(bool kernelDriverAvailable, bool includeDrivers = false)
    {
        var snapshot = new ConfigSnapshot { TakenUtc = DateTime.UtcNow };
        Try(() => snapshot.Os = ReadOs());
        Try(() => snapshot.Cpu = ReadCpu());
        Try(() => snapshot.Board = ReadBoard());
        Try(() => snapshot.RamModules = ReadRam());
        Try(() => snapshot.Gpus = ReadGpus());
        Try(() => snapshot.Disks = ReadDisks());
        snapshot.RamTotalBytes = snapshot.RamModules.Sum(m => m.CapacityBytes);
        if (snapshot.RamTotalBytes == 0) Try(() => snapshot.RamTotalBytes = ReadPhysicalMemory());
        Try(() => snapshot.Conditions = ReadConditions(kernelDriverAvailable));
        if (includeDrivers)
            Try(() => snapshot.Drivers = DriverInventory.Read().Where(d => d.Version.Length > 0)
                .Select(d => $"{d.Device}|{d.Provider}|{d.Version}").Distinct().Order(StringComparer.Ordinal).ToList());
        return snapshot;
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception) { /* a missing section is shown as unavailable, the rest of the snapshot stays valid */ }
    }

    private static IEnumerable<ManagementBaseObject> Query(string wql, string scope = @"\\.\root\cimv2")
    {
        using var searcher = new ManagementObjectSearcher(scope, wql);
        using var collection = searcher.Get();
        foreach (ManagementBaseObject item in collection) yield return item;
    }

    private static string Text(ManagementBaseObject item, string property) =>
        System.Text.RegularExpressions.Regex.Replace((item[property]?.ToString() ?? "").Trim(), @"\s+", " ");

    private static long Number(ManagementBaseObject item, string property)
    {
        try { return item[property] is null ? 0 : Convert.ToInt64(item[property], CultureInfo.InvariantCulture); }
        catch (Exception) { return 0; }
    }

    private static string Date(ManagementBaseObject item, string property)
    {
        try
        {
            string raw = item[property]?.ToString() ?? "";
            return raw.Length >= 8 ? ManagementDateTimeConverter.ToDateTime(raw).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static OsInfo ReadOs()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        string product = key?.GetValue("ProductName") as string ?? "Windows";
        string build = key?.GetValue("CurrentBuild") as string ?? Environment.OSVersion.Version.Build.ToString(CultureInfo.InvariantCulture);
        string ubr = key?.GetValue("UBR")?.ToString() ?? "0";
        // The registry still says "Windows 10" on Windows 11.
        if (int.TryParse(build, out int buildNumber) && buildNumber >= 22000) product = product.Replace("Windows 10", "Windows 11");
        return new OsInfo
        {
            Name = product,
            DisplayVersion = key?.GetValue("DisplayVersion") as string ?? "",
            Build = $"{build}.{ubr}",
            Architecture = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
        };
    }

    private static CpuInfo ReadCpu()
    {
        var cpu = new CpuInfo { Name = WindowsNativeSource.ReadCpuName(), Threads = Environment.ProcessorCount };
        foreach (var item in Query("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor"))
        {
            using (item)
            {
                cpu.Cores += (int)Number(item, "NumberOfCores");
                cpu.BaseMhz = (int)Number(item, "MaxClockSpeed");
            }
        }
        return cpu;
    }

    private static BoardInfo ReadBoard()
    {
        var board = new BoardInfo();
        foreach (var item in Query("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
        {
            using (item)
            {
                board.Manufacturer = Text(item, "Manufacturer");
                board.Product = Text(item, "Product");
            }
        }
        foreach (var item in Query("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
        {
            using (item)
            {
                board.BiosVersion = Text(item, "SMBIOSBIOSVersion");
                board.BiosDate = Date(item, "ReleaseDate");
            }
        }
        return board;
    }

    private static List<RamModule> ReadRam()
    {
        var modules = new List<RamModule>();
        foreach (var item in Query("SELECT DeviceLocator, BankLabel, Manufacturer, PartNumber, Capacity, ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory"))
        {
            using (item)
            {
                long configured = Number(item, "ConfiguredClockSpeed");
                modules.Add(new RamModule
                {
                    Slot = Text(item, "DeviceLocator"),
                    Bank = PcMaker.Told(Text(item, "BankLabel")),
                    Manufacturer = PcMaker.Told(Text(item, "Manufacturer")),
                    PartNumber = PcMaker.Told(Text(item, "PartNumber")),
                    CapacityBytes = Number(item, "Capacity"),
                    ConfiguredSpeed = (int)(configured > 0 ? configured : Number(item, "Speed")),
                });
            }
        }
        return modules;
    }

    private static List<GpuInfo> ReadGpus()
    {
        var memoryByName = ReadGpuMemoryFromRegistry();
        var gpus = new List<GpuInfo>();
        foreach (var item in Query("SELECT Name, DriverVersion, DriverDate, AdapterRAM, InfFilename, PNPDeviceID FROM Win32_VideoController"))
        {
            using (item)
            {
                string name = Text(item, "Name");
                if (name.Length == 0) continue;
                // AdapterRAM is a 32-bit field and is wrong above 4 GB; the driver's 64-bit registry value is preferred.
                long memory = memoryByName.TryGetValue(name, out long fromRegistry) ? fromRegistry : Number(item, "AdapterRAM");
                gpus.Add(new GpuInfo
                {
                    Name = name,
                    DriverVersion = Text(item, "DriverVersion"),
                    DriverDate = DriverDates.Day(Text(item, "DriverDate")),
                    DedicatedMemoryBytes = memory,
                    DeviceId = Text(item, "PNPDeviceID"),
                    BasicDriver = Text(item, "InfFilename").Equals("display.inf", StringComparison.OrdinalIgnoreCase),
                });
            }
        }
        return gpus;
    }

    private static Dictionary<string, long> ReadGpuMemoryFromRegistry()
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls is null) return result;
            foreach (string sub in cls.GetSubKeyNames())
            {
                if (sub.Length != 4 || !sub.All(char.IsAsciiDigit)) continue;
                try
                {
                    using var adapter = cls.OpenSubKey(sub);
                    string? name = adapter?.GetValue("DriverDesc") as string;
                    object? size = adapter?.GetValue("HardwareInformation.qwMemorySize");
                    if (string.IsNullOrWhiteSpace(name) || size is null) continue;
                    long bytes = size switch
                    {
                        long l => l,
                        int i => (uint)i,
                        byte[] { Length: >= 8 } b => BitConverter.ToInt64(b, 0),
                        _ => 0,
                    };
                    if (bytes > 0) result[name.Trim()] = bytes;
                }
                catch (Exception)
                {
                    // one unreadable adapter key does not matter
                }
            }
        }
        catch (Exception)
        {
            // registry class key unavailable
        }
        return result;
    }

    private static List<DiskInfo> ReadDisks()
    {
        var disks = new List<DiskInfo>();
        try
        {
            foreach (var item in Query("SELECT FriendlyName, Size, BusType, MediaType, DeviceId FROM MSFT_PhysicalDisk", @"\\.\root\Microsoft\Windows\Storage"))
            {
                using (item)
                {
                    disks.Add(new DiskInfo
                    {
                        Model = Text(item, "FriendlyName"),
                        SizeBytes = Number(item, "Size"),
                        Interface = BusName((int)Number(item, "BusType")),
                        MediaType = (int)Number(item, "MediaType") switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "" },
                        Number = int.TryParse(Text(item, "DeviceId"), out int number) ? number : -1,
                    });
                }
            }
        }
        catch (Exception)
        {
            disks.Clear();
        }
        if (disks.Count > 0) return disks;

        foreach (var item in Query("SELECT Model, Size, InterfaceType FROM Win32_DiskDrive"))
        {
            using (item)
                disks.Add(new DiskInfo { Model = Text(item, "Model"), SizeBytes = Number(item, "Size"), Interface = Text(item, "InterfaceType") });
        }
        return disks;
    }

    private static string BusName(int busType) => busType switch
    {
        1 => "SCSI", 2 => "ATAPI", 3 => "ATA", 6 => "Fibre Channel", 7 => "USB", 8 => "RAID", 9 => "iSCSI", 10 => "SAS",
        11 => "SATA", 12 => "SD", 13 => "MMC", 16 => "Storage Spaces", 17 => "NVMe", 18 => "SCM", 19 => "UFS", _ => "",
    };

    private static long ReadPhysicalMemory()
    {
        var info = new Native.PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<Native.PERFORMANCE_INFORMATION>() };
        return Native.GetPerformanceInfo(ref info, info.cb) ? (long)(info.PhysicalTotal * info.PageSize) : 0;
    }

    /// <summary>A laptop, or a PC whose power supply with a battery reports to Windows. Unknown counts as yes: open work is at stake.</summary>
    public static bool HasBattery() => !Native.GetSystemPowerStatus(out var status) || HasBattery(status.BatteryFlag);
    internal static bool HasBattery(byte flag) => flag == 255 || (flag & 128) == 0; // 255 = unknown, 128 = there is none

    /// <summary>Whether the PC runs on its battery at this moment. Takes no time.</summary>
    public static bool OnBattery() => Native.GetSystemPowerStatus(out var status) && status.ACLineStatus == 0;

    public static RunConditions ReadConditions(bool kernelDriverAvailable)
    {
        var conditions = new RunConditions { Elevated = ProcessInfo.IsElevated(), KernelDriverAvailable = kernelDriverAvailable };
        Try(() => conditions.PowerPlan = ReadPowerPlan());
        Try(() =>
        {
            if (Native.GetSystemPowerStatus(out var status))
                conditions.OnAcPower = status.ACLineStatus switch { 1 => true, 0 => false, _ => null };
        });
        Try(() =>
        {
            var mode = new Native.DEVMODEW { dmSize = (ushort)Marshal.SizeOf<Native.DEVMODEW>() };
            if (Native.EnumDisplaySettingsW(null, Native.ENUM_CURRENT_SETTINGS, ref mode))
            {
                conditions.DisplayWidth = (int)mode.dmPelsWidth;
                conditions.DisplayHeight = (int)mode.dmPelsHeight;
                conditions.DisplayRefreshHz = (int)mode.dmDisplayFrequency;
            }
        });
        return conditions;
    }

    private static string ReadPowerPlan()
    {
        if (Native.PowerGetActiveScheme(IntPtr.Zero, out IntPtr guidPtr) != 0 || guidPtr == IntPtr.Zero) return "";
        try
        {
            var scheme = Marshal.PtrToStructure<Guid>(guidPtr);
            uint size = 0;
            Native.PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, null, ref size);
            string name = scheme.ToString();
            if (size > 2)
            {
                var buffer = new byte[size];
                if (Native.PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, buffer, ref size) == 0)
                    name = System.Text.Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
            }

            // Windows 10/11 "power mode" slider is an overlay on top of the plan and changes results as well.
            try
            {
                if (Native.PowerGetEffectiveOverlayScheme(out Guid overlay) == 0 && overlay != Guid.Empty)
                {
                    string mode = overlay.ToString().ToLowerInvariant() switch
                    {
                        "961cc777-2547-4f9d-8174-7d86181b8a7a" => "power saving overlay",
                        "3af9b8d9-7c97-431d-ad78-34a8bfea439f" => "better performance overlay",
                        "ded574b5-45a0-4f42-8737-46345c09c238" => "best performance overlay",
                        var other => "overlay " + other,
                    };
                    name += $" + {mode}";
                }
            }
            catch (EntryPointNotFoundException)
            {
                // older Windows builds do not have overlays
            }
            return name;
        }
        finally
        {
            Native.LocalFree(guidPtr);
        }
    }
}
