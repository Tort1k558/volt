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

    /// <summary>
    /// A name of our own for each Volt. With one name for all, the black box of one user ended that of another who was signed in as well,
    /// without a word.
    /// </summary>
    internal static string NameOf(string what)
    {
        lock (Open)
        {
            if (!_cleared) { _cleared = true; EndLeftOvers(); }
        }
        return $"{what}_{Environment.ProcessId}";
    }
    private static bool _cleared;

    /// <summary>Traces of a Volt that was killed go on until the next start of Windows. The number in the name tells whose they were; older versions had none.</summary>
    private static void EndLeftOvers()
    {
        try
        {
            foreach (string name in TraceEventSession.GetActiveSessionNames().Where(n => IsLeftOver(n, IsVolt)).ToList())
                using (var session = TraceEventSession.GetActiveSession(name)) session?.Stop(noThrow: true);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException) { /* without the rights there is nothing to end either */ }
    }

    internal static bool IsLeftOver(string session, Func<int, bool> runs) =>
        System.Text.RegularExpressions.Regex.Match(session, @"^Volt_(?:BlackBox|Drivers|Inside|DiskUse)(?:_(\d{1,9}))?$") is { Success: true } m && (!m.Groups[1].Success || !runs(int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));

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
