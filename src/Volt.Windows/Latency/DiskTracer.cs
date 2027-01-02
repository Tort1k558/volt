using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;
using Volt.Core.Analysis;

namespace Volt.Windows.Latency;

/// <summary>
/// Watches every request to the drives for some seconds. Needs administrator rights. The names of files that were open
/// before are told by Windows only at the end, so the trace goes to a small file and is read afterwards.
/// </summary>
public static class DiskTracer
{
    internal static string SessionName => OwnTraces.NameOf("Volt_DiskUse");
    private const string FilePrefix = "diskuse-";
    /// <summary>There is one trace of this name. "The PC is slow" used to end the one of the page Disks and to delete its file.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static List<DiskLoad> Measure(TimeSpan duration, string directory, IProgress<double>? progress, CancellationToken token)
    {
        Gate.Wait(token);
        try { return MeasureAlone(duration, directory, progress, token); }
        finally { Gate.Release(); }
    }

    /// <summary>Ends the trace of a Volt that was killed while it measured, and deletes its file. Its number is in the name of the file.</summary>
    public static int EndLeftOver(string directory) => EndLeftOver(directory, OwnTraces.IsVolt);

    internal static int EndLeftOver(string directory, Func<int, bool> runs)
    {
        int ended = 0;
        try
        {
            foreach (string file in Directory.GetFiles(directory, FilePrefix + "*.etl"))
            {
                if (!int.TryParse(Path.GetFileNameWithoutExtension(file)[FilePrefix.Length..], out int pid) || pid == Environment.ProcessId || runs(pid)) continue;
                foreach (string name in new[] { $"Volt_DiskUse_{pid}", "Volt_DiskUse" }) // older versions had no number
                    using (var session = TraceEventSession.GetActiveSession(name))
                        if (session?.FileName is { } own && Path.GetFileName(own).Equals(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)) session.Stop(noThrow: true);
                File.Delete(file);
                ended++;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { /* the next start tries again */ }
        return ended;
    }

    private static List<DiskLoad> MeasureAlone(TimeSpan duration, string directory, IProgress<double>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, $"{FilePrefix}{Environment.ProcessId}.etl");
        try
        {
            using (var session = OwnTraces.Guarded(new TraceEventSession(SessionName, file) { StopOnDispose = true, BufferSizeMB = 32 }))
            {
                session.EnableKernelProvider(KernelTraceEventParser.Keywords.DiskIO | KernelTraceEventParser.Keywords.DiskFileIO | KernelTraceEventParser.Keywords.Process | KernelTraceEventParser.Keywords.Thread);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.Elapsed < duration)
                {
                    if (token.WaitHandle.WaitOne(200)) token.ThrowIfCancellationRequested();
                    progress?.Report(Math.Min(1, clock.Elapsed / duration));
                }
            }
            var (requests, span) = Read(file);
            string own = Path.GetFileName(file);
            requests.RemoveAll(r => r.File.EndsWith(own, StringComparison.OrdinalIgnoreCase));
            return DiskUse.Analyze(requests, span);
        }
        finally { try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private static (List<DiskRequest> Requests, double Span) Read(string file)
    {
        // Once for the names, once for the requests.
        var names = new Dictionary<ulong, string>();
        using (var source = new ETWTraceEventSource(file))
        {
            void Name(FileIONameTraceData e) { if (e.FileName.Length > 0) names[e.FileKey] = e.FileName; }
            source.Kernel.FileIOFileRundown += Name;
            source.Kernel.FileIOFileCreate += Name;
            source.Kernel.FileIOName += Name;
            source.Process();
        }
        var list = new List<DiskRequest>();
        using var trace = new ETWTraceEventSource(file);
        void Note(DiskIOTraceData e, bool write) => list.Add(new(e.DiskNumber, e.ProcessName, e.ProcessID, e.FileName is { Length: > 0 } n ? n : names.GetValueOrDefault(e.FileKey, ""), e.TransferSize, write, e.ByteOffset,
            e.TimeStampRelativeMSec - e.ElapsedTimeMSec, e.TimeStampRelativeMSec));
        trace.Kernel.DiskIORead += e => Note(e, false);
        trace.Kernel.DiskIOWrite += e => Note(e, true);
        trace.Process();
        return (list, trace.SessionDuration.TotalMilliseconds);
    }
}
