using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Volt.Bench;

public sealed class StressOptions
{
    public bool Cpu { get; init; } = true;
    public bool Memory { get; init; } = true;
    /// <summary>Share of currently available physical memory to test, 0.1..0.9.</summary>
    public double MemoryShare { get; init; } = 0.6;
    /// <summary>Never leave less than this much physical memory to the rest of the system.</summary>
    public long MemoryReserveBytes { get; init; } = 2L << 30;
    public TimeSpan Duration { get; init; } = TimeSpan.FromMinutes(10);
    public bool StopOnError { get; init; } = true;
    /// <summary>Stops the test when the reported CPU temperature reaches this value, °C.</summary>
    public double TemperatureLimit { get; init; } = 95;
    /// <summary>The test ends when a temperature that was known is missing for this long.</summary>
    public TimeSpan SensorSilence { get; init; } = Volt.Core.Sampling.TemperatureGuard.Silence;
    /// <summary>And when it has not changed for this long.</summary>
    public TimeSpan SensorStuck { get; init; } = Volt.Core.Sampling.TemperatureGuard.Stuck;
    public int Threads { get; init; } = Environment.ProcessorCount;
    /// <summary>
    /// Only one core works at a time and therefore boosts to its highest clock. Too low a voltage shows here first; under
    /// full load all cores run slower and may pass.
    /// </summary>
    public bool OneCoreAtATime { get; init; }
    /// <summary>All processors rest and load together in the rhythm of <see cref="Volt.Core.Sampling.LoadRhythm"/>.</summary>
    public bool Jumps { get; init; }
    /// <summary>Time per core before the next one; null = fitted to the duration.</summary>
    public TimeSpan? CoreTime { get; init; }
    /// <summary>How long the end waits for a worker that no longer answers. A piece of work takes a fraction of a second, on a busy PC some seconds.</summary>
    public TimeSpan HangLimit { get; init; } = TimeSpan.FromMinutes(2);
}

/// <summary>Not one result came twice, although nothing else was running.</summary>
public sealed class UnstableProcessorException() : InvalidOperationException("The processor gives a different result every time.");

public enum StressStopReason { None = 0, User = 1, TimeLimit = 2, Error = 3, Temperature = 4, OutOfMemory = 5, SensorLost = 6, Hung = 7 }

/// <param name="Core">Physical core counted from 0 as in the BIOS; -1 = unknown.</param>
public sealed record StressError(DateTime Utc, string Worker, string Kind, string Detail, int Core = -1);

public sealed class StressStatus
{
    public TimeSpan Elapsed { get; init; }
    public long CpuChunks { get; init; }
    public long MemoryPasses { get; init; }
    public long MemoryBytesTested { get; init; }
    public long MemoryBytesAllocated { get; init; }
    /// <summary>Memory that was written and read at least once.</summary>
    public long MemoryBytesCovered { get; init; }
    /// <summary>The temperature was known at least once; otherwise the limit had nothing to go by.</summary>
    public bool TemperatureSeen { get; init; }
    public int Errors { get; init; }
    /// <summary>Those of them that were wrong data in memory; the others are wrong results of the processor.</summary>
    public int MemoryErrors { get; init; }
    public bool Running { get; init; }
    public StressStopReason StopReason { get; init; }
    public double? Temperature { get; init; }
    public IReadOnlyList<StressError> RecentErrors { get; init; } = [];
    public IReadOnlyList<int> FailedCores { get; init; } = [];
    /// <summary>Core under test and number of cores when they are tested one by one.</summary>
    public int Core { get; init; } = -1;
    public int Cores { get; init; }
    /// <summary>Cores that have had at least one check when they are tested one by one.</summary>
    public int CoresChecked { get; init; }
    /// <summary>Part of the processor time the test asked for and really got, 0..1. Other programs take the rest.</summary>
    public double Share { get; init; } = 1;
}

/// <summary>
/// Stability test. CPU workers repeat deterministic integer, floating-point and 256-bit vector kernels and compare every
/// result with a reference computed before the load starts; any mismatch is a computation error. Memory workers write
/// patterns over a large block and read them back.
/// Protection: a time limit, a temperature limit (when a temperature is available), a manual stop and a memory
/// reserve that is never touched. The test changes no clocks, voltages or fan settings.
/// </summary>
public sealed class StressTest : IDisposable
{
    private const int MemoryBlockBytes = 64 << 20;

    private readonly StressOptions _options;
    private readonly Func<double?> _temperature;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Thread> _threads = [];
    private readonly List<NativeBuffer> _blocks = [];
    private readonly object _errorLock = new();
    private readonly List<StressError> _errors = [];
    private readonly Volt.Core.Sampling.AwakeClock _clock = new();
    private Thread? _watchdog;
    private long _cpuChunks, _memoryPasses, _memoryBytes;
    private int _errorCount, _memoryErrors;
    private volatile StressStopReason _stopReason;
    private double? _lastTemperature;
    private volatile bool _temperatureSeen, _hung;
    private long _covered;
    private bool[] _seen = [];
    private ulong[] _intReference = [];
    private ulong[] _floatReference = [];
    private ulong[] _vectorReference = [];
    /// <summary>Steps of the vector kernel per check, about as long as the two others together.</summary>
    private const int VectorSteps = 600_000;
    private readonly IReadOnlyList<int[]> _cores = CoreMap.Read();
    private readonly SortedSet<int> _failedCores = [];
    private readonly SortedSet<int> _checkedCores = [];
    private volatile int _core = -1;
    private TimeSpan _processorTime, _processorUsed;
    private readonly List<StressError> _early = [];

    /// <param name="temperature">Current CPU temperature in °C, or null when no sensor is available.</param>
    public StressTest(StressOptions options, Func<double?>? temperature = null)
    {
        _options = options;
        _temperature = temperature ?? (() => null);
    }

    public bool IsRunning => _clock.IsRunning;
    public event Action<StressStopReason>? Stopped;
    /// <summary>Raised on a worker thread before a core gets its turn (only one core at a time).</summary>
    public event Action<int>? CoreChanged;
    /// <summary>Test hook: results of this core are falsified.</summary>
    internal int DamageCore { get; set; } = -1;
    /// <summary>Test hook: the second pass over the reference of this seed is falsified.</summary>
    internal int DamageReference { get; set; } = -1;
    /// <summary>Test hook: called before every check.</summary>
    internal Action? BeforeCheck { get; set; }

    /// <param name="availableMemoryBytes">Free physical memory right now, as reported by the OS.</param>
    public void Start(long availableMemoryBytes)
    {
        if (IsRunning) throw new InvalidOperationException("Already running.");

        // References are computed on one thread before the load starts. Two passes that differ are an error already: a single
        // busy core runs at its highest clock, where too low a voltage shows first.
        const int seeds = 16;
        _intReference = new ulong[seeds];
        _floatReference = new ulong[seeds];
        _vectorReference = new ulong[seeds];
        for (int i = 0; i < seeds; i++)
        {
            int seed = i;
            _intReference[i] = Reference("integer", seed, () => Kernels.Integer((ulong)seed * 104729 + 1, Kernels.IntChunk / 4));
            _floatReference[i] = Reference("floating-point", seed, () => Kernels.Mandelbrot(seed).Checksum);
            _vectorReference[i] = Reference("AVX2/FMA", seed, () => Vector(seed));
        }

        if (_options.Memory)
        {
            long target = (long)(availableMemoryBytes * Math.Clamp(_options.MemoryShare, 0.1, 0.9));
            target = Math.Min(target, availableMemoryBytes - _options.MemoryReserveBytes);
            try
            {
                for (long allocated = 0; allocated + MemoryBlockBytes <= target; allocated += MemoryBlockBytes)
                    _blocks.Add(new NativeBuffer(MemoryBlockBytes));
            }
            catch (OutOfMemoryException)
            {
                // Keep what was allocated; the test continues with less memory.
            }
            if (_blocks.Count == 0) throw new OutOfMemoryException("Not enough available RAM for a memory test.");
        }

        _seen = new bool[_blocks.Count];
        _processorTime = ProcessorTime();
        _clock.Start();
        var token = _cts.Token;
        int threads = Math.Max(1, _options.Threads);
        int memoryWorkers = _blocks.Count == 0 ? 0 : _options.Cpu ? Math.Max(1, threads / 4) : threads;
        int cpuWorkers = _options.Cpu ? threads - (_options.Memory ? memoryWorkers : 0) : 0;
        if (_options.Cpu && cpuWorkers < 1) cpuWorkers = 1;
        if (_options.OneCoreAtATime) cpuWorkers = 1;

        for (int i = 0; i < cpuWorkers; i++)
        {
            int index = i;
            _threads.Add(new Thread(() => CpuWorker(index, token)) { IsBackground = true, Name = "Volt.Stress.Cpu", Priority = ThreadPriority.BelowNormal });
        }
        for (int i = 0; i < memoryWorkers; i++)
        {
            int index = i;
            _threads.Add(new Thread(() => MemoryWorker(index, memoryWorkers, token)) { IsBackground = true, Name = "Volt.Stress.Mem", Priority = ThreadPriority.BelowNormal });
        }
        foreach (var t in _threads) t.Start();

        _watchdog = new Thread(() => Watchdog(token)) { IsBackground = true, Name = "Volt.Stress.Watchdog", Priority = ThreadPriority.Highest };
        _watchdog.Start();
        foreach (var e in _early) Report(e.Worker, e.Kind, e.Detail);
    }

    private ulong Reference(string kind, int seed, Func<ulong> compute)
    {
        ulong a = compute(), b = compute();
        if (seed == DamageReference) b ^= 1;
        if (a == b) return a;
        _early.Add(new(DateTime.UtcNow, "CPU", kind, $"seed {seed}: {a:X16} and {b:X16} before the load started"));
        // The value that comes again is the right one.
        for (int k = 0; k < 10; k++) if (compute() is var c && (c == a || c == b)) return c;
        throw new UnstableProcessorException();
    }

    private static TimeSpan ProcessorTime() { using var me = Process.GetCurrentProcess(); return me.TotalProcessorTime; }

    private static ulong Vector(int seed)
    {
        var state = Kernels.ChaosStart(seed);
        Kernels.Chaos(state, VectorSteps);
        return Kernels.Checksum(state);
    }

    private TimeSpan Slice => _options.OneCoreAtATime
        ? _options.CoreTime ?? TimeSpan.FromSeconds(Math.Clamp(_options.Duration.TotalSeconds / (_cores.Count * 2), 10, 60))
        : TimeSpan.FromSeconds(10);

    private void CpuWorker(int index, CancellationToken token)
    {
        int i = index, core = -1, failures = 0;
        long turn = -1, checks = 0;
        var turnClock = Volt.Core.Sampling.AwakeClock.StartNew();
        var slice = Slice;
        ThreadPin? pin = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (_options.Jumps) { Volt.Core.Sampling.LoadRhythm.Wait(token); if (token.IsCancellationRequested) break; }
                // Every thread sits on one processor, so that an error has an address, and moves on after a while, so that
                // no processor is left to the memory threads for the whole test.
                // A turn ends by its own clock and never without a check: on a busy PC no core is skipped.
                if (turn < 0 || checks > 0 && turnClock.Elapsed >= slice)
                {
                    long now = ++turn;
                    checks = 0;
                    turnClock.Restart();
                    pin?.Dispose();
                    int processor = _options.OneCoreAtATime ? _cores[(int)(now % _cores.Count)][0] : (int)((index + now) % Environment.ProcessorCount); // beyond 64 a thread cannot be pinned and Windows places it
                    pin = ThreadPin.ToProcessor(processor);
                    core = pin.Pinned ? Enumerable.Range(0, _cores.Count).FirstOrDefault(c => _cores[c].Contains(processor), -1) : -1;
                    if (_options.OneCoreAtATime) { _core = core; try { CoreChanged?.Invoke(core); } catch (Exception) { /* not the fault of the processor */ } }
                }
                // From rest to full load: the jump is what a voltage that is just too low does not survive.
                if (_options.OneCoreAtATime && i % 200 == 199) token.WaitHandle.WaitOne(30);

                try
                {
                    BeforeCheck?.Invoke();
                    int seed = i % _intReference.Length;
                    ulong value = Kernels.Integer((ulong)seed * 104729 + 1, Kernels.IntChunk / 4);
                    if (value != _intReference[seed]) Report($"CPU #{index}", "integer", $"seed {seed}: expected {_intReference[seed]:X16}, got {value:X16}", core);
                    ulong fp = Kernels.Mandelbrot(seed).Checksum;
                    if (fp != _floatReference[seed]) Report($"CPU #{index}", "floating-point", $"tile {seed}: expected {_floatReference[seed]:X16}, got {fp:X16}", core);
                    ulong vector = Vector(seed);
                    if (core >= 0 && core == DamageCore) vector ^= 1;
                    if (vector != _vectorReference[seed]) Report($"CPU #{index}", "AVX2/FMA", $"seed {seed}: expected {_vectorReference[seed]:X16}, got {vector:X16}", core);
                    if (Kernels.HasWide)
                    {
                        int other = (seed + 1) % _vectorReference.Length;
                        double[] low = Kernels.ChaosStart(seed), high = Kernels.ChaosStart(other);
                        Kernels.ChaosWide(low, high, VectorSteps);
                        foreach (var (state, number) in new[] { (low, seed), (high, other) })
                            if (Kernels.Checksum(state) is var wide && wide != _vectorReference[number]) Report($"CPU #{index}", "AVX-512", $"seed {number}: expected {_vectorReference[number]:X16}, got {wide:X16}", core);
                    }
                }
                catch (Exception ex)
                {
                    // Nothing in here can fail on a sound processor. A wrong address or a wrong jump ends up here.
                    Report($"CPU #{index}", "exception", ex.GetType().Name, core);
                    if (++failures >= 100) return;
                }
                if (checks == 0 && core >= 0) lock (_errorLock) _checkedCores.Add(core);
                Interlocked.Increment(ref _cpuChunks);
                checks++;
                i++;
            }
        }
        finally { pin?.Dispose(); }
    }

    private unsafe void MemoryWorker(int index, int workers, CancellationToken token)
    {
        int pass = 0;
        while (!token.IsCancellationRequested)
        {
            for (int b = index; b < _blocks.Count && !token.IsCancellationRequested; b += workers)
            {
                var block = _blocks[b];
                ulong* p = (ulong*)block.Pointer;
                long words = block.Length / 8;
                int pattern = pass % 4;
                // The last pattern is the opposite of the one before: every bit has to change.
                ulong seed = (ulong)((pattern == 3 ? pass - 1 : pass) * 7919 + b);

                for (long w = 0; w < words; w++) p[w] = Pattern(pattern, seed, w, (ulong)p);
                for (long w = 0; w < words; w++)
                {
                    ulong expected = Pattern(pattern, seed, w, (ulong)p);
                    ulong now = p[w];
                    if (now != expected)
                    {
                        Report($"RAM #{index}", PatternName(pattern), $"block {b}, word {w}: expected {expected:X16}, got {now:X16}");
                        break;
                    }
                }
                Interlocked.Add(ref _memoryBytes, block.Length);
                if (!_seen[b]) { _seen[b] = true; Interlocked.Add(ref _covered, block.Length); } // one worker per block
            }
            Interlocked.Increment(ref _memoryPasses);
            pass++;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Pattern(int pattern, ulong seed, long word, ulong baseAddress) => pattern switch
    {
        // Own address: catches address-line faults that map two addresses to one cell.
        0 => baseAddress + (ulong)word * 8,
        // Walking ones.
        1 => 1UL << (int)((ulong)word + seed & 63),
        // Pseudo-random, different on every pass.
        2 => Mix(seed ^ (ulong)word),
        // Inverted pseudo-random: every bit flips relative to the previous pass.
        _ => ~Mix(seed ^ (ulong)word),
    };

    private static string PatternName(int pattern) => pattern switch { 0 => "address", 1 => "walking ones", 2 => "random", _ => "inverted random" };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Mix(ulong x)
    {
        x ^= x >> 33; x *= 0xFF51AFD7ED558CCDUL;
        x ^= x >> 33; x *= 0xC4CEB9FE1A85EC53UL;
        return x ^ (x >> 33);
    }

    private void Report(string worker, string kind, string detail, int core = -1)
    {
        lock (_errorLock)
        {
            if (_errors.Count < 1000) _errors.Add(new StressError(DateTime.UtcNow, worker, kind, detail, core));
            if (core >= 0) _failedCores.Add(core);
        }
        Interlocked.Increment(ref _errorCount);
        if (worker.StartsWith("RAM", StringComparison.Ordinal)) Interlocked.Increment(ref _memoryErrors);
        if (_options.StopOnError) RequestStop(StressStopReason.Error);
    }

    private void Watchdog(CancellationToken token)
    {
        var guard = new Volt.Core.Sampling.TemperatureGuard(_options.TemperatureLimit, _options.SensorSilence, _options.SensorStuck);
        while (!token.WaitHandle.WaitOne(500))
        {
            if (_clock.Elapsed >= _options.Duration)
            {
                RequestStop(StressStopReason.TimeLimit);
                break;
            }
            double? t = null;
            try { t = _temperature(); } catch (Exception) { /* no sensor */ }
            _lastTemperature = t;
            if (t is not null) _temperatureSeen = true;
            if (guard.Check(t, _clock.Elapsed) is var answer && answer != Volt.Core.Sampling.GuardAnswer.GoOn)
            {
                RequestStop(answer == Volt.Core.Sampling.GuardAnswer.TooHot ? StressStopReason.Temperature : StressStopReason.SensorLost);
                break;
            }
        }
    }

    private void RequestStop(StressStopReason reason)
    {
        if (_stopReason != StressStopReason.None) return;
        _stopReason = reason;
        _cts.Cancel();
        // The workers run below normal priority; on a busy PC they would take long to finish their last piece of work.
        foreach (var t in _threads)
            try { t.Priority = ThreadPriority.Normal; } catch (ThreadStateException) { /* already ended */ }
        // Joining happens on a separate thread so that a worker can request a stop without deadlocking.
        new Thread(Finish) { IsBackground = true }.Start();
    }

    public void Stop() => RequestStop(StressStopReason.User);

    private void Finish()
    {
        // A worker that never comes back would keep the test "running" for ever, and nobody would learn that something is wrong.
        var wait = Volt.Core.Sampling.AwakeClock.StartNew();
        foreach (var t in _threads) while (!t.Join(200)) if (wait.Elapsed >= _options.HangLimit) { _hung = true; break; }
        if (_hung && _stopReason != StressStopReason.Error) _stopReason = StressStopReason.Hung;
        _processorUsed = ProcessorTime() - _processorTime;
        _clock.Stop();
        // A worker that still holds memory would write into what belongs to somebody else by then.
        foreach (var t in _threads) if (_hung && t.IsAlive) Volt.Core.Sampling.LostWorkers.Add(t);
        if (!_threads.Any(t => t.IsAlive && t.Name == "Volt.Stress.Mem")) { foreach (var b in _blocks) b.Dispose(); _blocks.Clear(); }
        Stopped?.Invoke(_stopReason);
    }

    public StressStatus Status()
    {
        List<StressError> recent;
        List<int> failed;
        int covered;
        lock (_errorLock) { recent = _errors.TakeLast(20).ToList(); failed = [.. _failedCores]; covered = _checkedCores.Count; }
        double asked = _clock.Elapsed.TotalSeconds * Math.Max(1, _threads.Count) * (_options.Jumps ? Volt.Core.Sampling.LoadRhythm.Share : 1), got = (_clock.IsRunning ? ProcessorTime() - _processorTime : _processorUsed).TotalSeconds;
        return new StressStatus
        {
            Elapsed = _clock.Elapsed,
            CpuChunks = Interlocked.Read(ref _cpuChunks),
            MemoryPasses = Interlocked.Read(ref _memoryPasses),
            MemoryBytesTested = Interlocked.Read(ref _memoryBytes),
            MemoryBytesAllocated = (long)_blocks.Count * MemoryBlockBytes,
            MemoryBytesCovered = Interlocked.Read(ref _covered),
            TemperatureSeen = _temperatureSeen,
            Errors = _errorCount,
            MemoryErrors = _memoryErrors,
            Running = _clock.IsRunning,
            StopReason = _stopReason,
            Temperature = _lastTemperature,
            RecentErrors = recent,
            FailedCores = failed,
            Core = _core,
            Cores = _cores.Count,
            CoresChecked = covered,
            Share = asked < 1 ? 1 : Math.Clamp(got / asked, 0, 1),
        };
    }

    /// <summary>Tested memory, so that a test can damage it on purpose.</summary>
    internal IReadOnlyList<(IntPtr Ptr, long Bytes)> Blocks { get { unsafe { return _blocks.Select(b => ((IntPtr)b.Pointer, (long)b.Length)).ToList(); } } }

    /// <summary>Test hook: makes the next comparison fail, to prove that errors are detected and stop the test.</summary>
    internal void InjectReferenceFault() => _intReference[0] ^= 1;

    public void Dispose()
    {
        if (_stopReason == StressStopReason.None && IsRunning) RequestStop(StressStopReason.User);
        foreach (var t in _threads) if (!_hung) t.Join(TimeSpan.FromSeconds(10));
        if (!_threads.Any(t => t.IsAlive)) _cts.Dispose(); // whoever still hangs would fall over it and take Volt along
    }
}
