using Volt.Core.Diagnostics;
using Volt.Core.Model;

namespace Volt.Core.Testing;

/// <summary>
/// Generates a synthetic, fully anonymous session. Used by demo mode, screenshots and tests:
/// the numbers describe no real machine.
/// </summary>
public static class DemoData
{
    public const string Source = "Demo";

    /// <param name="hot">true = the "before" run with throttling, a commit spike and a data gap; false = a calm "after" run.</param>
    public static SessionData Create(bool hot, int durationSeconds = 600, int periodMs = 1000, int seed = 7, DateTime? startUtc = null)
    {
        var devices = new List<DeviceInfo>
        {
            new("cpu", DeviceKind.Cpu, "Demo CPU 8-Core"),
            new("gpu/demo", DeviceKind.Gpu, "Demo GPU 12 GB"),
            new("memory", DeviceKind.Memory, "Memory"),
            new("disk/demo-ssd", DeviceKind.Storage, "Demo SSD 1 TB"),
        };
        var metrics = new List<MetricInfo>
        {
            new("cpu/load/total", "cpu", "CPU Total", MetricKind.Load, Units.Percent, Source, MetricRole.CpuLoadTotal),
            new("cpu/temperature/package", "cpu", "CPU Package", MetricKind.Temperature, Units.Celsius, Source, MetricRole.CpuTemperature),
            new("cpu/frequency/effective", "cpu", "Effective frequency", MetricKind.Frequency, Units.Megahertz, Source, MetricRole.CpuFrequency),
            new("cpu/power/package", "cpu", "CPU Package power", MetricKind.Power, Units.Watt, Source, MetricRole.CpuPower),
            new("cpu/flag/thermal", "cpu", "Thermal throttling", MetricKind.Flag, Units.None, Source, MetricRole.ThermalThrottleFlag),
            new("gpu/demo/load", "gpu/demo", "GPU Core", MetricKind.Load, Units.Percent, Source, MetricRole.GpuLoad),
            new("gpu/demo/temperature", "gpu/demo", "GPU Core", MetricKind.Temperature, Units.Celsius, Source, MetricRole.GpuTemperature),
            new("gpu/demo/hotspot", "gpu/demo", "GPU Hot Spot", MetricKind.Temperature, Units.Celsius, Source, MetricRole.GpuHotspot),
            new("gpu/demo/power", "gpu/demo", "GPU Package", MetricKind.Power, Units.Watt, Source, MetricRole.GpuPower),
            new("gpu/demo/memory/used", "gpu/demo", "GPU Memory Used", MetricKind.Data, Units.Megabyte, Source, MetricRole.GpuMemoryUsed),
            new("gpu/demo/memory/total", "gpu/demo", "GPU Memory Total", MetricKind.Data, Units.Megabyte, Source, MetricRole.GpuMemoryTotal),
            new("gpu/demo/fan", "gpu/demo", "GPU Fan", MetricKind.FanSpeed, Units.Rpm, Source, MetricRole.FanSpeed),
            new("memory/physical/available", "memory", "Available physical memory", MetricKind.Data, Units.Megabyte, Source, MetricRole.RamAvailable),
            new("memory/physical/total", "memory", "Total physical memory", MetricKind.Data, Units.Megabyte, Source, MetricRole.RamTotal),
            new("memory/commit/used", "memory", "Commit charge", MetricKind.Data, Units.Megabyte, Source, MetricRole.CommitUsed),
            new("memory/commit/limit", "memory", "Commit limit", MetricKind.Data, Units.Megabyte, Source, MetricRole.CommitLimit),
            new("memory/commit/percent", "memory", "Commit charge, % of limit", MetricKind.Load, Units.Percent, Source, MetricRole.CommitPercent),
            new("disk/demo-ssd/temperature", "disk/demo-ssd", "Temperature", MetricKind.Temperature, Units.Celsius, Source, MetricRole.DiskTemperature),
            new("disk/demo-ssd/health", "disk/demo-ssd", "Health status", MetricKind.State, Units.None, Source, MetricRole.DiskHealth, 60),
        };

        var rnd = new Random(seed);
        var builder = new SessionBuilder(devices, metrics);
        var start = startUtc ?? new DateTime(2026, 1, 15, 18, 0, 0, DateTimeKind.Utc);
        int frames = durationSeconds * 1000 / periodMs + 1;
        double cpuTemp = 45, gpuTemp = 42, commit = 14_000;
        const double ramTotal = 32_000, commitLimit = 36_000, vramTotal = 12_288;

        // Phases, as shares of the run: idle, load ramp, sustained load, cool-down.
        for (int f = 0; f < frames; f++)
        {
            long t = (long)f * periodMs;
            double p = (double)f / Math.Max(1, frames - 1);

            // The "before" run loses 12 seconds of data at 82 % of the run (for example, a short sleep).
            if (hot && p > 0.82 && p < 0.82 + 12_000.0 / (durationSeconds * 1000.0)) continue;
            builder.AddFrame(t, start.AddMilliseconds(t));

            bool load = p > 0.12 && p < 0.90;
            double noise() => rnd.NextDouble() * 2 - 1;
            double cpuLoad = load ? 78 + 14 * Math.Sin(p * 40) + 6 * noise() : 6 + 4 * rnd.NextDouble();
            double gpuLoad = load ? 96 + 3 * noise() : 3 + 3 * rnd.NextDouble();

            double cpuTarget = load ? (hot ? 97 : 78) : 44;
            cpuTemp += (cpuTarget - cpuTemp) * 0.035 + 0.4 * noise();
            bool throttling = hot && cpuTemp >= 94.5;
            if (throttling) cpuTemp = Math.Min(cpuTemp, 95.5);
            double gpuTarget = load ? (hot ? 81 : 72) : 40;
            gpuTemp += (gpuTarget - gpuTemp) * 0.03 + 0.25 * noise();

            double frequency = !load ? 3400 + 300 * rnd.NextDouble() : throttling ? 3350 + 120 * noise() : 4550 + 90 * noise();
            double cpuPower = !load ? 18 + 4 * rnd.NextDouble() : throttling ? 74 + 5 * noise() : 104 + 8 * noise();

            // Commit charge: the "before" run leaks memory between 55 % and 70 % of the run.
            double commitTarget = load ? (hot && p > 0.55 && p < 0.70 ? 33_600 : hot ? 26_500 : 22_000) : 14_000;
            commit += (commitTarget - commit) * 0.12 + 40 * noise();
            double available = Math.Max(900, ramTotal - commit * 0.72 + 150 * noise());

            int i = 0;
            void Add(double value) => builder.AddReading(i++, t, value, SampleStatus.Ok);
            Add(Math.Clamp(cpuLoad, 0, 100));
            Add(cpuTemp);
            Add(frequency);
            Add(cpuPower);
            Add(throttling ? 1 : 0);
            Add(Math.Clamp(gpuLoad, 0, 100));
            Add(gpuTemp);
            Add(gpuTemp + 11 + noise());
            Add(load ? 186 + 9 * noise() : 14 + 2 * rnd.NextDouble());
            Add(load ? 7_900 + 300 * Math.Sin(p * 25) : 1_450);
            Add(vramTotal);
            Add(load ? Math.Round(1450 + (gpuTemp - 40) * 22) : 0);
            Add(available);
            Add(ramTotal);
            Add(commit);
            Add(commitLimit);
            Add(commit / commitLimit * 100);
            Add(38 + (load ? 9 : 0) + noise());
            if (f % (60_000 / periodMs) == 0) builder.AddReading(i, t, DiskHealthValue.Healthy, SampleStatus.Ok);
        }

        var info = new SessionInfo
        {
            Name = hot ? "Demo: stock cooler" : "Demo: new cooler",
            StartedUtc = start,
            DurationMs = (long)durationSeconds * 1000,
            PeriodMs = periodMs,
            Status = SessionStatus.Completed,
            AppVersion = "demo",
            Note = "",
            Snapshot = Snapshot(start),
        };
        var data = builder.Build(info);
        var (events, checks) = RuleEngine.Run(data);
        data.Events.AddRange(events);
        data.Checks.AddRange(checks);
        info.EventCount = events.Count;
        return data;
    }

    /// <summary>The calm run with the two values only the start page shows, to be replayed as the sensors of a made-up PC.</summary>
    /// <param name="memoryFull">Half a gigabyte is free, as in the made-up answers about full memory: the page must not contradict itself.</param>
    public static SessionData Sensors(bool memoryFull = false)
    {
        var data = Create(hot: false);
        Series Of(MetricRole role) => data.Series.First(s => s.Metric.Role == role);
        Series Derived(MetricInfo metric, Series from, Func<double, double> value) => new() { Metric = metric, T = from.T, V = from.V.Select(value).ToArray(), S = from.S };
        double total = Of(MetricRole.RamTotal).V[0];
        if (memoryFull)
        {
            double commit = Of(MetricRole.CommitLimit).V[0] * 0.93;
            Array.Fill(Of(MetricRole.RamAvailable).V, 512);
            Array.Fill(Of(MetricRole.CommitUsed).V, commit);
            Array.Fill(Of(MetricRole.CommitPercent).V, 93);
        }
        return new SessionData
        {
            Info = data.Info,
            Devices = data.Devices,
            Series =
            [
                .. data.Series,
                Derived(new("memory/physical/used", "memory", "Physical memory in use", MetricKind.Data, Units.Megabyte, Source, MetricRole.RamUsed), Of(MetricRole.RamAvailable), v => total - v),
                Derived(new("gpu/demo/frequency", "gpu/demo", "GPU Core", MetricKind.Frequency, Units.Megahertz, Source, MetricRole.GpuFrequency), Of(MetricRole.GpuLoad), v => v > 50 ? 2380 + v : 200 + 10 * v),
            ],
            FrameOffsetsMs = data.FrameOffsetsMs,
            FrameUtcMs = data.FrameUtcMs,
        };
    }

    public static ConfigSnapshot Snapshot(DateTime takenUtc) => new()
    {
        TakenUtc = takenUtc,
        Os = new OsInfo { Name = "Windows 11 Pro", DisplayVersion = "24H2", Build = "26100.0000", Architecture = "x64" },
        Cpu = new CpuInfo { Name = "Demo CPU 8-Core", Cores = 8, Threads = 16, BaseMhz = 3800 },
        Board = new BoardInfo { Manufacturer = "Demo", Product = "DEMO-B650", BiosVersion = "1.00", BiosDate = "2026-01-01" },
        RamModules =
        [
            new RamModule { Slot = "DIMM_A2", Manufacturer = "Demo", PartNumber = "DEMO-16G-6000", CapacityBytes = 16L << 30, ConfiguredSpeed = 6000 },
            new RamModule { Slot = "DIMM_B2", Manufacturer = "Demo", PartNumber = "DEMO-16G-6000", CapacityBytes = 16L << 30, ConfiguredSpeed = 6000 },
        ],
        RamTotalBytes = 32L << 30,
        Gpus = [new GpuInfo { Name = "Demo GPU 12 GB", DriverVersion = "1.2.3.4", DriverDate = "2026-01-01", DedicatedMemoryBytes = 12L << 30 }],
        Disks = [new DiskInfo { Model = "Demo SSD 1 TB", SizeBytes = 1_000_000_000_000, Interface = "NVMe", MediaType = "SSD" }],
        Conditions = new RunConditions { PowerPlan = "Balanced", OnAcPower = true, DisplayWidth = 2560, DisplayHeight = 1440, DisplayRefreshHz = 144, Elevated = false, KernelDriverAvailable = true },
    };
}

/// <summary>Synthetic frame times for the demo sessions: the "hot" run is slower and stutters while it throttles.</summary>
public static class DemoFrames
{
    public static (List<double> OffsetsMs, List<double> FrameMs) Create(bool hot, int durationSeconds = 600, int seed = 7)
    {
        var rnd = new Random(seed + (hot ? 100 : 0));
        var offsets = new List<double>();
        var frames = new List<double>();
        double t = 1000;
        while (t < durationSeconds * 1000.0)
        {
            double baseMs = hot ? 9.2 : 7.1;
            // The hot run slows down in the second half (thermal limiting in the demo sensors).
            if (hot && t > durationSeconds * 500.0) baseMs *= 1.18;
            double ms = baseMs * (1 + (rnd.NextDouble() - 0.5) * 0.12);
            if (rnd.NextDouble() < (hot ? 0.0015 : 0.0003)) ms = 40 + rnd.NextDouble() * (hot ? 60 : 20);
            offsets.Add(t);
            frames.Add(ms);
            t += ms;
        }
        return (offsets, frames);
    }

    /// <summary>Long demo frames are long on the processor side; ordinary ones wait for the graphics card.</summary>
    public static double CpuMs(double frameMs) => frameMs >= 40 ? frameMs * 0.9 : frameMs * 0.55;
    public static double GpuMs(double frameMs) => frameMs >= 40 ? Math.Min(frameMs, 7) : frameMs * 0.97;

    /// <summary>Activity that belongs to the demo frames: two of three long frames load data, others meet a busy background program or nothing.</summary>
    public static List<Volt.Core.Analysis.ActivitySample> Activity(List<double> offsetsMs, List<double> frameMs, int seed = 5)
    {
        var rnd = new Random(seed);
        var kinds = new Dictionary<int, int>(); // sample index → 0 loading, 1 background, 2 nothing
        for (int i = 0, n = 0; i < frameMs.Count; i++)
        {
            if (frameMs[i] < 40) continue;
            int kind = (n++ % 6) switch { 0 or 1 or 3 or 4 => 0, 2 => 1, _ => 2 };
            for (int s = (int)(offsetsMs[i] / 200); s <= (int)((offsetsMs[i] + frameMs[i]) / 200); s++) kinds[s] = kind;
        }
        var list = new List<Volt.Core.Analysis.ActivitySample>();
        int count = offsetsMs.Count == 0 ? 0 : (int)(offsetsMs[^1] / 200);
        for (int s = 0; s <= count; s++)
        {
            int kind = kinds.GetValueOrDefault(s, rnd.NextDouble() < 0.02 ? 0 : 2);
            list.Add(new((s + 1) * 200, 200, 38 + rnd.NextDouble() * 8, 70 + rnd.NextDouble() * 15, 0,
                kind == 0 ? 16_000_000 + rnd.Next(20_000_000) : rnd.Next(300_000), kind == 1 ? 41 + rnd.NextDouble() * 10 : 3 + rnd.NextDouble() * 4,
                kind == 1 ? "backup-tool.exe" : "browser.exe", kind == 1 ? 38 : 2));
        }
        return list;
    }
}
