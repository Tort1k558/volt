using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Volt.Core.Sampling;

/// <summary>
/// A stopwatch that stands still while the PC sleeps. The ordinary one goes on, so a check of twenty minutes would be
/// "finished" after a night of sleep and two minutes of work.
/// </summary>
public sealed class AwakeClock
{
    private readonly Func<long> _now;
    private long _started, _collected;

    /// <param name="now">Time in 100 ns steps; replaceable for tests.</param>
    public AwakeClock(Func<long>? now = null) => _now = now ?? Now;

    public static AwakeClock StartNew() { var c = new AwakeClock(); c.Start(); return c; }

    public bool IsRunning { get; private set; }
    public TimeSpan Elapsed => TimeSpan.FromTicks(Volatile.Read(ref _collected) + (IsRunning ? _now() - Volatile.Read(ref _started) : 0));

    public void Start()
    {
        if (IsRunning) return;
        Volatile.Write(ref _started, _now());
        IsRunning = true;
    }

    public void Stop()
    {
        if (!IsRunning) return;
        long passed = _now() - _started;
        IsRunning = false;
        Volatile.Write(ref _collected, _collected + passed);
    }

    public void Restart()
    {
        Volatile.Write(ref _collected, 0);
        Volatile.Write(ref _started, _now());
        IsRunning = true;
    }

    /// <summary>Time since the start of Windows without sleep, in 100 ns steps.</summary>
    public static long Now() => OperatingSystem.IsWindows() && QueryUnbiasedInterruptTime(out ulong t) ? (long)t : Stopwatch.GetTimestamp() * 10_000_000 / Stopwatch.Frequency;

    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryUnbiasedInterruptTime(out ulong time);
}

/// <summary>
/// Asks Windows not to fall asleep by itself while something long is going on. No setting is changed, the screen may still
/// switch off, and closing the lid or choosing "Sleep" works as always. Ends with the process at the latest.
/// </summary>
public sealed class KeepAwake : IDisposable
{
    private readonly string _reason;
    private IntPtr _request;

    public KeepAwake(string reason) => _reason = reason;

    public bool Active
    {
        get => _request != IntPtr.Zero;
        set
        {
            if (value == Active || !OperatingSystem.IsWindows()) return;
            if (!value) { CloseHandle(_request); _request = IntPtr.Zero; return; } // takes the request back as well
            var context = new ReasonContext { Flags = 1, Text = _reason };
            IntPtr request = PowerCreateRequest(ref context);
            if (request == IntPtr.Zero || request == new IntPtr(-1)) return;
            if (PowerSetRequest(request, SystemRequired)) _request = request; else CloseHandle(request);
        }
    }

    public void Dispose() => Active = false;

    private const int SystemRequired = 1;
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ReasonContext
    {
        public uint Version, Flags;
        [MarshalAs(UnmanagedType.LPWStr)] public string Text;
        // The other form of the reason is larger; Windows may read up to its size.
        public IntPtr Unused1, Unused2;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr PowerCreateRequest(ref ReasonContext context);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PowerSetRequest(IntPtr request, int type);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(IntPtr handle);
}
