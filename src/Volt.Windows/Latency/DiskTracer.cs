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
    private const string SessionName = "Volt_DiskUse";

    public static List<DiskLoad> Measure(TimeSpan duration, string directory, IProgress<double>? progress, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, $"diskuse-{Environment.ProcessId}.etl");
        try
        {
            using (var session = new TraceEventSession(SessionName, file) { StopOnDispose = true, BufferSizeMB = 32 })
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
