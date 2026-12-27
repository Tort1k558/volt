using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;
using Volt.Core.Analysis;

namespace Volt.Windows.Latency;

/// <summary>A saved buffer: the file and which program every thread belonged to at that moment.</summary>
public sealed record RawTrace(string File, Dictionary<int, ThreadOwner> Threads, DateTime TakenUtc);

/// <summary>
/// "Black box" of Windows: thread switches, wake-ups, drive operations and presented frames of the last seconds in a
/// ring buffer in memory. Nothing is written to a drive until a dump is requested. Needs administrator rights.
/// </summary>
public sealed class FlightRecorder : IDisposable
{
    public const string SessionName = "Volt_BlackBox";
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private readonly int _bufferMb;
    private readonly object _lock = new();
    private TraceEventSession? _session;
    /// <summary>Started and not stopped since. Without a session all the same, it was ended from outside or could not be opened.</summary>
    private bool _wanted;

    public FlightRecorder(int bufferMb = 256) => _bufferMb = bufferMb;

    public static bool IsSupported => TraceEventSession.IsElevated() == true;
    public bool Running { get { lock (_lock) return _session is not null; } }

    public void Start()
    {
        lock (_lock)
        {
            _wanted = true;
            if (_session is not null) return;
            // Creating a session under the same name replaces one left by a crash.
            var session = new TraceEventSession(SessionName) { StopOnDispose = true, CircularBufferMB = _bufferMb };
            try
            {
                session.EnableKernelProvider(KernelTraceEventParser.Keywords.ContextSwitch | KernelTraceEventParser.Keywords.Dispatcher | KernelTraceEventParser.Keywords.DiskIO
                    | KernelTraceEventParser.Keywords.DiskIOInit | KernelTraceEventParser.Keywords.DiskFileIO | KernelTraceEventParser.Keywords.FileIOInit
                    | KernelTraceEventParser.Keywords.Process | KernelTraceEventParser.Keywords.Thread);
                session.EnableProvider(Dxgi, TraceEventLevel.Informational, 0x2); // presentation events only
                session.EnableProvider(D3D9, TraceEventLevel.Informational, 0x2);
                _session = session;
            }
            catch { session.Dispose(); throw; }
        }
    }

    public void Stop()
    {
        lock (_lock) { _wanted = false; _session?.Dispose(); _session = null; }
    }

    /// <summary>Writes the buffer to a file; recording continues with an empty buffer. Null when nothing is recorded.</summary>
    public RawTrace? Save(string file)
    {
        RawTrace trace;
        lock (_lock)
        {
            if (_session is null)
            {
                // This moment is lost, the next one need not be.
                if (_wanted) Again();
                return null;
            }
            var at = DateTime.UtcNow;
            try
            {
                _session.SetFileName(file);
                trace = new(file, Owners(), at);
            }
            catch
            {
                // Another program, perhaps a second Volt, has ended the session.
                Again();
                throw;
            }
            Again();
        }
        return trace;
    }

    private void Again()
    {
        try { _session?.Dispose(); } catch (Exception) { /* it is gone already */ }
        _session = null;
        try { Start(); } catch (Exception) { /* what was saved still has its value; the next saving tries again */ }
    }

    /// <summary>Saves to a temporary file, reads it and deletes it.</summary>
    public TraceData? Dump(string directory)
    {
        if (Save(Path.Combine(directory, $"blackbox-{Environment.ProcessId}.etl")) is not { } trace) return null;
        try { return Read(trace); }
        finally { try { File.Delete(trace.File); } catch (IOException) { } }
    }

    public static TraceData Read(RawTrace trace) => Read(trace.File, new(trace.Threads));

    private static TraceData Read(string file, Dictionary<int, ThreadOwner> threads)
    {
        var data = new TraceData { Threads = threads };
        double first = double.NaN;
        // Threads that ended before the dump are known only by the process number in their events.
        var programs = threads.Values.GroupBy(o => o.Process).ToDictionary(g => g.Key, g => g.First().Name);
        using var source = new ETWTraceEventSource(file);
        var kernel = source.Kernel;
        void Seen(double t) { if (double.IsNaN(first)) first = t; data.End = Math.Max(data.End, t); }
        kernel.ThreadCSwitch += e =>
        {
            Seen(e.TimeStampRelativeMSec);
            // Thread states: 4 terminated, 5 waiting. Wait reason 13 = WrUserRequest: the wait inside GetMessage.
            data.Switches.Add(new(e.TimeStampRelativeMSec, e.ProcessorNumber, e.OldThreadID, e.NewThreadID, (int)e.OldThreadState is 4 or 5, (int)e.OldThreadWaitReason == 13));
        };
        // Bit 0: made runnable from a deferred routine, so the thread on that processor is only a bystander.
        kernel.DispatcherReadyThread += e => data.Readies.Add(new(e.TimeStampRelativeMSec, e.ProcessorNumber, e.AwakenedThreadID, ((int)e.Flags & 1) != 0));
        void Disk(DiskIOTraceData e, bool write) =>
            data.Disk.Add(new(e.TimeStampRelativeMSec - e.ElapsedTimeMSec, e.TimeStampRelativeMSec, e.ThreadID, e.FileName ?? "", e.TransferSize, write));
        kernel.DiskIORead += e => Disk(e, false);
        kernel.DiskIOWrite += e => Disk(e, true);
        kernel.ThreadStart += e => { if (!threads.ContainsKey(e.ThreadID)) threads[e.ThreadID] = new(e.ProcessID, programs.GetValueOrDefault(e.ProcessID, "")); };
        source.AllEvents += e =>
        {
            // DXGI Present start = 42, multi-plane present = 55; Direct3D 9 present = 1.
            if (e.ProviderGuid == Dxgi && (int)e.ID is 42 or 55 || e.ProviderGuid == D3D9 && (int)e.ID == 1)
                data.Presents.Add(new(e.TimeStampRelativeMSec, e.ProcessID, e.ThreadID));
        };
        source.Process();
        data.Start = double.IsNaN(first) ? 0 : first;
        data.StartUtc = source.SessionStartTime.ToUniversalTime();
        return data;
    }

    /// <summary>Which program every existing thread belongs to.</summary>
    internal static unsafe Dictionary<int, ThreadOwner> Owners()
    {
        var map = new Dictionary<int, ThreadOwner>();
        uint size = 2 << 20;
        byte* buffer = (byte*)NativeMemory.Alloc(size);
        try
        {
            int status;
            while ((status = NtQuerySystemInformation(5, buffer, size, out uint needed)) == unchecked((int)0xC0000004))
            {
                size = Math.Max(size, needed) + (256 << 10);
                NativeMemory.Free(buffer);
                buffer = (byte*)NativeMemory.Alloc(size);
            }
            if (status != 0) return map;
            for (byte* p = buffer; ; p += *(uint*)p)
            {
                int pid = (int)*(long*)(p + 80);
                string name = pid == 0 ? "" : ProgramNames.ShownFile(pid, new string(*(char**)(p + 64), 0, *(ushort*)(p + 56) / 2));
                if (pid != 0)
                    for (uint i = 0, n = *(uint*)(p + 4); i < n; i++) map[(int)*(long*)(p + 256 + i * 80 + 48)] = new(pid, name);
                if (*(uint*)p == 0) break;
            }
        }
        finally { NativeMemory.Free(buffer); }
        return map;
    }

    public void Dispose() => Stop();

    [DllImport("ntdll.dll")]
    private static extern unsafe int NtQuerySystemInformation(int kind, byte* buffer, uint size, out uint needed);
}
