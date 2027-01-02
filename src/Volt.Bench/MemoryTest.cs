using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Volt.Bench;

public sealed class MemoryTestOptions
{
    /// <summary>Share of the currently free physical memory to test (0.1–0.9).</summary>
    public double Share { get; init; } = 0.8;
    /// <summary>Full passes over all algorithms; 0 = until stopped.</summary>
    public int Passes { get; init; } = 2;
    public int Threads { get; init; } = Environment.ProcessorCount;
    public bool StopOnError { get; init; }
    /// <summary>
    /// How long the data rests before it is read again, twice in every pass. Longer would leave less time for the other tests, which
    /// load the memory: 10 GB go through all of them in eight seconds on a server.
    /// </summary>
    public TimeSpan Hold { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>Without any progress for this long a worker hangs. A block takes a second at most, on a busy PC some more.</summary>
    public TimeSpan HangLimit { get; init; } = TimeSpan.FromMinutes(2);
}

/// <summary>One wrong word: which algorithm, where and which bits flipped.</summary>
public sealed record MemoryError(int Pass, string Test, long Offset, ulong Expected, ulong Actual)
{
    public ulong Flipped => Expected ^ Actual;
}

public sealed record MemoryTestStatus(bool Running, int Pass, string Test, double Progress, long TestedBytes, long LockedBytes, long Errors,
    IReadOnlyList<MemoryError> Recent, IReadOnlyDictionary<int, long> BitCounts, TimeSpan Elapsed, string? StopReason)
{
    /// <summary>Given back during the test because other programs needed memory; not tested to the end.</summary>
    public long ReleasedBytes { get; init; }
}

/// <summary>
/// RAM test in the spirit of MemTest86 inside Windows: address-in-address, walking ones/zeros, moving inversions
/// (MemTest86 test 3–5 style), random sequence, block move, checkerboard and data that rests, multi-threaded over most of the free
/// memory. Pages are locked in RAM when Windows allows it, so the data is not tested on the page file. Memory used by
/// Windows and other programs is not tested; a boot-time test (MemTest86) covers that.
/// </summary>
public sealed class MemoryTest : IDisposable
{
    public static readonly string[] Tests = ["address", "walking", "inversions", "random", "blockmove", "checkerboard", "hold"];
    /// <summary>Small, because memory is given back between two blocks only; all threads together still go far beyond every cache.</summary>
    private const long BlockBytes = 64L << 20;

    private readonly MemoryTestOptions _options;
    /// <summary>Only the thread that is testing a block may give it back.</summary>
    private sealed class Block(IntPtr ptr, long bytes, bool locked)
    {
        public IntPtr Ptr => ptr;
        public long Bytes => bytes;
        public bool Locked => locked;
        public volatile bool Gone;
        /// <summary>A worker may write into it at any moment; only changed under the lock.</summary>
        public bool Busy;
        public void Free()
        {
            if (Gone) return;
            Gone = true;
            if (locked) VirtualUnlock(ptr, (nuint)bytes);
            VirtualFree(ptr, 0, 0x8000);
        }
    }
    private readonly List<Block> _blocks = [];
    private readonly Lock _giving = new();
    private readonly ConcurrentErrors _errors = new();
    private readonly Volt.Core.Sampling.AwakeClock _clock = new();
    private CancellationTokenSource _cts = new();
    private Thread? _runner;
    private volatile int _pass;
    private volatile string _test = "";
    private double _progress;
    private int _step, _steps, _blocksDone;
    private long _tested;
    private string? _stop;

    private readonly ManualResetEventSlim _over = new();
    private volatile bool _hung;
    private bool _closing;
    private int _ended;
    private long _beat;

    public MemoryTest(MemoryTestOptions options) => _options = options;

    private bool Enter(Block block)
    {
        lock (_giving)
        {
            if (_closing || block.Gone) return false;
            return block.Busy = true;
        }
    }

    /// <summary>A worker that comes back after the test was given up returns its memory itself; nobody else may.</summary>
    private void Leave(Block block)
    {
        lock (_giving)
        {
            block.Busy = false;
            if (_closing) block.Free();
        }
        Interlocked.Increment(ref _beat);
    }

    /// <summary>Only looks whether the work moves on. A worker that hangs would keep the test "running" for ever.</summary>
    private void Watch()
    {
        long beat = -1;
        var still = Volt.Core.Sampling.AwakeClock.StartNew();
        while (!_over.Wait(200))
        {
            if (Interlocked.Read(ref _beat) is var now && now != beat) { beat = now; still.Restart(); continue; }
            if (still.Elapsed < _options.HangLimit) continue;
            _hung = true;
            Volt.Core.Sampling.LostWorkers.Add(_runner!);
            _stop = "hung";
            _cts.Cancel();
            End();
            return;
        }
    }

    private void End()
    {
        if (Interlocked.Exchange(ref _ended, 1) != 0) return;
        _clock.Stop();
        Stopped?.Invoke(_stop ?? "failed");
    }

    public event Action<string>? Stopped;

    public long AllocatedBytes => _blocks.Where(b => !b.Gone).Sum(b => b.Bytes);

    // ---- room for other programs ----
    /// <summary>Less than this and the test gives memory back: it is locked, so Windows cannot move it out of the way.</summary>
    internal const long LeastPromise = 1L << 30;
    private long _leastFree;
    /// <summary>Half of what was free when the test began: by then something else has started to take it.</summary>
    internal static long LeastFree(long freeAtStart) => Math.Clamp(freeAtStart / 2, 400L << 20, 1L << 30);

    /// <summary>Free memory, and what Windows can still promise to programs (memory and page file together).</summary>
    public static (long Memory, long Promise) FreeNow()
    {
        var s = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref s) ? ((long)s.AvailPhys, (long)s.AvailPage) : (4L << 30, 4L << 30);
    }

    /// <summary>All memory Windows has; 0 when it does not tell.</summary>
    public static long Total()
    {
        var s = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref s) ? (long)s.TotalPhys : 0;
    }

    /// <summary>What a test started now would take.</summary>
    public static long Target(long free, long most, double share) => Math.Max(0, Math.Min(most, (long)(free * Math.Clamp(share, 0.05, 0.9))));

    /// <summary>The most a test may take. Without a page file Windows would otherwise have nothing left to promise, and programs crash.</summary>
    public static long Most(long memory, long promise) => Math.Max(0, Math.Min(memory - (512L << 20), promise - (1536L << 20)));

    /// <summary>Replaceable for tests.</summary>
    internal Func<(long Memory, long Promise)> Free { get; init; } = FreeNow;

    private bool GiveBack(Block block)
    {
        lock (_giving)
        {
            if (Free() is var (memory, promise) && memory >= _leastFree && promise >= LeastPromise) return false;
            if (_blocks.Count(b => !b.Gone) < 2) return false; // something has to be left to test
            block.Free();
            return true;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    /// <summary>Tested memory, so that a test can damage it on purpose.</summary>
    internal IReadOnlyList<(IntPtr Ptr, long Bytes)> Blocks => _blocks.Select(b => (b.Ptr, b.Bytes)).ToList();

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualLock(IntPtr address, nuint size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualUnlock(IntPtr address, nuint size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr VirtualAlloc(IntPtr address, nuint size, uint type, uint protect);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualFree(IntPtr address, nuint size, uint type);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessWorkingSetSizeEx(IntPtr process, nuint min, nuint max, uint flags);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();

    /// <param name="mostBytes">Never more than this, whatever the share says.</param>
    public void Start(long availableBytes, long mostBytes = long.MaxValue)
    {
        long target = Target(availableBytes, mostBytes, _options.Share) & ~0xFFFFL; // whole pages: the last bytes of an uneven block were never looked at
        // Raise the working set so VirtualLock may keep the blocks in RAM (needs the "lock pages" quota, works elevated).
        SetProcessWorkingSetSizeEx(GetCurrentProcess(), (nuint)(target + (512L << 20)), (nuint)(target + (1024L << 20)), 0);
        for (long done = 0; done + (16L << 20) <= target;)
        {
            long size = Math.Min(BlockBytes, target - done);
            IntPtr p = Allocate((nuint)size);
            if (p == IntPtr.Zero) break;
            bool locked = VirtualLock(p, (nuint)size);
            _blocks.Add(new(p, size, locked));
            done += size;
        }
        if (_blocks.Count == 0) throw new OutOfMemoryException("No memory could be allocated for the test.");
        _leastFree = LeastFree(Free().Memory);
        _clock.Start();
        _runner = new Thread(Run) { IsBackground = true, Name = "Volt memory test", Priority = ThreadPriority.BelowNormal };
        _runner.Start();
        new Thread(Watch) { IsBackground = true, Name = "Volt memory test watch" }.Start();
    }

    public void Stop() => Finish("user");

    private void Finish(string reason)
    {
        if (_stop is not null) return;
        _stop = reason;
        _cts.Cancel();
    }

    public MemoryTestStatus Status() => new(_stop is null && _runner is { IsAlive: true }, _pass, _test, _progress, Interlocked.Read(ref _tested),
        _blocks.Where(b => b.Locked && !b.Gone).Sum(b => b.Bytes), _errors.Count, _errors.Recent(), _errors.Bits(), _clock.Elapsed, _stop) { ReleasedBytes = _blocks.Where(b => b.Gone).Sum(b => b.Bytes) };

    private void Run()
    {
        try
        {
            for (int pass = 1; _options.Passes == 0 || pass <= _options.Passes; pass++)
            {
                _pass = pass;
                for (int t = 0; t < Tests.Length; t++)
                {
                    _cts.Token.ThrowIfCancellationRequested();
                    _test = Tests[t];
                    _steps = Tests.Length * Math.Max(1, _options.Passes);
                    _step = t + (pass - 1) * Tests.Length;
                    _blocksDone = 0;
                    _progress = (double)_step / _steps;
                    RunTest(Tests[t], pass, (ulong)pass * 0x9E3779B97F4A7C15UL + (ulong)t);
                }
            }
            Finish("done");
        }
        catch (OperationCanceledException) { }
        // Whatever it was: a test that broke off has not passed.
        catch (Exception) { Finish("failed"); }
        finally
        {
            _over.Set();
            End();
        }
    }

    /// <summary>Every block is processed by one thread at a time; blocks are spread over all threads.</summary>
    private void RunTest(string test, int pass, ulong seed)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _options.Threads), CancellationToken = _cts.Token };
        if (test == "hold") { Rest(options, pass, seed); return; }
        Parallel.For(0, _blocks.Count, options, i =>
        {
            var block = _blocks[i];
            if (!block.Gone && !GiveBack(block) && Enter(block))
                try
                {
                    Working?.Invoke(i);
                    long offset = _blocks.Take(i).Sum(b => b.Bytes);
                    unsafe { TestBlock((ulong*)block.Ptr, block.Bytes / 8, test, pass, seed + (ulong)i, offset); }
                    Interlocked.Add(ref _tested, block.Bytes);
                }
                finally { Leave(block); }
            _progress = (_step + (double)Interlocked.Increment(ref _blocksDone) / _blocks.Count) / _steps;
        });
    }

    /// <summary>
    /// All other tests read a block right after writing it. Here everything is filled first, each block with data of its own, and then left
    /// alone for a while. That shows cells that lose their charge, and two addresses far from each other that end in the same place.
    /// The second time every bit has the opposite value.
    /// </summary>
    private void Rest(ParallelOptions options, int pass, ulong seed)
    {
        int parts = 4 * _blocks.Count, done = 0;
        void Step() => _progress = (_step + (double)Interlocked.Increment(ref done) / parts) / _steps;
        for (int round = 0; round < 2; round++)
        {
            ulong turn = round == 0 ? 0 : ulong.MaxValue;
            var filled = new bool[_blocks.Count];
            Parallel.For(0, _blocks.Count, options, i =>
            {
                var block = _blocks[i];
                if (!block.Gone && !GiveBack(block) && Enter(block))
                    try
                    {
                        unsafe { Scatter((ulong*)block.Ptr, block.Bytes / 8, seed + (ulong)i * 0x632BE59BD9B4E019UL, turn, null); }
                        filled[i] = true;
                    }
                    finally { Leave(block); }
                Step();
            });
            Resting?.Invoke();
            // Other programs may need the memory just now: it is given back during the rest as between two blocks.
            for (var clock = Stopwatch.StartNew(); _options.Hold - clock.Elapsed is var left && left > TimeSpan.Zero;)
            {
                if (_cts.Token.WaitHandle.WaitOne(left < Look ? left : Look)) _cts.Token.ThrowIfCancellationRequested();
                Interlocked.Increment(ref _beat);
                foreach (var block in _blocks) if (!block.Gone && !GiveBack(block)) break;
            }
            Parallel.For(0, _blocks.Count, options, i =>
            {
                var block = _blocks[i];
                if (filled[i] && !block.Gone && !GiveBack(block) && Enter(block))
                    try
                    {
                        long offset = _blocks.Take(i).Sum(b => b.Bytes);
                        unsafe { Scatter((ulong*)block.Ptr, block.Bytes / 8, seed + (ulong)i * 0x632BE59BD9B4E019UL, turn, (w, expected, actual) => Note(pass, "hold", offset + w * 8, expected, actual)); }
                        Interlocked.Add(ref _tested, block.Bytes);
                    }
                    finally { Leave(block); }
                Step();
            });
        }
    }

    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(250);

    /// <summary>Test hooks: called when all is filled; where the memory comes from.</summary>
    internal Action? Resting { get; init; }
    /// <summary>Called by the worker that has just taken this block.</summary>
    internal Action<int>? Working { get; init; }
    internal Func<nuint, IntPtr> Allocate { get; init; } = size => VirtualAlloc(IntPtr.Zero, size, 0x1000 | 0x2000, 0x04); // commit|reserve, read/write

    /// <summary>Writes random data, or compares with it when there is somebody to tell.</summary>
    private static unsafe void Scatter(ulong* p, long words, ulong seed, ulong turn, Action<long, ulong, ulong>? check)
    {
        ulong x = seed | 1;
        if (check is null) for (long w = 0; w < words; w++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; p[w] = x ^ turn; }
        else for (long w = 0; w < words; w++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; ulong now = p[w]; if (now != (x ^ turn)) check(w, x ^ turn, now); }
    }

    private void Note(int pass, string test, long at, ulong expected, ulong actual)
    {
        _errors.Add(new MemoryError(pass, test, at, expected, actual));
        if (_options.StopOnError) Finish("error");
    }

    private unsafe void TestBlock(ulong* p, long words, string test, int pass, ulong seed, long offset)
    {
        // The value is the one that was read first. Reading again could give the right one: memory at its limit fails now and
        // then, not always, and exactly that is what the test is for.
        void Check(long w, ulong expected, ulong actual)
        {
            if (actual == expected) return;
            Note(pass, test, offset + w * 8, expected, actual);
        }
        var token = _cts.Token;
        switch (test)
        {
            case "address":
                for (long w = 0; w < words; w++) p[w] = (ulong)(p + w);
                for (long w = 0; w < words; w++) { ulong now = p[w]; if (now != (ulong)(p + w)) Check(w, (ulong)(p + w), now); }
                break;
            case "walking":
                // Every pass moves on by one bit, so eight passes have walked over all 64 lines.
                for (int bit = (pass - 1) % 8; bit < 64 && !token.IsCancellationRequested; bit += 8)
                {
                    ulong ones = 1UL << bit, zeros = ~ones;
                    Fill(p, words, ones, zeros);
                    Verify(p, words, ones, zeros, Check);
                }
                break;
            case "inversions":
            {
                // Moving inversions: fill, then up: verify p / write ~p, then down: verify ~p / write p.
                ulong pattern = seed | 1;
                Fill(p, words, pattern, pattern);
                Invert(p, words, pattern, up: true, Check);
                Invert(p, words, ~pattern, up: false, Check);
                Verify(p, words, pattern, pattern, Check);
                break;
            }
            case "random":
            {
                ulong x = seed | 1;
                for (long w = 0; w < words; w++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; p[w] = x; }
                x = seed | 1;
                for (long w = 0; w < words; w++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; ulong now = p[w]; if (now != x) Check(w, x, now); }
                break;
            }
            case "blockmove":
                MoveBlock(p, words, seed, Check);
                break;
            default: // checkerboard: alternating 0x5555…/0xAAAA…, then swapped
                for (int round = 0; round < 2; round++)
                {
                    ulong even = round == 0 ? 0x5555555555555555UL : 0xAAAAAAAAAAAAAAAAUL;
                    Fill(p, words, even, ~even);
                    Verify(p, words, even, ~even, Check);
                }
                break;
        }
    }

    /// <summary>
    /// Fills one half, copies it and compares both with what was written. Comparing the halves with each other would miss
    /// everything that went wrong before the copy.
    /// </summary>
    internal static unsafe void MoveBlock(ulong* p, long words, ulong seed, Action<long, ulong, ulong> check, Action? written = null)
    {
        const ulong factor = 6364136223846793005UL, step = 1442695040888963407UL;
        long half = words / 2;
        ulong x = seed | 3;
        for (long w = 0; w < half; w++) { x = x * factor + step; p[w] = x; }
        written?.Invoke();
        Buffer.MemoryCopy(p, p + half, half * 8, half * 8);
        for (int part = 1; part >= 0; part--)
        {
            x = seed | 3;
            ulong* q = p + part * half;
            for (long w = 0; w < half; w++) { x = x * factor + step; ulong now = q[w]; if (now != x) check(part * half + w, x, now); }
        }
    }

    // Four words at a time, written past the caches where the processor can: instability of overclocked memory shows under
    // a dense stream of requests, not when single words trickle in.
    private static unsafe void Fill(ulong* p, long words, ulong even, ulong odd)
    {
        long w = 0;
        var v = Vector256.Create(even, odd, even, odd);
        if (Avx.IsSupported && ((nuint)p & 31) == 0)
        {
            for (; w + 4 <= words; w += 4) Avx.StoreAlignedNonTemporal(p + w, v);
            Sse.StoreFence();
        }
        else for (; w + 4 <= words; w += 4) v.Store(p + w);
        for (; w < words; w++) p[w] = (w & 1) == 0 ? even : odd;
    }

    internal static unsafe void Verify(ulong* p, long words, ulong even, ulong odd, Action<long, ulong, ulong> check)
    {
        long w = 0;
        var v = Vector256.Create(even, odd, even, odd);
        for (; w + 4 <= words; w += 4)
            if (Vector256.Load(p + w) is var now && now != v)
                for (int k = 0; k < 4; k++) check(w + k, (k & 1) == 0 ? even : odd, now[k]);
        for (; w < words; w++) check(w, (w & 1) == 0 ? even : odd, p[w]);
    }

    /// <summary>Verifies the pattern and replaces it by its opposite in the same step, upwards or downwards.</summary>
    private static unsafe void Invert(ulong* p, long words, ulong pattern, bool up, Action<long, ulong, ulong> check)
    {
        var v = Vector256.Create(pattern);
        var opposite = Vector256.Create(~pattern);
        long whole = words / 4 * 4;
        void Step(long w)
        {
            var now = Vector256.Load(p + w);
            if (now != v) for (int k = 0; k < 4; k++) check(w + k, pattern, now[k]);
            opposite.Store(p + w);
        }
        if (up) for (long w = 0; w < whole; w += 4) Step(w);
        for (long w = whole; w < words; w++) { check(w, pattern, p[w]); p[w] = ~pattern; }
        if (!up) for (long w = whole - 4; w >= 0; w -= 4) Step(w);
    }

    public void Dispose()
    {
        Finish(_stop ?? "user");
        if (!_hung) _runner?.Join(TimeSpan.FromSeconds(30));
        bool lost = _runner is { IsAlive: true };
        if (lost && !_hung) Volt.Core.Sampling.LostWorkers.Add(_runner!);
        // What a worker may still write into stays; given back it would be the memory of somebody else. The rest is not kept.
        lock (_giving)
        {
            _closing = true;
            foreach (var b in _blocks) if (!b.Busy) b.Free();
        }
        if (lost) return; // the worker still needs the list and the token
        _blocks.Clear();
        _cts.Dispose();
    }

    /// <summary>Thread-safe error store: total count, the last 50 errors and how often each bit position flipped.</summary>
    private sealed class ConcurrentErrors
    {
        private readonly Lock _lock = new();
        private readonly Queue<MemoryError> _recent = new();
        private readonly long[] _bits = new long[64];
        private long _count;

        public long Count => Interlocked.Read(ref _count);

        public void Add(MemoryError e)
        {
            Interlocked.Increment(ref _count);
            lock (_lock)
            {
                if (_recent.Count == 50) _recent.Dequeue();
                _recent.Enqueue(e);
                ulong f = e.Flipped;
                while (f != 0) { int b = BitOperations.TrailingZeroCount(f); _bits[b]++; f &= f - 1; }
            }
        }

        public IReadOnlyList<MemoryError> Recent() { lock (_lock) return _recent.ToList(); }
        public IReadOnlyDictionary<int, long> Bits() { lock (_lock) return Enumerable.Range(0, 64).Where(b => _bits[b] > 0).ToDictionary(b => b, b => _bits[b]); }
    }
}
