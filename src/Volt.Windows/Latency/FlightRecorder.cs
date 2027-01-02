using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;
using Volt.Core.Analysis;

namespace Volt.Windows.Latency;

/// <summary>A saved buffer: the file and which program every thread belonged to at that moment.</summary>
public sealed record RawTrace(string File, Dictionary<int, ThreadOwner> Threads, DateTime TakenUtc)
{
    /// <summary>The programs with the most memory of their own at that moment.</summary>
    public IReadOnlyList<(string Name, int Process, long Bytes)> Memory { get; init; } = [];
}

/// <summary>
/// "Black box" of Windows: thread switches, wake-ups, drive operations and presented frames of the last seconds in a
/// ring buffer in memory. Nothing is written to a drive until a dump is requested. Needs administrator rights.
/// </summary>
public sealed class FlightRecorder : IDisposable
{
    public static string SessionName { get; } = OwnTraces.NameOf("Volt_BlackBox");
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private readonly int _bufferMb;
    private readonly object _lock = new();
    private TraceEventSession? _session;
    /// <summary>Started and not stopped since. Without a session all the same, it was ended from outside or could not be opened.</summary>
    private bool _wanted;

    private readonly bool _drivers;

    /// <param name="drivers">False only to measure what recording them costs (volt-cli blackbox hold).</param>
    public FlightRecorder(int bufferMb = 256, bool drivers = true) => (_bufferMb, _drivers) = (bufferMb, drivers);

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
                    | KernelTraceEventParser.Keywords.Process | KernelTraceEventParser.Keywords.Thread | (_drivers ? DriverCalls.Keywords : KernelTraceEventParser.Keywords.None));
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
                trace = new(file, Owners(out var memory), at) { Memory = memory };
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

    public static TraceData Read(RawTrace trace) => Read(trace.File, new(trace.Threads), trace.Memory);

    private static TraceData Read(string file, Dictionary<int, ThreadOwner> threads, IReadOnlyList<(string Name, int Process, long Bytes)> memory)
    {
        var data = new TraceData { Threads = threads, Memory = memory };
        // What a program saves, Windows brings to the drive later with a thread of its own. Who saved is known from the order to write.
        var writers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        double first = double.NaN;
        // Threads that ended before the dump are known only by the process number in their events.
        var programs = threads.Values.GroupBy(o => o.Process).ToDictionary(g => g.Key, g => g.First().Name);
        using var source = new ETWTraceEventSource(file);
        var kernel = source.Kernel;
        // A thread that began and ended since the last look is known only from its own events.
        var alive = threads.Keys.ToHashSet();
        void Belongs(int thread, int process) => Note(threads, alive, programs, thread, process);
        void Seen(double t) { if (double.IsNaN(first)) first = t; data.End = Math.Max(data.End, t); }
        kernel.ThreadCSwitch += e =>
        {
            Seen(e.TimeStampRelativeMSec);
            Belongs(e.NewThreadID, e.NewProcessID);
            Belongs(e.OldThreadID, e.OldProcessID);
            // Thread states: 4 terminated, 5 waiting. Wait reason 13 = WrUserRequest: the wait inside GetMessage.
            data.Switches.Add(new(e.TimeStampRelativeMSec, e.ProcessorNumber, e.OldThreadID, e.NewThreadID, (int)e.OldThreadState is 4 or 5, (int)e.OldThreadWaitReason == 13));
        };
        // Bit 0: made runnable from a deferred routine, so the thread on that processor is only a bystander.
        kernel.DispatcherReadyThread += e => data.Readies.Add(new(e.TimeStampRelativeMSec, e.ProcessorNumber, e.AwakenedThreadID, ((int)e.Flags & 1) != 0));
        void Disk(DiskIOTraceData e, bool write) =>
            data.Disk.Add(new(e.TimeStampRelativeMSec - e.ElapsedTimeMSec, e.TimeStampRelativeMSec, e.ThreadID, e.FileName ?? "", e.TransferSize, write, e.DiskNumber));
        kernel.DiskIORead += e => Disk(e, false);
        kernel.DiskIOWrite += e => Disk(e, true);
        kernel.ThreadStart += e => Belongs(e.ThreadID, e.ProcessID);
        kernel.ThreadStop += e => Belongs(e.ThreadID, e.ProcessID);
        source.AllEvents += e =>
        {
            // DXGI Present start = 42, multi-plane present = 55; Direct3D 9 present = 1.
            if (e.ProviderGuid == Dxgi && (int)e.ID is 42 or 55 || e.ProviderGuid == D3D9 && (int)e.ID == 1)
                data.Presents.Add(new(e.TimeStampRelativeMSec, e.ProcessID, e.ThreadID));
        };
        var calls = new BlockedStretches(200, 5000);
        DriverCalls.Listen(kernel, (e, routine, ms, _) =>
        {
            double end = e.TimeStampRelativeMSec * 1000;
            calls.Add(e.ProcessorNumber, end - ms * 1000, end, routine);
            data.DriversSeen = true;
        });
        kernel.FileIOWrite += e => { if (e.FileName is { Length: > 0 } name) writers[name] = e.ThreadID; };
        source.Process();
        calls.Finish();
        if (data.DriversSeen)
        {
            var map = DriverMap.Now();
            void Take(IEnumerable<BlockedStretch> all, bool many)
            {
                foreach (var s in all)
                    data.Drivers.Add(new(s.Cpu, s.StartUs / 1000, (s.StartUs + s.LengthUs) / 1000, [.. s.Parts.GroupBy(p => map.Of(p.Key), StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.Sum(p => p.Value) / 1000))], many));
            }
            Take(calls.Found, false);
            Take(calls.Pooled, true);
        }
        for (int i = 0; i < data.Disk.Count; i++)
            if (data.Disk[i] is { Write: true } d && (!threads.TryGetValue(d.Thread, out var by) || by.Process == 4) && writers.TryGetValue(d.File, out int writer)) data.Disk[i] = d with { For = writer };
        data.Start = double.IsNaN(first) ? 0 : first;
        data.StartUtc = source.SessionStartTime.ToUniversalTime();
        return data;
    }

    /// <summary>
    /// Notes to whom a thread belongs that has ended since. Windows soon gives its number to another one: of 1752 numbers in a busy trace of
    /// twenty seconds 1383 had been used by several programs. Such a number belongs to nobody then, which is better than to the wrong one.
    /// </summary>
    /// <param name="alive">Threads that existed at the end; about them nobody has to guess.</param>
    internal static void Note(Dictionary<int, ThreadOwner> threads, HashSet<int> alive, Dictionary<int, string> programs, int thread, int process)
    {
        if (thread <= 0 || process <= 0 || alive.Contains(thread)) return;
        if (!threads.TryGetValue(thread, out var known)) threads[thread] = new(process, programs.GetValueOrDefault(process, ""));
        else if (known.Process != process) threads[thread] = new(0, "");
    }

    /// <summary>Which program every existing thread belongs to.</summary>
    internal static Dictionary<int, ThreadOwner> Owners() => Owners(out _);

    private static unsafe Dictionary<int, ThreadOwner> Owners(out IReadOnlyList<(string Name, int Process, long Bytes)> memory)
    {
        var bytes = new Dictionary<string, (int Process, long Bytes)>(StringComparer.OrdinalIgnoreCase);
        memory = [];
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
                // Programs of many processes (browsers) count as one.
                if (name.Length > 0) bytes[name] = (pid, bytes.GetValueOrDefault(name).Bytes + *(long*)(p + 200));
                if (pid != 0)
                    for (uint i = 0, n = *(uint*)(p + 4); i < n; i++) map[(int)*(long*)(p + 256 + i * 80 + 48)] = new(pid, name);
                if (*(uint*)p == 0) break;
            }
        }
        finally { NativeMemory.Free(buffer); }
        memory = [.. bytes.OrderByDescending(b => b.Value.Bytes).Take(5).Select(b => (b.Key, b.Value.Process, b.Value.Bytes))];
        return map;
    }

    public void Dispose() => Stop();

    [DllImport("ntdll.dll")]
    private static extern unsafe int NtQuerySystemInformation(int kind, byte* buffer, uint size, out uint needed);
}
