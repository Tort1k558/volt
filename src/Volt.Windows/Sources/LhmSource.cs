using LibreHardwareMonitor.Hardware;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Windows.Interop;

namespace Volt.Windows.Sources;

/// <summary>
/// Adapter over LibreHardwareMonitorLib. It never loads or installs a driver on its own: if the PawnIO driver
/// is not already installed, or the process is not elevated, driver-backed sensors are reported as
/// "no access" instead of the zeros the library returns in that case.
/// </summary>
public sealed class LhmSource : ISensorSource
{
    public const string SourceName = "LibreHardwareMonitor";

    /// <param name="Drive">The drive it belongs to; drives are read in the background and at their own pace.</param>
    private sealed record Entry(ISensor Sensor, bool DriverBound, MetricKind Kind, Drive? Drive)
    {
        /// <summary>Speed and load of a drive, which Volt takes from Windows itself; null for all other sensors.</summary>
        public Func<DriveSpeed, double>? Speed { get; } = Drive is null ? null : Sensor.Name switch
        {
            "Read Activity" => s => s.ReadPercent, "Write Activity" => s => s.WritePercent, "Total Activity" => s => s.BusyPercent,
            "Read Rate" => s => s.ReadBytes, "Write Rate" => s => s.WriteBytes, _ => null,
        };
        public bool EverValid { get; set; }
        /// <summary>Replaced when the sensors are opened anew; null when it was not there any more.</summary>
        public ISensor? Now { get; set; } = Sensor;
        /// <summary>Its value was good at the last poll, and for a fan: it turned.</summary>
        public bool Good { get; set; }
        public bool Turned { get; set; }
        public (bool Good, bool Turned) BeforeSleep { get; set; }
    }

    internal static bool LeaveAlone(int bus, double? temperature) => bus == 7 && temperature is not > 0; // 7 = USB

    /// <summary>
    /// The library asks a drive for all its SMART values at every update, only to tell its speed as well. Volt takes the speed
    /// from the counters of Windows every second and bothers the drive itself seldom.
    /// </summary>
    private sealed class Drive(IHardware hardware) : IDisposable
    {
        private readonly DriveCounters? _counters = hardware is LibreHardwareMonitor.Hardware.Storage.StorageDevice { Storage.DriveNumber: >= 0 and var n } ? new(n) : null;
        private readonly DriveRhythm _rhythm = new(rotating: hardware is LibreHardwareMonitor.Hardware.Storage.StorageDevice { Storage: { IsSSD: false, IsNVMe: false } });
        private DriveCount? _last;
        private readonly object _lock = new();
        private DriveSpeed? _speed;
        private bool _outdated;
        public DriveSpeed? Speed { get { lock (_lock) return _speed; } }
        /// <summary>
        /// A drive on USB without a temperature, as nearly every stick is. Asking it for more brings nothing, and some sticks drop
        /// off the PC when they are asked (LibreHardwareMonitor #2698), perhaps while somebody copies or recovers files.
        /// </summary>
        private bool Mute { get; } = hardware is LibreHardwareMonitor.Hardware.Storage.StorageDevice { Storage: var s } && LeaveAlone((int)s.BusType, s.Smart?.Temperature);
        /// <summary>Not asked for so long that its temperature says nothing any more.</summary>
        public bool Outdated { get { lock (_lock) return _outdated; } }

        public void Read()
        {
            var now = System.Diagnostics.Stopwatch.GetElapsedTime(0);
            var count = _counters?.Read();
            var speed = count is { } b && _last is { } a ? DriveSpeed.Between(a, b) : null;
            _last = count;
            lock (_lock) _speed = speed;
            if (!Mute && _rhythm.Due(now, count)) try { if (hardware is not LibreHardwareMonitor.Hardware.Storage.StorageDevice drive || !QuietDrive.Update(drive)) hardware.Update(); } catch (Exception) { /* old values, see Poll */ }
            lock (_lock) _outdated = _rhythm.Outdated(now);
        }

        public void Dispose() => _counters?.Dispose();
    }

    private readonly List<DeviceInfo> _devices = [];
    private readonly List<MetricInfo> _metrics = [];
    private readonly List<Entry> _entries = [];
    private readonly List<IHardware> _hardware = [];
    private readonly List<Drive> _drives = [];
    private Dictionary<int, string> _driveNames = [];

    // ---- waking up ----
    private readonly Volt.Core.Sampling.WakeWatch _wake = new();

    /// <summary>Of what worked before the sleep something is silent, or every fan of the board seems to stand still.</summary>
    private bool Missing()
    {
        var own = _entries.Where(e => e.DriverBound && e.Drive is null).ToList();
        var turned = own.Where(e => e.BeforeSleep.Turned).ToList();
        return own.Any(e => e.BeforeSleep.Good && !e.Good) || turned.Count > 0 && turned.All(e => !e.Turned);
    }

    /// <summary>
    /// Opens the processor and the board anew. Drives and graphics cards stay as they are: they answer after sleep, and closing
    /// the library of AMD in between disturbs the tuning.
    /// </summary>
    /// <returns>Sensors found again, and all there were.</returns>
    public (int Found, int All) OpenAnew()
    {
        if (_computer is null) return default;
        static bool Ours(HardwareType t) => MapDevice(t) is DeviceKind.Cpu or DeviceKind.Motherboard;
        _hardware.RemoveAll(h => Ours(h.HardwareType));
        try
        {
            (_computer.IsCpuEnabled, _computer.IsMotherboardEnabled) = (false, false);
            (_computer.IsCpuEnabled, _computer.IsMotherboardEnabled) = (true, true);
        }
        catch (Exception) { /* what is missing stays missing; there is another attempt */ }
        var found = new Dictionary<string, ISensor>(StringComparer.Ordinal);
        void Add(IHardware h)
        {
            _hardware.Add(h);
            try { h.Update(); } catch (Exception) { /* its sensors stay without values */ }
            foreach (var s in h.Sensors) found[s.Identifier.ToString()] = s;
            foreach (var sub in h.SubHardware) Add(sub);
        }
        foreach (var h in _computer.Hardware.Where(h => Ours(h.HardwareType)).ToList()) Add(h);
        var entries = _entries.Where(e => e.Drive is null && Ours(e.Sensor.Hardware.HardwareType)).ToList();
        foreach (var e in entries) e.Now = found.GetValueOrDefault(e.Sensor.Identifier.ToString());
        return (entries.Count(e => e.Now is not null), entries.Count);
    }

    /// <summary>After the driver of an NVIDIA card has been restarted.</summary>
    /// <returns>True when a card of NVIDIA was found again.</returns>
    private bool OpenCardsAnew()
    {
        lock (Volt.Core.NativeGate.AmdDisplayLibrary) Reopen(DeviceKind.Gpu, (c, on) => c.IsGpuEnabled = on);
        if (_secondAtFirst is not null) _second = _hardware.Find(h => h.Identifier.ToString() == _secondAtFirst.Identifier.ToString()) ?? _second;
        return _hardware.Any(h => h.HardwareType == HardwareType.GpuNvidia);
    }

    private readonly LostCard _amd = new();

    /// <summary>The driver of AMD has been restarted: the card is opened anew as soon as the driver has had a moment for itself.</summary>
    /// <returns>True while there are no values.</returns>
    private bool AmdLost(TimeSpan now)
    {
        bool Lost() => _hardware.Any(h => h.HardwareType == HardwareType.GpuAmd && !AmdLog.Readable(h));
        bool lost = Lost();
        if (!_amd.OpenAnew(lost, now)) return lost;
        OpenCardsAnew();
        return Lost();
    }

    private bool OpenBatteriesAnew()
    {
        Reopen(DeviceKind.Battery, (c, on) => c.IsBatteryEnabled = on);
        return _hardware.Any(h => h.HardwareType == HardwareType.Battery);
    }

    private void Reopen(DeviceKind kind, Action<Computer, bool> enable)
    {
        if (_computer is null) return;
        _hardware.RemoveAll(h => MapDevice(h.HardwareType) == kind);
        try
        {
            enable(_computer, false);
            enable(_computer, true);
        }
        catch (Exception) { /* there is another attempt */ }
        var found = new Dictionary<string, ISensor>(StringComparer.Ordinal);
        foreach (var h in _computer.Hardware.Where(h => MapDevice(h.HardwareType) == kind).ToList())
        {
            _hardware.Add(h);
            try { if (AmdLog.Readable(h)) h.Update(); } catch (Exception) { /* its sensors stay without values */ }
            foreach (var s in h.Sensors) found[s.Identifier.ToString()] = s;
        }
        foreach (var e in _entries.Where(e => MapDevice(e.Sensor.Hardware.HardwareType) == kind)) e.Now = found.GetValueOrDefault(e.Sensor.Identifier.ToString());
    }

    // ---- the second graphics card of a laptop ----
    private IHardware? _second;
    /// <summary>The same card as the entries know it, also after it has been opened anew.</summary>
    private IHardware? _secondAtFirst;
    private RestartWatch? _nvidia, _battery;
    /// <summary>The battery is looked at seldom: its charge changes slowly.</summary>
    private const int BatteryEverySeconds = 10;
    private TimeSpan _batteryLooked;
    private bool _batteryLeft;
    private string _secondVendor = "";
    private readonly Volt.Core.Sampling.GraphicsRest _rest = new();
    /// <summary>Set while something watches over the temperature of the graphics card.</summary>
    public static volatile bool GraphicsNeeded;

    /// <summary>Next to another graphics unit: every NVIDIA card, and those of AMD that are no part of a processor.</summary>
    internal static bool IsSecondCard(HardwareType type, string name, int cards) => cards > 1 &&
        (type == HardwareType.GpuNvidia || type == HardwareType.GpuAmd && (name.Contains(" RX ", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon Pro ", StringComparison.OrdinalIgnoreCase)));

    private bool Resting()
    {
        if (_second is null) return false;
        bool battery = Volt.Windows.Inventory.InventoryService.OnBattery();
        double load = _second.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name == "GPU Core")?.Value ?? double.NaN;
        return !_rest.MayAsk(battery, battery && DevicePower.OfGraphics(_secondVendor) > 0, load, GraphicsNeeded, System.Diagnostics.Stopwatch.GetElapsedTime(0));
    }
    private BackgroundRefresh? _driveRefresh;
    /// <summary>Drives normally answer within this time; then their values are as fresh as all others.</summary>
    private static readonly TimeSpan DrivePatience = TimeSpan.FromMilliseconds(100);
    private Computer? _computer;

    public string Name => SourceName;
    public SourceStatus Status { get; private set; } = new(SourceName, SourceHealth.Ok);
    public IReadOnlyList<DeviceInfo> Devices => _devices;
    public IReadOnlyList<MetricInfo> Metrics => _metrics;

    private readonly List<(string Module, string Name, double Nanoseconds)> _memoryTimings = [];
    /// <summary>Rated timings from the memory modules. They never change, so they are read once and are no sensors.</summary>
    public IReadOnlyList<(string Module, string Name, double Nanoseconds)> MemoryTimings => _memoryTimings;

    /// <summary>The highest temperature of an Intel processor as the library knows it ("TjMax"); null for others and without the driver.</summary>
    public double? ProcessorLimit { get; private set; }

    /// <summary>True when the kernel driver is installed and this process may use it.</summary>
    public bool DriverAvailable { get; private set; }

    public static bool IsDriverInstalled()
    {
        try { return LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled; }
        catch (Exception) { return false; }
    }

    public void Open()
    {
        bool installed = IsDriverInstalled();
        bool elevated = ProcessInfo.IsElevated();
        DriverAvailable = installed && elevated;
        Status = DriverAvailable
            ? new SourceStatus(SourceName, SourceHealth.Ok, "source.lhm.full")
            : new SourceStatus(SourceName, SourceHealth.Limited, installed ? "source.lhm.notelevated" : "source.lhm.nodriver");

        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMotherboardEnabled = true,
            IsStorageEnabled = true,
            IsBatteryEnabled = true,
            // LHM uses the installed PawnIO driver for DIMM SPD. Ignore its duplicate OS counters below.
            IsMemoryEnabled = DriverAvailable,
            IsNetworkEnabled = false,
            IsControllerEnabled = false,
            IsPsuEnabled = false,
        };
        lock (Volt.Core.NativeGate.AmdDisplayLibrary) _computer.Open();
        QuietDrive.StopListening();

        int cpuCount = _computer.Hardware.Count(h => h.HardwareType == HardwareType.Cpu);
        var diskSeen = new Dictionary<string, int>();
        _driveNames = DriveNames.Corrected([.. _computer.Hardware.OfType<LibreHardwareMonitor.Hardware.Storage.StorageDevice>().Select(s => (s.Storage.DriveNumber, s.Name))], DriveNames.OfWindows);
        // Equal drives are told apart by their order, which must be the same in every source: by the number of the drive.
        foreach (var hardware in _computer.Hardware.OrderBy(h => h is LibreHardwareMonitor.Hardware.Storage.StorageDevice s ? s.Storage.DriveNumber : int.MinValue))
            AddHardware(hardware, null, cpuCount, diskSeen);
        var cards = _hardware.Where(h => MapDevice(h.HardwareType) == DeviceKind.Gpu).ToList();
        _second = cards.FirstOrDefault(h => IsSecondCard(h.HardwareType, h.Name, cards.Count));
        _secondVendor = _second?.HardwareType == HardwareType.GpuNvidia ? "10DE" : "1002";
        _secondAtFirst = _second;
        if (cards.Any(h => h.HardwareType == HardwareType.GpuNvidia)) _nvidia = new(() => RestartWatch.Luids("VEN_10DE"));
        if (_hardware.Any(h => h.HardwareType == HardwareType.Battery)) _battery = new(RestartWatch.BatteryTags);
        if (_drives.Count > 0)
            _driveRefresh = new BackgroundRefresh("Volt.Drives", () => { foreach (var d in _drives) d.Read(); });
    }

    private void AddHardware(IHardware hardware, DeviceInfo? parent, int cpuCount, Dictionary<string, int> diskSeen)
    {
        if (hardware.HardwareType == HardwareType.Memory &&
            !hardware.Identifier.ToString().StartsWith("/memory/dimm/", StringComparison.Ordinal)) return;
        Drive? drive = null;
        if (hardware.HardwareType == HardwareType.Storage) _drives.Add(drive = new(hardware)); else _hardware.Add(hardware);
        try { lock (Volt.Core.NativeGate.AmdDisplayLibrary) hardware.Update(); } catch (Exception) { /* sensors of this device stay without values */ }

        if (hardware.HardwareType == HardwareType.Memory)
        {
            foreach (var s in hardware.Sensors.Where(s => s.SensorType == SensorType.Timing).OrderBy(s => s.Index))
                if (s.Value is { } ns && float.IsFinite(ns) && ns > 0) _memoryTimings.Add((hardware.Name, s.Name, ns));
            // Without a temperature there is no reason to ask the module every second.
            if (!hardware.Sensors.Any(s => Accept(hardware, s, false))) { _hardware.Remove(hardware); return; }
        }

        DeviceInfo device;
        if (parent is not null && hardware.HardwareType is HardwareType.SuperIO or HardwareType.EmbeddedController)
        {
            // Fan and temperature chips are shown as part of the motherboard.
            device = parent;
        }
        else
        {
            var kind = MapDevice(hardware.HardwareType);
            string name = hardware is LibreHardwareMonitor.Hardware.Storage.StorageDevice d && _driveNames.TryGetValue(d.Storage.DriveNumber, out string? real) ? real : hardware.Name;
            string key = kind switch
            {
                DeviceKind.Cpu when cpuCount == 1 => DeviceKeys.Cpu,
                DeviceKind.Storage => DeviceKeys.Disk(name, diskSeen),
                _ => hardware.Identifier.ToString().TrimStart('/'),
            };
            device = new DeviceInfo(key, kind, name);
        }

        if (DriverAvailable && hardware.HardwareType == HardwareType.Cpu && hardware.Sensors.Where(s => s.SensorType == SensorType.Temperature)
                .SelectMany(s => s.Parameters).Where(p => p.Name.StartsWith("TjMax", StringComparison.Ordinal)).Select(p => (double)p.Value).ToList() is { Count: > 0 } limits)
            ProcessorLimit = Math.Min(ProcessorLimit ?? double.MaxValue, limits.Min());
        var sensors = hardware.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Index).ToList();
        bool vendorGpuMemory = sensors.Any(s => s.SensorType == SensorType.SmallData && s.Name.StartsWith("GPU Memory", StringComparison.Ordinal));
        bool vendorGpuLoad = sensors.Any(s => s.SensorType == SensorType.Load && s.Name == "GPU Core");
        // "Voltage #2" means that the library does not know this board. Then it does not know the dividers either, and even the
        // battery reads half of what it has.
        bool unknownBoard = hardware.HardwareType == HardwareType.SuperIO && sensors.Any(IsUnnamedVoltage);
        var roles = new HashSet<MetricRole>();
        bool any = false;
        foreach (var sensor in sensors)
        {
            if (!Accept(hardware, sensor, vendorGpuMemory) || unknownBoard && (IsUnnamedVoltage(sensor) || sensor.Name == "CMOS Battery")) continue;
            var (kind, unit) = MapSensor(sensor.SensorType);
            var role = RoleOf(device.Kind, sensor, vendorGpuLoad, vendorGpuMemory);
            if (role != MetricRole.None && role != MetricRole.FanSpeed && !roles.Add(role)) role = MetricRole.None;
            bool driverBound = IsDriverBound(hardware.HardwareType, sensor.SensorType);
            string key = "lhm" + sensor.Identifier;
            _metrics.Add(new MetricInfo(key, device.Key, sensor.Name, kind, unit, SourceName, role));
            _entries.Add(new Entry(sensor, driverBound, kind, drive));
            any = true;
        }

        if (any && _devices.All(d => d.Key != device.Key)) _devices.Add(device);
        foreach (var sub in hardware.SubHardware)
            AddHardware(sub, device, cpuCount, diskSeen);
    }

    private static bool IsUnnamedVoltage(ISensor s) => s.SensorType == SensorType.Voltage && s.Name.StartsWith("Voltage #", StringComparison.Ordinal);

    private static bool Accept(IHardware hardware, ISensor sensor, bool vendorGpuMemory)
    {
        if (hardware.HardwareType == HardwareType.Memory)
            return sensor.SensorType == SensorType.Temperature && sensor.Index == 0;
        switch (sensor.SensorType)
        {
            case SensorType.Factor or SensorType.TimeSpan or SensorType.Data:
            case SensorType.Control when hardware.HardwareType is not (HardwareType.GpuAmd or HardwareType.GpuNvidia or HardwareType.SuperIO):
            case SensorType.Throughput when hardware.HardwareType != HardwareType.Storage:
                return false;
            // Processor load comes from Windows API; taking it here too would duplicate the same quantity.
            case SensorType.Load when hardware.HardwareType == HardwareType.Cpu:
                return false;

        }

        if (sensor.Name.StartsWith("D3D ", StringComparison.Ordinal))
        {
            // Direct3D engine counters: keep only the 3D engine, and memory only when the vendor API gives none.
            if (sensor.Name == "D3D 3D") return true;
            return !vendorGpuMemory && sensor.Name is "D3D Dedicated Memory Used" or "D3D Dedicated Memory Total";
        }
        return true;
    }

    private static bool IsDriverBound(HardwareType hardware, SensorType sensor) => hardware switch
    {
        HardwareType.Cpu => sensor != SensorType.Load,
        HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController or HardwareType.Memory => true,
        _ => false,
    };

    private static DeviceKind MapDevice(HardwareType type) => type switch
    {
        HardwareType.Cpu => DeviceKind.Cpu,
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => DeviceKind.Gpu,
        HardwareType.Storage => DeviceKind.Storage,
        HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController => DeviceKind.Motherboard,
        HardwareType.Memory => DeviceKind.Memory,
        HardwareType.Battery => DeviceKind.Battery,
        _ => DeviceKind.Other,
    };

    private static (MetricKind Kind, string Unit) MapSensor(SensorType type) => type switch
    {
        SensorType.Voltage => (MetricKind.Voltage, Units.Volt),
        SensorType.Power => (MetricKind.Power, Units.Watt),
        SensorType.Clock => (MetricKind.Frequency, Units.Megahertz),
        SensorType.Temperature => (MetricKind.Temperature, Units.Celsius),
        SensorType.Load => (MetricKind.Load, Units.Percent),
        SensorType.Level or SensorType.Humidity => (MetricKind.Level, Units.Percent),
        SensorType.Fan => (MetricKind.FanSpeed, Units.Rpm),
        SensorType.SmallData => (MetricKind.Data, Units.Megabyte),
        SensorType.Throughput => (MetricKind.Other, "B/s"),
        SensorType.Control => (MetricKind.Level, Units.Percent),
        SensorType.Current => (MetricKind.Other, "A"),
        SensorType.Frequency => (MetricKind.Other, "Hz"),
        SensorType.Flow => (MetricKind.Other, "L/h"),
        SensorType.Energy => (MetricKind.Other, "mWh"),
        SensorType.Noise => (MetricKind.Other, "dBA"),
        _ => (MetricKind.Other, Units.None),
    };

    private static MetricRole RoleOf(DeviceKind device, ISensor sensor, bool vendorGpuLoad, bool vendorGpuMemory)
    {
        string name = sensor.Name;
        switch (device, sensor.SensorType)
        {
            case (DeviceKind.Cpu, SensorType.Temperature):
                return name is "CPU Package" or "Core (Tctl/Tdie)" or "Core (Tctl)" or "Core (Tdie)" or "CPU Cores" ? MetricRole.CpuTemperature : MetricRole.None;
            case (DeviceKind.Cpu, SensorType.Power):
                return name is "Package" or "CPU Package" ? MetricRole.CpuPower : MetricRole.None;
            case (DeviceKind.Gpu, SensorType.Temperature):
                return name == "GPU Core" ? MetricRole.GpuTemperature : name == "GPU Hot Spot" ? MetricRole.GpuHotspot : MetricRole.None;
            case (DeviceKind.Gpu, SensorType.Load):
                return name == "GPU Core" || (!vendorGpuLoad && name == "D3D 3D") ? MetricRole.GpuLoad : MetricRole.None;
            case (DeviceKind.Gpu, SensorType.Power):
                return name is "GPU Package" or "GPU Power" ? MetricRole.GpuPower : MetricRole.None;
            case (DeviceKind.Gpu, SensorType.Clock):
                return name == "GPU Core" ? MetricRole.GpuFrequency : MetricRole.None;
            case (DeviceKind.Gpu, SensorType.SmallData):
                if (name == (vendorGpuMemory ? "GPU Memory Used" : "D3D Dedicated Memory Used")) return MetricRole.GpuMemoryUsed;
                if (name == (vendorGpuMemory ? "GPU Memory Total" : "D3D Dedicated Memory Total")) return MetricRole.GpuMemoryTotal;
                return MetricRole.None;
            case (DeviceKind.Storage, SensorType.Temperature):
                return Volt.Core.Diagnostics.DriveHeat.IsLimit(name) ? MetricRole.None : MetricRole.DiskTemperature;
            case (_, SensorType.Fan):
                return MetricRole.FanSpeed;
            default:
                return MetricRole.None;
        }
    }

    public void Poll(long tick, ReadingSink sink)
    {
        var awake = TimeSpan.FromTicks(Volt.Core.Sampling.AwakeClock.Now());
        if (_wake.Woke(System.Diagnostics.Stopwatch.GetElapsedTime(0), awake))
            foreach (var e in _entries) e.BeforeSleep = (e.Good, e.Turned);
        if (_wake.OpenAnew(Missing(), awake)) OpenAnew();
        bool resting = Resting(), left = false;
        if (_nvidia is not null)
            switch (_nvidia.Look(System.Diagnostics.Stopwatch.GetElapsedTime(0)))
            {
                case RestartWatch.Advice.Leave: left = true; break;
                case RestartWatch.Advice.OpenAnew: _nvidia.Opened(OpenCardsAnew()); break;
            }
        var clock = System.Diagnostics.Stopwatch.GetElapsedTime(0);
        if (_battery is not null && (clock - _batteryLooked).TotalSeconds >= BatteryEverySeconds)
        {
            _batteryLooked = clock;
            var advice = _battery.Look(clock);
            _batteryLeft = advice == RestartWatch.Advice.Leave;
            if (advice == RestartWatch.Advice.OpenAnew) _battery.Opened(OpenBatteriesAnew());
        }
        bool amdLost = AmdLost(clock);
        foreach (var hardware in _hardware)
        {
            if (_batteryLeft && hardware.HardwareType == HardwareType.Battery) continue;
            if (left && hardware.HardwareType == HardwareType.GpuNvidia) continue;
            if (resting && hardware == _second) continue;
            try
            {
                // AMD graphics sensors go through atiadlxx.dll, which graphics-card tuning uses too.
                if (hardware.HardwareType == HardwareType.GpuAmd) { lock (Volt.Core.NativeGate.AmdDisplayLibrary) if (AmdLog.Readable(hardware)) hardware.Update(); else amdLost = true; }
                else hardware.Update();
            }
            catch (Exception) { /* its sensors keep old values and are caught by plausibility checks below */ }
        }

        _driveRefresh?.Request(DrivePatience);
        double overdue = _driveRefresh?.Overdue.TotalSeconds ?? 0;

        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            (entry.Good, entry.Turned) = (false, false);
            // While a drive does not answer, its last temperature still holds for a while, its speed does not.
            if (entry.Drive is not null && overdue > (entry.Kind is MetricKind.Temperature or MetricKind.Level or MetricKind.Data ? 30 : 3)) { sink.Add(i, SampleStatus.ReadError); continue; }
            if (entry is { Drive.Outdated: true, Kind: MetricKind.Temperature }) { sink.Add(i, SampleStatus.Stale); continue; }
            if (resting && entry.Sensor.Hardware == _secondAtFirst || left && entry.Sensor.Hardware.HardwareType == HardwareType.GpuNvidia || _batteryLeft && entry.Sensor.Hardware.HardwareType == HardwareType.Battery) { sink.Add(i, SampleStatus.Stale); continue; }
            if (amdLost && entry.Sensor.Hardware.HardwareType == HardwareType.GpuAmd) { sink.Add(i, SampleStatus.ReadError); continue; }
            if (entry.DriverBound && !DriverAvailable)
            {
                sink.Add(i, SampleStatus.AccessDenied);
                continue;
            }

            float? raw;
            try { raw = entry.Speed is { } own && entry.Drive!.Speed is { } speed ? (float)own(speed) : entry.Now?.Value; }
            catch (Exception) { raw = null; }

            if (raw is null || !float.IsFinite(raw.Value))
            {
                sink.Add(i, entry.EverValid ? SampleStatus.ReadError : SampleStatus.NotSupported);
                continue;
            }

            double value = raw.Value;
            if (!IsPlausible(entry.Kind, value, entry.DriverBound))
            {
                sink.Add(i, SampleStatus.ReadError);
                continue;
            }
            entry.EverValid = true;
            (entry.Good, entry.Turned) = (true, entry.Kind == MetricKind.FanSpeed && value > 0);
            sink.Add(i, value);
        }
    }

    /// <summary>
    /// Rejects values a working sensor cannot produce. A failed read shows up in the library as exactly zero,
    /// and a zero temperature must not be stored as a measurement. For sensors read through the kernel driver
    /// the same holds for frequency and voltage; a GPU vendor API, however, legitimately reports 0 MHz when idle.
    /// </summary>
    internal static bool IsPlausible(MetricKind kind, double value, bool driverBound) => kind switch
    {
        // 127 is the largest number of a signed byte and the answer of a chip with nothing connected.
        MetricKind.Temperature => value is > 0 and < 150 and not 127,
        MetricKind.Frequency or MetricKind.Voltage => driverBound ? value > 0 : value >= 0,
        MetricKind.Load or MetricKind.Level => value is >= 0 and <= 100.5,
        MetricKind.Power or MetricKind.FanSpeed or MetricKind.Data => value >= 0,
        _ => true,
    };

    public void Dispose()
    {
        _driveRefresh?.Dispose();
        _driveRefresh = null;
        foreach (var d in _drives) d.Dispose();
        try { lock (Volt.Core.NativeGate.AmdDisplayLibrary) _computer?.Close(); }
        catch (Exception) { /* shutting down */ }
        _computer = null;
    }
}
