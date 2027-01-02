using System.Diagnostics;

namespace Volt.Gpu;

/// <summary>Momentary sensor values of the card; NaN where the sensor is missing.</summary>
public readonly record struct GpuReading(double PowerW, double Temperature, double Hotspot, double FanRpm, double ClockMhz);

/// <summary>The real card: tuning through ADLX, load and result checks through Direct3D compute.</summary>
public sealed class AmdTunableGpu(AmdTuning tuning, GpuAdapterInfo adapter, Func<GpuReading> sensors) : ITunableGpu
{
    /// <summary>Hot spot at which the run stops; Radeon cards protect themselves at 110 °C.</summary>
    public const double HotspotLimit = 105;
    private readonly AmdTuningState _factory = tuning.Read();

    public TuningRange VoltageRange => _factory.VoltageRange ?? throw new NotSupportedException("The driver offers no voltage control for this card.");
    public int Voltage => tuning.Read().Voltage ?? 0;
    public TuningRange? PowerRange => _factory.PowerRange;
    public int PowerLimit => tuning.Read().PowerLimit ?? 0;
    public void SetVoltage(int millivolts) => tuning.SetVoltage(millivolts);
    public void SetPowerLimit(int percent) => tuning.SetPowerLimit(percent);
    public void ResetToFactory() => tuning.ResetToFactory();

    public void Settle(CancellationToken token) => token.WaitHandle.WaitOne(TimeSpan.FromSeconds(8));

    public TuneRun Steady(TimeSpan warmUp, TimeSpan measure, CancellationToken token) => Load(warmUp, measure, bursts: false, token);
    public TuneRun Bursts(TimeSpan duration, CancellationToken token) => Load(TimeSpan.Zero, duration, bursts: true, token);

    private TuneRun Load(TimeSpan warmUp, TimeSpan measure, bool bursts, CancellationToken token) => Load(adapter, sensors, warmUp, measure, bursts, token);

    internal static TuneRun Load(GpuAdapterInfo adapter, Func<GpuReading> sensors, TimeSpan warmUp, TimeSpan measure, bool bursts, CancellationToken token)
    {
        // The step before may have left a call in the driver that never came back. More load on top of it proves nothing.
        if (Volt.Core.Sampling.LostWorkers.Any) return Bad(TuneOutcome.DriverReset);
        using var ended = new ManualResetEventSlim();
        // Read by the load thread itself: a stuck sensor must not keep an overheating card under load.
        using var test = new GpuStressTest(adapter, new GpuStressOptions
        {
            Compute = true, Vram = false, Bursts = bursts, Duration = TimeSpan.FromHours(1), TemperatureLimit = HotspotLimit, StopOnError = true,
        }, () => sensors() is var r && double.IsFinite(r.Hotspot) ? r.Hotspot : double.IsFinite(r.Temperature) ? r.Temperature : null);
        var reason = GpuStressStop.None;
        test.Stopped += r => { reason = r; ended.Set(); };
        test.Start();

        // The first dispatches compile shaders; time counts from the first finished pass.
        var clock = Stopwatch.StartNew();
        while (test.Status().ComputePasses == 0 && !ended.IsSet && !token.IsCancellationRequested && clock.Elapsed < TimeSpan.FromSeconds(30)) Thread.Sleep(20);
        if (Wait(warmUp) is { } stopped) return stopped;
        var samples = new List<GpuReading>();
        long from = test.Status().ComputePasses;
        clock.Restart();
        while (clock.Elapsed < measure)
        {
            if (Wait(TimeSpan.FromMilliseconds(Math.Min(1000, Math.Max(1, (measure - clock.Elapsed).TotalMilliseconds)))) is { } s) return s;
            samples.Add(sensors());
        }
        double score = (test.Status().ComputePasses - from) / clock.Elapsed.TotalSeconds;
        test.Stop();
        // A pass that was wrong at the very end still counts.
        if (ended.Wait(TimeSpan.FromSeconds(10)) && Outcome() is not TuneOutcome.Ok and var late) return Bad(late);
        if (!ended.IsSet) return Bad(TuneOutcome.DriverReset);
        if (score <= 0) return Bad(TuneOutcome.DriverReset);
        double Mean(Func<GpuReading, double> pick) { var v = samples.Select(pick).Where(double.IsFinite).ToList(); return v.Count == 0 ? double.NaN : v.Average(); }
        return new(TuneOutcome.Ok, score, Mean(r => r.PowerW), Mean(r => r.Temperature), Mean(r => r.Hotspot), Mean(r => r.FanRpm), Mean(r => r.ClockMhz));

        TuneOutcome Outcome() => test.Status().ComputeErrors > 0 ? TuneOutcome.Errors : reason switch
        {
            GpuStressStop.Error => TuneOutcome.Errors, GpuStressStop.DeviceLost or GpuStressStop.Failed or GpuStressStop.Hung => TuneOutcome.DriverReset, GpuStressStop.Temperature => TuneOutcome.TooHot, GpuStressStop.SensorLost => TuneOutcome.Cancelled, _ => TuneOutcome.Ok,
        };
        static TuneRun Bad(TuneOutcome o) => new(o, 0, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);
        TuneRun? Wait(TimeSpan time)
        {
            if (WaitHandle.WaitAny([ended.WaitHandle, token.WaitHandle], time) == WaitHandle.WaitTimeout) return null;
            if (token.IsCancellationRequested) return Bad(TuneOutcome.Cancelled);
            return Bad(Outcome() is TuneOutcome.Ok ? TuneOutcome.DriverReset : Outcome());
        }
    }
}

/// <summary>
/// Survives a frozen PC. The marker is on disk before the first voltage change; while it exists, the next logon and the
/// next start of Volt put the card back to factory settings.
/// </summary>
public static class GpuTuneGuard
{
    public const string RecoverArgument = "--gpu-recover=";
    /// <summary>Held by the Volt that changes the card, see <see cref="Volt.Core.Files.OnlyOnce"/>.</summary>
    public const string Name = "graphics card";
    private const string RunOnce = @"Software\Microsoft\Windows\CurrentVersion\RunOnce", Entry = "VoltGpuRecover";

    public static void Arm(string marker, string executable)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        using (var file = new FileStream(marker, FileMode.Create, FileAccess.Write))
        {
            file.Write(System.Text.Encoding.UTF8.GetBytes(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            file.Flush(flushToDisk: true);
        }
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunOnce);
        key.SetValue(Entry, $"\"{executable}\" \"{RecoverArgument}{marker}\"");
        key.Flush();
    }

    public static void Disarm(string marker)
    {
        File.Delete(marker);
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunOnce, writable: true);
        key?.DeleteValue(Entry, throwOnMissingValue: false);
    }

    /// <summary>True when a run was interrupted (its process is gone).</summary>
    public static bool Interrupted(string marker)
    {
        try
        {
            if (!File.Exists(marker)) return false;
            if (!int.TryParse(File.ReadAllText(marker), out int pid) || pid == Environment.ProcessId) return pid != Environment.ProcessId;
            using var p = Process.GetProcessById(pid);
            return !p.ProcessName.StartsWith("Volt", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return true; } // no such process
        catch (IOException) { return false; }
    }

    /// <summary>Resets the card after an interrupted run. The marker stays when the driver does not accept the reset, so the next start tries again.</summary>
    public static bool Recover(string marker, TimeSpan patience)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            try
            {
                // In the running app the shared session is used: a second one would disturb the sensors.
                using var tuning = AmdTuning.Shared ?? AmdTuning.Open();
                if (tuning is not null)
                {
                    tuning.ResetToFactory();
                    Disarm(marker);
                    return true;
                }
            }
            catch (Exception) { /* the driver may still be loading */ }
            if (clock.Elapsed < patience) Thread.Sleep(2000);
        }
        while (clock.Elapsed < patience);
        return false;
    }
}
