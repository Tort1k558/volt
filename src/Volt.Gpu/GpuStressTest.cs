using System.IO;
using System.Diagnostics;
using Vortice.Direct3D11;

namespace Volt.Gpu;

public sealed class GpuStressOptions
{
    public bool Compute { get; init; } = true;
    public bool Vram { get; init; } = true;
    /// <summary>Share of currently free video memory to test, 0.1..0.9.</summary>
    public double VramShare { get; init; } = 0.7;
    public TimeSpan Duration { get; init; } = TimeSpan.FromMinutes(10);
    public double TemperatureLimit { get; init; } = 90;
    public bool StopOnError { get; init; } = true;
    /// <summary>Small pieces of work with irregular pauses instead of a constant load: the card boosts to its highest clocks, as in games.</summary>
    public bool Bursts { get; init; }
    /// <summary>Rest and full load in turn, together with the processor.</summary>
    public bool Jumps { get; init; }
    /// <summary>A temperature that does not move for this long is not believed; null for the short steps of the automatic tuning.</summary>
    public TimeSpan? SensorStuck { get; init; }
    /// <summary>A call to the driver that has not come back for this long hangs. What merely takes long is given up after ten seconds already.</summary>
    public TimeSpan HangLimit { get; init; } = TimeSpan.FromMinutes(1);
}

public enum GpuStressStop { None, User, TimeLimit, Error, Temperature, DeviceLost, Failed, SensorLost, Hung }

public sealed class GpuStressStatus
{
    public TimeSpan Elapsed { get; init; }
    public long ComputePasses { get; init; }
    public long ComputeErrors { get; init; }
    public long VramPasses { get; init; }
    public long VramErrors { get; init; }
    public long VramBytes { get; init; }
    public double? Temperature { get; init; }
    /// <summary>The temperature was known at least once; otherwise the limit had nothing to go by.</summary>
    public bool TemperatureSeen { get; init; }
    public bool Running { get; init; }
    public GpuStressStop StopReason { get; init; }
    public string? Detail { get; init; }
}

/// <summary>
/// GPU stability test. Compute: the same workload runs every pass and its output is compared bit for bit with
/// the first pass — a correctly working GPU is deterministic, so any difference is a computation error.
/// Video memory: all blocks are filled with patterns of their own and only then verified on the GPU.
/// Every check also counts how much it has looked at, so work the driver has left out is not taken for a pass.
/// </summary>
public sealed class GpuStressTest : IDisposable
{
    private const uint ComputeGroups = 4096, Iterations = 4096;
    private const long VramBlock = 256L << 20;
    /// <summary>Direct3D allows 65535 groups at once; a whole block would be 262144.</summary>
    private const uint MostGroups = 32768;

    private readonly GpuAdapterInfo _adapter;
    private readonly GpuStressOptions _options;
    private readonly Func<double?> _temperature;
    private readonly CancellationTokenSource _cts = new();
    private readonly Volt.Core.Sampling.AwakeClock _clock = new();
    private Thread? _thread;
    private long _computePasses, _computeErrors, _vramPasses, _vramErrors, _vramBytes;
    private volatile GpuStressStop _stop;
    private string? _detail;
    private double? _lastTemperature;
    private volatile bool _temperatureSeen, _hung;
    private readonly ManualResetEventSlim _over = new();
    private long _beat;
    private readonly Volt.Core.Sampling.TemperatureGuard _guard;

    public GpuStressTest(GpuAdapterInfo adapter, GpuStressOptions options, Func<double?>? temperature = null)
    {
        _adapter = adapter;
        _options = options;
        _temperature = temperature ?? (() => null);
        _guard = new(options.TemperatureLimit, Volt.Core.Sampling.TemperatureGuard.Silence, options.SensorStuck);
    }

    public event Action<GpuStressStop>? Stopped;

    // Test hooks: a small amount of work on the software adapter with one flipped bit.
    internal string Damage { get; init; } = "";
    /// <summary>Called on the thread that speaks to the driver, with the number of passes so far.</summary>
    internal Action<long>? BeforePass { get; init; }
    internal uint WorkGroups { get; init; } = ComputeGroups;
    internal int VramBlocks { get; init; } = int.MaxValue;

    private static void Flip(GpuDevice gpu, ID3D11UnorderedAccessView view)
    {
        gpu.Context.CSSetShader(gpu.Shader("damage", Shaders.Damage));
        gpu.Context.CSSetUnorderedAccessView(0, view, 0);
        gpu.Context.Dispatch(1, 1, 1);
    }

    public bool IsRunning => _clock.IsRunning;

    public void Start()
    {
        _clock.Start();
        _thread = new Thread(Run) { IsBackground = true, Name = "Volt.GpuStress" };
        _thread.Start();
        new Thread(Watch) { IsBackground = true, Name = "Volt.GpuStress.Watch" }.Start();
    }

    /// <summary>
    /// Only looks whether the work moves on. The temperature stays with the thread that makes the load: when reading it hangs, the load
    /// ends as well.
    /// </summary>
    private void Watch()
    {
        long beat = -1;
        var still = Volt.Core.Sampling.AwakeClock.StartNew();
        while (!_over.Wait(200))
        {
            if (Interlocked.Read(ref _beat) is var now && now != beat) { beat = now; still.Restart(); continue; }
            if (still.Elapsed < _options.HangLimit) continue;
            _hung = true;
            Volt.Core.Sampling.LostWorkers.Add(_thread!);
            if (_stop is not (GpuStressStop.Error or GpuStressStop.DeviceLost)) (_stop, _detail) = (GpuStressStop.Hung, null);
            _cts.Cancel();
            RaiseStopped();
            return;
        }
    }
    private void Beat() => Interlocked.Increment(ref _beat);

    public void Stop() => Finish(GpuStressStop.User);

    private void Finish(GpuStressStop reason, string? detail = null)
    {
        if (_stop != GpuStressStop.None) return;
        _detail = detail;
        _stop = reason;
        _cts.Cancel();
    }

    private void Run()
    {
        GpuDevice? device = null;
        try
        {
            using var gpu = device = GpuDevice.Create(_adapter);
            var ctx = gpu.Context;
            Beat();
            using var cb = gpu.Constants(new FmaParams { Iter = Iterations, Seed = 0.25f });
            using var reference = gpu.StructuredBuffer(ComputeGroups * Shaders.Group * 4L, 4);
            using var current = gpu.StructuredBuffer(ComputeGroups * Shaders.Group * 4L, 4);
            using var errors = gpu.StructuredBuffer(16, 4);
            using var refUav = gpu.Uav(reference);
            using var curUav = gpu.Uav(current);
            using var errUav = gpu.Uav(errors);

            var blocks = new List<(ID3D11Buffer Buffer, ID3D11UnorderedAccessView View)>();
            if (_options.Vram)
            {
                var (free, total) = SharedMemory.Now();
                long target = SharedMemory.Target(gpu.AvailableVideoMemory(), _options.VramShare, gpu.Info.Integrated, free, total);
                try
                {
                    for (long allocated = 0; (blocks.Count == 0 || allocated + VramBlock <= target) && blocks.Count < VramBlocks; allocated += VramBlock)
                    {
                        var b = gpu.StructuredBuffer(VramBlock, 4);
                        try { blocks.Add((b, gpu.Uav(b))); Beat(); }
                        catch (Exception) { b.Dispose(); throw; }
                    }
                }
                catch (Exception) when (!Lost(gpu))
                {
                    // Out of video memory: test what was allocated.
                }
                _vramBytes = blocks.Count * VramBlock;
            }

            if (_options.Compute)
            {
                RunLoad(gpu, cb, refUav, WorkGroups);
                gpu.WaitIdle();
            }

            uint pass = 0;
            var random = new Random(1);
            var lastCheck = Stopwatch.StartNew();
            // Also between two blocks: a pass over a large video memory can take its time.
            void Guard()
            {
                if (lastCheck.ElapsedMilliseconds < 500) return;
                lastCheck.Restart();
                double? t = null;
                try { t = _temperature(); } catch (Exception) { }
                _lastTemperature = t;
                if (t is not null) _temperatureSeen = true;
                var answer = _guard.Check(t, _clock.Elapsed);
                if (answer != Volt.Core.Sampling.GuardAnswer.GoOn) Finish(answer == Volt.Core.Sampling.GuardAnswer.TooHot ? GpuStressStop.Temperature : GpuStressStop.SensorLost);
            }
            while (!_cts.IsCancellationRequested)
            {
                if (_options.Compute)
                {
                    for (int r = 0; r < (_options.Jumps ? 1 : 4) && !_cts.IsCancellationRequested; r++) // the temperature is looked at after each rest
                    {
                        if (_options.Jumps) { Volt.Core.Sampling.LoadRhythm.Wait(_cts.Token); if (_cts.IsCancellationRequested) break; }
                        BeforePass?.Invoke(_computePasses);
                        if (Damage == "lost" && _computePasses == 2) new SharpGen.Runtime.Result(unchecked((int)0x887A0005)).CheckError();
                        uint groups = _options.Bursts ? (uint)random.Next(64, 1024) : WorkGroups;
                        if (_options.Bursts && random.Next(3) == 0) _cts.Token.WaitHandle.WaitOne(random.Next(1, 25));
                        RunLoad(gpu, cb, curUav, groups, Damage == "step");
                        if (Damage == "compute" || Damage == "once" && _computePasses == 2) Flip(gpu, curUav);
                        ctx.ClearUnorderedAccessView(errUav, new Vortice.Mathematics.Int4(0, 0, 0, 0));
                        ctx.CSSetShader(gpu.Shader("compare", Shaders.Compare));
                        ctx.CSSetUnorderedAccessView(0, refUav, 0);
                        ctx.CSSetUnorderedAccessView(1, curUav, 0);
                        ctx.CSSetUnorderedAccessView(2, errUav, 0);
                        ctx.Dispatch(groups, 1, 1);
                        var found = gpu.Read(errors, 3);
                        uint bad = found[0];
                        Complete(found[2], groups * Shaders.Group, gpu);
                        Interlocked.Increment(ref _computePasses);
                        Beat();
                        if (bad > 0)
                        {
                            Interlocked.Add(ref _computeErrors, bad);
                            if (_options.StopOnError) Finish(GpuStressStop.Error, $"compute: {bad} wrong results in pass {_computePasses}");
                        }
                    }
                }

                if (blocks.Count > 0 && !_cts.IsCancellationRequested)
                {
                    pass++;
                    const uint elements = (uint)(VramBlock / 4);
                    // Each block has a pattern of its own: two addresses that end up in the same place are noticed. And nothing is
                    // verified before everything is filled, so the data has to be kept and cannot come from a cache.
                    void Each(string shader, string code, int block, uint seed)
                    {
                        ctx.CSSetShader(gpu.Shader(shader, code));
                        ctx.CSSetUnorderedAccessView(0, blocks[block].View, 0);
                        for (uint at = 0; at < elements; at += MostGroups * Shaders.Group)
                        {
                            using var part = gpu.Constants(new PatternParams { Seed = seed, Offset = at });
                            ctx.CSSetConstantBuffer(0, part);
                            ctx.Dispatch(MostGroups, 1, 1);
                        }
                    }
                    uint Seed(int block) => pass * 2654435761u + (uint)block * 0x9E3779B1u;
                    for (int k = 0; k < blocks.Count && !_cts.IsCancellationRequested; k++)
                    {
                        Each("fill", Shaders.Fill, k, Seed(k));
                        if (Damage == "vram") Flip(gpu, blocks[k].View);
                        gpu.WaitIdle();
                        Beat();
                        Guard();
                    }
                    if (Damage == "alias" && blocks.Count > 1) ctx.CopyResource(blocks[0].Buffer, blocks[1].Buffer);
                    for (int k = 0; k < blocks.Count && !_cts.IsCancellationRequested; k++)
                    {
                        ctx.ClearUnorderedAccessView(errUav, new Vortice.Mathematics.Int4(0, -1, 0, 0));
                        ctx.CSSetUnorderedAccessView(1, errUav, 0);
                        Each("verify", Shaders.Verify, k, Seed(k));
                        var err = gpu.Read(errors, 3);
                        Complete(err[2], elements, gpu);
                        Beat();
                        Guard();
                        if (err[0] > 0)
                        {
                            Interlocked.Add(ref _vramErrors, err[0]);
                            if (_options.StopOnError) Finish(GpuStressStop.Error, $"video memory: {err[0]} wrong words, first at offset {err[1] * 4L:N0} of block {k}");
                        }
                    }
                    if (_cts.IsCancellationRequested && _vramErrors == 0) break; // not a complete pass
                    Interlocked.Increment(ref _vramPasses);
                }

                Guard();
                if (_clock.Elapsed >= _options.Duration) Finish(GpuStressStop.TimeLimit);
            }

            foreach (var (b, v) in blocks) { v.Dispose(); b.Dispose(); }
            // Report the result now: releasing the device and gigabytes of video memory can take seconds.
            RaiseStopped();
        }
        catch (Exception ex)
        {
            // Only a card that stopped answering is blamed; a missing shader compiler or too little memory is not its fault.
            Finish(ex is TimeoutException || device is not null && Lost(device) || ex is SharpGen.Runtime.SharpGenException { HResult: >= unchecked((int)0x887A0005) and <= unchecked((int)0x887A0007) } ? GpuStressStop.DeviceLost : GpuStressStop.Failed, ex.Message);
        }
        finally
        {
            _over.Set();
            RaiseStopped();
        }
    }

    private int _stoppedRaised;

    private void RaiseStopped()
    {
        if (Interlocked.Exchange(ref _stoppedRaised, 1) == 1) return;
        _clock.Stop();
        if (_stop == GpuStressStop.None) _stop = GpuStressStop.User;
        Stopped?.Invoke(_stop);
    }

    private static bool Lost(GpuDevice gpu)
    {
        try { return gpu.Device.DeviceRemovedReason.Failure; }
        catch (Exception) { return true; }
    }

    private static void Complete(uint seen, uint expected, GpuDevice gpu)
    {
        if (seen != expected && !Lost(gpu)) throw new InvalidOperationException($"The driver carried out only {seen:N0} of {expected:N0} checks.");
    }

    private static void RunLoad(GpuDevice gpu, ID3D11Buffer cb, ID3D11UnorderedAccessView target, uint groups, bool damaged = false)
    {
        var ctx = gpu.Context;
        ctx.CSSetShader(damaged ? gpu.Shader("chaos-damaged", Shaders.ChaosDamaged) : gpu.Shader("chaos", Shaders.Chaos));
        ctx.CSSetConstantBuffer(0, cb);
        ctx.CSSetUnorderedAccessView(0, target, 0);
        ctx.Dispatch(groups, 1, 1);
    }

    public GpuStressStatus Status() => new()
    {
        Elapsed = _clock.Elapsed,
        ComputePasses = Interlocked.Read(ref _computePasses),
        ComputeErrors = Interlocked.Read(ref _computeErrors),
        VramPasses = Interlocked.Read(ref _vramPasses),
        VramErrors = Interlocked.Read(ref _vramErrors),
        VramBytes = _vramBytes,
        Temperature = _lastTemperature,
        TemperatureSeen = _temperatureSeen,
        Running = _clock.IsRunning,
        StopReason = _stop,
        Detail = _detail,
    };

    public void Dispose()
    {
        Finish(GpuStressStop.User);
        if (!_hung) _thread?.Join(TimeSpan.FromSeconds(15));
        if (_thread is { IsAlive: true } lost) { if (!_hung) Volt.Core.Sampling.LostWorkers.Add(lost); return; } // it still needs the token
        _cts.Dispose();
    }
}
