namespace Volt.Core;

/// <summary>
/// Locks for native vendor libraries that are not thread-safe. The AMD display library (atiadlxx.dll) is used by the
/// sensor library and by graphics-card tuning (ADLX); calls from two threads at once crash the process.
/// </summary>
public static class NativeGate
{
    public static readonly object AmdDisplayLibrary = new();
}
