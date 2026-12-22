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
    public int Threads { get; init; } = Environment.ProcessorCount;
}

public enum StressStopReason { None = 0, User = 1, TimeLimit = 2, Error = 3, Temperature = 4, OutOfMemory = 5 }

public sealed record StressError(DateTime Utc, string Worker, string Kind, string Detail);

public sealed class StressStatus
{
    public TimeSpan Elapsed { get; init; }
    public long CpuChunks { get; init; }
    public long MemoryPasses { get; init; }
    public long MemoryBytesTested { get; init; }
    public long MemoryBytesAllocated { get; init; }
    public int Errors { get; init; }
    public bool Running { get; init; }
    public StressStopReason StopReason { get; init; }
    public double? Temperature { get; init; }
    public IReadOnlyList<StressError> RecentErrors { get; init; } = [];
}

/// <summary>
/// Stability test. CPU workers repeat deterministic integer and floating-point kernels and compare every result
/// with a reference computed before the load starts; any mismatch is a computation error. Memory workers write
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
    private readonly Stopwatch _clock = new();
    private Thread? _watchdog;
    private long _cpuChunks, _memoryPasses, _memoryBytes;
    private int _errorCount;
    private volatile StressStopReason _stopReason;
    private double? _lastTemperature;
    private ulong[] _intReference = [];
    private ulong[] _floatReference = [];

    /// <param name="temperature">Current CPU temperature in °C, or null when no sensor is available.</param>
    public StressTest(StressOptions options, Func<double?>? temperature = null)
    {
        _options = options;
        _temperature = temperature ?? (() => null);
    }

    public bool IsRunning => _clock.IsRunning;
    public event Action<StressStopReason>? Stopped;

    /// <param name="availableMemoryBytes">Free physical memory right now, as reported by the OS.</param>
    public void Start(long availableMemoryBytes)
    {
        if (IsRunning) throw new InvalidOperationException("Already running.");

        // References are computed on one thread before the load starts and must agree on two passes.
        const int seeds = 16;
        _intReference = new ulong[seeds];
        _floatReference = new ulong[seeds];
        for (int i = 0; i < seeds; i++)
        {
            ulong a = Kernels.Integer((ulong)i * 104729 + 1, Kernels.IntChunk / 4);
            ulong b = Kernels.Integer((ulong)i * 104729 + 1, Kernels.IntChunk / 4);
            var fa = Kernels.Mandelbrot(i).Checksum;
            var fb = Kernels.Mandelbrot(i).Checksum;
            if (a != b || fa != fb) throw new InvalidOperationException("Reference results differ between two passes before the load started.");
            _intReference[i] = a;
            _floatReference[i] = fa;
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

        _clock.Start();
        var token = _cts.Token;
        int threads = Math.Max(1, _options.Threads);
        int memoryWorkers = _blocks.Count == 0 ? 0 : _options.Cpu ? Math.Max(1, threads / 4) : threads;
        int cpuWorkers = _options.Cpu ? threads - (_options.Memory ? memoryWorkers : 0) : 0;
        if (_options.Cpu && cpuWorkers < 1) cpuWorkers = 1;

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
    }

    private void CpuWorker(int index, CancellationToken token)
    {
        int i = index;
        while (!token.IsCancellationRequested)
        {
            int seed = i % _intReference.Length;
            ulong value = Kernels.Integer((ulong)seed * 104729 + 1, Kernels.IntChunk / 4);
            if (value != _intReference[seed]) Report($"CPU #{index}", "integer", $"seed {seed}: expected {_intReference[seed]:X16}, got {value:X16}");
            ulong fp = Kernels.Mandelbrot(seed).Checksum;
            if (fp != _floatReference[seed]) Report($"CPU #{index}", "floating-point", $"tile {seed}: expected {_floatReference[seed]:X16}, got {fp:X16}");
            Interlocked.Increment(ref _cpuChunks);
            i++;
        }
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
                ulong seed = (ulong)(pass * 7919 + b);

                for (long w = 0; w < words; w++) p[w] = Pattern(pattern, seed, w, (ulong)p);
                for (long w = 0; w < words; w++)
                {
                    ulong expected = Pattern(pattern, seed, w, (ulong)p);
                    if (p[w] != expected)
                    {
                        Report($"RAM #{index}", PatternName(pattern), $"block {b}, word {w}: expected {expected:X16}, got {p[w]:X16}");
                        break;
                    }
                }
                Interlocked.Add(ref _memoryBytes, block.Length);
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

    private void Report(string worker, string kind, string detail)
    {
        lock (_errorLock)
        {
            if (_errors.Count < 1000) _errors.Add(new StressError(DateTime.UtcNow, worker, kind, detail));
        }
        Interlocked.Increment(ref _errorCount);
        if (_options.StopOnError) RequestStop(StressStopReason.Error);
    }

    private void Watchdog(CancellationToken token)
    {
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
            if (t is { } celsius && celsius >= _options.TemperatureLimit)
            {
                RequestStop(StressStopReason.Temperature);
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
        foreach (var t in _threads) t.Join();
        _clock.Stop();
        foreach (var b in _blocks) b.Dispose();
        _blocks.Clear();
        Stopped?.Invoke(_stopReason);
    }

    public StressStatus Status()
    {
        List<StressError> recent;
        lock (_errorLock) recent = _errors.TakeLast(20).ToList();
        return new StressStatus
        {
            Elapsed = _clock.Elapsed,
            CpuChunks = Interlocked.Read(ref _cpuChunks),
            MemoryPasses = Interlocked.Read(ref _memoryPasses),
            MemoryBytesTested = Interlocked.Read(ref _memoryBytes),
            MemoryBytesAllocated = (long)_blocks.Count * MemoryBlockBytes,
            Errors = _errorCount,
            Running = _clock.IsRunning,
            StopReason = _stopReason,
            Temperature = _lastTemperature,
            RecentErrors = recent,
        };
    }

    /// <summary>Test hook: makes the next comparison fail, to prove that errors are detected and stop the test.</summary>
    internal void InjectReferenceFault() => _intReference[0] ^= 1;

    public void Dispose()
    {
        if (_stopReason == StressStopReason.None && IsRunning) RequestStop(StressStopReason.User);
        foreach (var t in _threads) t.Join(TimeSpan.FromSeconds(10));
        _cts.Dispose();
    }
}
