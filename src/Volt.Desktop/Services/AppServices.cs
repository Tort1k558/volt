using System.IO;
using System.Reflection;
using Volt.Bench;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Storage;
using Volt.Windows.Inventory;
using Volt.Windows.Interop;
using Volt.Windows.Sources;

namespace Volt.Desktop.Services;

/// <summary>Long-lived services shared by all screens. Created once at start-up.</summary>
public sealed class AppServices : IDisposable
{
    private ConfigSnapshot? _snapshot;
    private CpuDetails? _cpu;

    public AppServices(AppSettings settings, VoltDatabase database, SensorHub hub, LhmSource lhm, Volt.Windows.Frames.PresentMonCapture capture, Volt.Windows.Frames.FrameSource frames)
    {
        Capture = capture;
        Frames = frames;
        Settings = settings;
        Database = database;
        Hub = hub;
        Lhm = lhm;
        Recorder = new SessionRecorder(database);
        Activity = new Volt.Windows.Frames.ActivitySampler(() => frames.CurrentTarget);
        GpuUsers = new Volt.Windows.Frames.GpuUsers(() => frames.CurrentTarget);
        BlackBox = new BlackBox(this);
        Activity.Sampled += a => Recorder.OnActivity(a with { OffsetMs = a.OffsetMs - hub.ClockOriginQpcMs });
        hub.FrameReady += Recorder.OnFrame;
    }

    /// <summary>Windows can hardly promise any more memory; programs may close at any moment.</summary>
    public bool MemoryLow { get; set; }
    /// <summary>A line for the overlay that goes away by itself.</summary>
    public (string Text, DateTime UntilUtc) Notice { get; set; }
    /// <summary>The part of the recording the player is measuring, and what came out of the last one; the overlay shows both.</summary>
    public RunMeter Run { get; } = new();
    public (string Text, DateTime UntilUtc) RunResult { get; set; }
    public AppSettings Settings { get; }
    public VoltDatabase Database { get; }
    public SensorHub Hub { get; }
    public LhmSource Lhm { get; }
    public SessionRecorder Recorder { get; }
    /// <summary>What the game and other programs do; runs only while frames are recorded.</summary>
    public Volt.Windows.Frames.ActivitySampler Activity { get; }
    /// <summary>Who else uses the graphics card; runs together with <see cref="Activity"/>.</summary>
    public Volt.Windows.Frames.GpuUsers GpuUsers { get; }
    public BlackBox BlackBox { get; }
    public Volt.Windows.Frames.PresentMonCapture Capture { get; }
    public Volt.Windows.Frames.FrameSource Frames { get; }
    private int _captureUsers;

    // ---- the game in front or not ----
    private readonly Volt.Core.Analysis.AwayTime _away = new();
    private System.Threading.Timer? _front;
    private double _awaySince = double.NaN;
    /// <summary>Shorter glances at another window are not worth a note in the recording.</summary>
    private const double NoteAwayMs = 3000;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);

    private void LookAtFront()
    {
        if (GetForegroundWindow() is var window && window != IntPtr.Zero && GetWindowThreadProcessId(window, out int process) != 0) _away.Seen(Volt.Windows.Frames.PresentMonCapture.NowQpcMs(), process);
    }

    /// <summary>Whether a frame says something about the game: not while it was minimised or the player was in another window.</summary>
    /// <remarks>A "frame" of half a minute is a sleeping PC or a halted program; one of them would ruin the average of an hour.</remarks>
    public bool Counts(Volt.Windows.Frames.PresentFrame f) => f.FrameTimeMs < 30_000 && !_away.During(f.ProcessId, f.QpcMs, f.QpcMs + f.FrameTimeMs);

    /// <summary>Notes a pause in the recording, so that the gap in the chart explains itself.</summary>
    private void NoteAway(Volt.Windows.Frames.PresentFrame f, bool counts)
    {
        if (!counts) { if (double.IsNaN(_awaySince)) _awaySince = f.QpcMs; return; }
        if (!double.IsNaN(_awaySince) && f.QpcMs - _awaySince >= NoteAwayMs)
            Recorder.AddMarker(Volt.Desktop.Infrastructure.Loc.T("frames.away"), _awaySince - Hub.ClockOriginQpcMs, f.QpcMs - Hub.ClockOriginQpcMs);
        _awaySince = double.NaN;
    }

    /// <summary>Starts PresentMon for a user (recording or overlay); it stops when the last user releases it.</summary>
    public bool AcquireCapture()
    {
        if (!Settings.CaptureFrames) return false;
        _captureUsers++;
        _front ??= new(_ => LookAtFront(), null, 0, 100);
        return Capture.Running || Capture.Start();
    }

    public void ReleaseCapture()
    {
        if (_captureUsers > 0) _captureUsers--;
        if (_captureUsers > 0) return;
        Capture.Stop();
        _front?.Dispose();
        _front = null;
        _away.Reset();
        _awaySince = double.NaN;
    }

    /// <summary>Windows shows the frames of games to administrators and to the group "Performance Log Users" only.</summary>
    public bool SeesFrames => Elevated || InLogUsers.Value;
    private static readonly Lazy<bool> InLogUsers = new(() =>
    {
        try { using var me = System.Security.Principal.WindowsIdentity.GetCurrent(); return new System.Security.Principal.WindowsPrincipal(me).IsInRole(new System.Security.Principal.SecurityIdentifier("S-1-5-32-559")); }
        catch (Exception) { return false; }
    });

    public static string AppVersion { get; } =
        typeof(AppServices).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.1.0";

    /// <summary>Pictures for the website: the sensors and parts of a made-up PC, because a server has none worth showing.</summary>
    public bool Example { get; private init; }
    public bool KernelDriverAvailable => Example || Lhm.DriverAvailable;
    /// <summary>The sensors of the processor are read with instructions that only Intel and AMD have. Told also when Windows translates Volt.</summary>
    public static bool Arm { get; } = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture is System.Runtime.InteropServices.Architecture.Arm64;
    /// <summary>Never sends anybody after a driver that cannot help.</summary>
    internal static string AccessKey(string key, bool arm) => arm ? "access.arm" : key;
    public bool Elevated { get; } = ProcessInfo.IsElevated();
    private HealthFindings? _findings;
    /// <summary>The result of all checks, one for all pages.</summary>
    public HealthFindings Findings => _findings ??= new(this);

    /// <summary>Raised on any thread when a session is created, finished, edited or deleted.</summary>
    public event Action? SessionsChanged;
    public void NotifySessionsChanged() => SessionsChanged?.Invoke();

    /// <summary>Raised when recording starts or stops, on any thread.</summary>
    public event Action? RecordingChanged;
    public void NotifyRecordingChanged() => RecordingChanged?.Invoke();

    /// <summary>Where a damaged database was moved at start (shown to the user once), or null.</summary>
    public static string? BrokenDatabase { get; private set; }

    /// <summary>
    /// The recordings, or an empty stand-in where they cannot be kept. Those of a newer Volt are an error in a chosen folder too: they were
    /// called a drive that is not connected, and new recordings went somewhere else.
    /// </summary>
    internal static (VoltDatabase Database, string? Broken) OpenDatabase(AppSettings settings)
    {
        string dir = settings.EffectiveDataDirectory;
        VoltDatabase db;
        string? broken;
        try
        {
            db = VoltDatabase.OpenOrRecover(dir, out broken);
        }
        catch (Exception ex) when (dir != AppSettings.DefaultDirectory && ex is not NewerDatabaseException)
        {
            // A custom directory that is not available: the default one for this time.
            settings.FolderMissing = true;
            try { db = VoltDatabase.OpenOrRecover(AppSettings.DefaultDirectory, out broken); }
            catch (Exception again) when (VoltDatabase.CannotWrite(again)) { (db, broken) = (VoltDatabase.OpenWithoutSaving(AppSettings.DefaultDirectory), null); }
        }
        catch (Exception ex) when (VoltDatabase.CannotWrite(ex)) { (db, broken) = (VoltDatabase.OpenWithoutSaving(dir), null); }
        return (db, broken);
    }

    public static AppServices Create(AppSettings settings, bool example = false)
    {
        var (db, broken) = OpenDatabase(settings);
        BrokenDatabase = broken;
        Volt.Windows.Drivers.DriverUpdater.StateFile = Path.Combine(settings.EffectiveDataDirectory, "update-block.json");
        Volt.Windows.Inventory.DriveMemory.StateFile = Path.Combine(settings.EffectiveDataDirectory, "drives.json");

        Volt.Windows.Inventory.UsbWatch.Start();
        var lhm = new LhmSource();
        var capture = new Volt.Windows.Frames.PresentMonCapture();
        var frames = new Volt.Windows.Frames.FrameSource(capture) { Ordinary = GameRules.IsOrdinary };
        var network = new NetworkSource(() => settings.PingHost);
        var hub = new SensorHub(example ? [new Volt.Core.Testing.TraceSource(Volt.Core.Testing.DemoData.Sensors())] : [new WindowsNativeSource(), lhm, new StorageHealthSource(), frames, network], settings.PeriodMs);
        var services = new AppServices(settings, db, hub, lhm, capture, frames) { Example = example };
        frames.TargetReplaced += qpcMs => _ = Task.Run(() =>
        {
            if (!services.Recorder.IsRecording) return;
            services.Recorder.ForgetFramesBefore(qpcMs - hub.ClockOriginQpcMs);
            services.Run.Reset(); // it was measuring another program
            services.BlackBox.Forget();
        });
        // Frames of the reported application go into the current recording with their exact times.
        capture.FrameReceived += f =>
        {
            if (!services.Recorder.IsRecording || f.ProcessId != frames.CurrentTarget) return;
            bool counts = services.Counts(f);
            services.NoteAway(f, counts);
            if (!counts) return;
            services.Recorder.OnPresentFrame(f.QpcMs - hub.ClockOriginQpcMs, f.FrameTimeMs, f.GpuBusyMs, f.DisplayLatencyMs, f.CpuBusyMs);
            services.Run.Frame(f.QpcMs, f.FrameTimeMs);
        };
        return services;
    }

    public ConfigSnapshot Snapshot(bool refresh = false, bool includeDrivers = false)
    {
        if (Example) return _snapshot ??= Volt.Core.Testing.DemoData.Snapshot(DateTime.UtcNow);
        if (_snapshot is null || refresh || (includeDrivers && _snapshot.Drivers.Count == 0))
            _snapshot = InventoryService.Capture(KernelDriverAvailable, includeDrivers);
        return _snapshot;
    }

    /// <summary>
    /// The parts stay the same for days; the charger, the power plan and the screen do not. Not for the thread of the window:
    /// Windows takes 0.2 s to tell its power mode.
    /// </summary>
    public ConfigSnapshot SnapshotNow() => Snapshot().With(InventoryService.ReadConditions(KernelDriverAvailable));

    public CpuDetails Cpu(bool refresh = false)
    {
        if (_cpu is null || refresh) _cpu = ExtendedInventory.ReadCpu();
        return _cpu;
    }

    public CacheSizes CacheSizes()
    {
        var cpu = Cpu();
        long l1 = cpu.CacheInstance(1), l2 = cpu.CacheInstance(2), l3 = cpu.CacheInstance(3);
        int l3Count = cpu.Caches.Where(c => c.Level == 3).Sum(c => c.Count);
        return new CacheSizes(
            l1 > 0 ? l1 : Volt.Bench.CacheSizes.Fallback.L1Data,
            l2 > 0 ? l2 : Volt.Bench.CacheSizes.Fallback.L2,
            l3 > 0 ? l3 : Volt.Bench.CacheSizes.Fallback.L3,
            Math.Max(1, l3Count));
    }

    /// <summary>Fans that stand still although it is hot; whoever asks why the PC is hot has to hear of them.</summary>
    public IReadOnlyList<string> StoppedFans { get; set; } = [];
    private Task<TemperatureLimits>? _limits;
    /// <summary>Asked once, after the sensors have started.</summary>
    public Task<TemperatureLimits> LimitsAsync() => _limits ??= Task.Run(() => TemperatureLimits.Read(Snapshot().Cpu.Name, Lhm.ProcessorLimit, Hub.Devices));
    /// <summary>What is known at this moment.</summary>
    public TemperatureLimits Limits => _limits is { IsCompletedSuccessfully: true } known ? known.Result : TemperatureLimits.Unknown;

    /// <summary>Current CPU temperature from the live buffer, or null when no sensor delivers it.</summary>
    public double? CpuTemperature()
    {
        var metrics = Hub.Metrics;
        var live = Hub.Live.Snapshot();
        for (int i = 0; i < metrics.Count && i < live.Length; i++)
            if (metrics[i].Role == MetricRole.CpuTemperature && live[i].Status == SampleStatus.Ok)
                return live[i].Value;
        return null;
    }

    public long AvailableMemoryBytes()
    {
        var metrics = Hub.Metrics;
        var live = Hub.Live.Snapshot();
        for (int i = 0; i < metrics.Count && i < live.Length; i++)
            if (metrics[i].Role == MetricRole.RamAvailable && live[i].Status == SampleStatus.Ok)
                return (long)(live[i].Value * 1024 * 1024);
        var info = GC.GetGCMemoryInfo();
        return Math.Max(0, info.TotalAvailableMemoryBytes - info.MemoryLoadBytes);
    }

    public string DataDirectory => Path.GetDirectoryName(Database.FilePath)!;

    public void Dispose()
    {
        try { if (Recorder.IsRecording) Recorder.Stop(); } catch (Exception) { /* closing */ }
        _front?.Dispose();
        BlackBox.Dispose();
        Activity.Dispose();
        Recorder.Dispose();
        Capture.Dispose();
        Hub.Dispose();
        Database.Dispose();
    }
}
