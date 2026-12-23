using System.Runtime.InteropServices;

namespace Volt.Bench;

/// <summary>Keeps the current thread on one logical processor until disposed (Windows only; elsewhere a no-op).</summary>
public sealed class ThreadPin : IDisposable
{
    private readonly nint _previous;
    private readonly bool _pinned;

    private ThreadPin(int processor)
    {
        if (!OperatingSystem.IsWindows() || processor < 0 || processor >= 64) return;
        Thread.BeginThreadAffinity();
        _previous = SetThreadAffinityMask(GetCurrentThread(), (nint)(1L << processor));
        _pinned = _previous != 0;
        if (!_pinned) Thread.EndThreadAffinity();
    }

    public bool Pinned => _pinned;

    public static ThreadPin ToProcessor(int processor) => new(processor);

    public void Dispose()
    {
        if (!_pinned) return;
        SetThreadAffinityMask(GetCurrentThread(), _previous);
        Thread.EndThreadAffinity();
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll")]
    private static extern nint SetThreadAffinityMask(nint thread, nint mask);
}
