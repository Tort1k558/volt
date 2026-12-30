using System.Diagnostics;
using Microsoft.Diagnostics.Tracing.Session;

namespace Volt.Windows.Latency;

/// <summary>
/// Traces belong to Windows and not to the program that started them: when Volt was closed in the middle of a measurement, its trace went
/// on until the next start of the PC, and one that writes to a file filled the drive.
/// </summary>
internal static class OwnTraces
{
    private static readonly List<WeakReference<TraceEventSession>> Open = [];

    static OwnTraces() => AppDomain.CurrentDomain.ProcessExit += (_, _) =>
    {
        lock (Open) foreach (var o in Open) if (o.TryGetTarget(out var session)) try { session.Stop(noThrow: true); } catch (Exception) { /* it is over already */ }
    };

    /// <summary>Ends it together with Volt, whatever happens before.</summary>
    public static TraceEventSession Guarded(TraceEventSession session)
    {
        lock (Open)
        {
            Open.RemoveAll(o => !o.TryGetTarget(out _));
            Open.Add(new(session));
        }
        return session;
    }

    /// <summary>Whether that process is a Volt that still runs.</summary>
    internal static bool IsVolt(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName.StartsWith("Volt", StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return false; }
    }
}
