using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;
using Volt.Core.Analysis;

namespace Volt.Windows.Latency;

/// <summary>DPC and ISR execution statistics of one driver.</summary>
public sealed class DriverLatency
{
    public string Driver { get; init; } = "";
    public long DpcCount { get; set; }
    public double DpcTotalUs { get; set; }
    public double DpcMaxUs { get; set; }
    public long IsrCount { get; set; }
    public double IsrTotalUs { get; set; }
    public double IsrMaxUs { get; set; }
    /// <summary>Longest time without a break in which this driver had the largest part; several calls in a row count as one.</summary>
    public double StretchMaxUs { get; set; }
    public double MaxUs => Math.Max(StretchMaxUs, Math.Max(DpcMaxUs, IsrMaxUs));
    /// <summary>Times without a break of at least 500 and 1000 µs in which this driver had the largest part.</summary>
    public long Long { get; set; }
    public long VeryLong { get; set; }
    /// <summary>Its own work, without interrupts of others in the middle of it.</summary>
    public double OwnUs { get; set; }
    /// <summary>Share of one CPU spent in this driver's DPCs and ISRs.</summary>
    public double CpuShare(double seconds) => seconds <= 0 ? 0 : OwnUs / 1e6 / seconds;
}

public sealed class DpcReport
{
    public double Seconds { get; set; }
    public List<DriverLatency> Drivers { get; set; } = [];
    public long TotalDpc => Drivers.Sum(d => d.DpcCount);
    public long TotalIsr => Drivers.Sum(d => d.IsrCount);
    public double MaxDpcUs => Drivers.Select(d => d.DpcMaxUs).DefaultIfEmpty(0).Max();
    public double MaxIsrUs => Drivers.Select(d => d.IsrMaxUs).DefaultIfEmpty(0).Max();
    public string? Error { get; set; }
    /// <summary>Every time without a break of at least 500 µs, on the time axis of the measurement.</summary>
    public List<Volt.Core.Analysis.LongDelay> Delays { get; set; } = [];
    /// <summary>The moments the user has pointed out, on the same axis.</summary>
    public List<double> SaidMs { get; set; } = [];
    /// <summary>Who was found at work inside the long calls of drivers that work for others; empty when nobody had to look.</summary>
    public Dictionary<string, Dictionary<string, int>> Inside { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>The four kinds in which Windows reports that a driver has held a processor, in the order in which the calls ended.</summary>
internal static class DriverCalls
{
    public const KernelTraceEventParser.Keywords Keywords = KernelTraceEventParser.Keywords.DeferedProcedureCalls | KernelTraceEventParser.Keywords.Interrupt;

    /// <param name="call">Event at the end of the call, routine, length in ms, and whether it was an interrupt.</param>
    public static void Listen(KernelTraceEventParser kernel, Action<TraceEvent, ulong, double, bool> call)
    {
        kernel.PerfInfoDPC += d => call(d, d.Routine, d.ElapsedTimeMSec, false);
        kernel.PerfInfoThreadedDPC += d => call(d, d.Routine, d.ElapsedTimeMSec, false);
        kernel.PerfInfoTimerDPC += d => call(d, d.Routine, d.ElapsedTimeMSec, false);
        kernel.PerfInfoISR += d => call(d, d.Routine, d.ElapsedTimeMSec, true);
    }
}

/// <summary>Which driver an address belongs to. Windows lists all loaded drivers when a trace begins.</summary>
internal sealed class DriverMap
{
    private static readonly object Asking = new();
    private static (DriverMap Map, DateTime Utc)? _now;

    /// <summary>
    /// The drivers that are loaded now, for a trace that has forgotten its beginning. Asked at most once in five minutes: reading the
    /// stutters of a long evening asks thirty times.
    /// </summary>
    public static DriverMap Now()
    {
        lock (Asking)
        {
            if (_now is { } known && DateTime.UtcNow - known.Utc < TimeSpan.FromMinutes(5)) return known.Map;
            var map = new DriverMap();
            try
            {
                using var session = OwnTraces.Guarded(new TraceEventSession("Volt_DriverNames") { StopOnDispose = true });
                session.EnableKernelProvider(KernelTraceEventParser.Keywords.ImageLoad);
                map.Listen(session.Source.Kernel);
                var reading = Task.Run(() => session.Source.Process());
                // The list comes at once and then nothing more.
                for (int i = 0, before = -1; i < 20; i++) { Thread.Sleep(250); int count = map.Count; if (count > 0 && count == before) break; before = count; }
                session.Stop();
                reading.Wait(TimeSpan.FromSeconds(5));
            }
            catch (Exception) { /* without names the time of the drivers is still known */ }
            if (map.Count > 0) _now = (map, DateTime.UtcNow);
            return map;
        }
    }

    private int Count { get { lock (_all) return _all.Count; } }

    private readonly List<(ulong Base, ulong End, string Name)> _all = [];
    private bool _sorted;

    public void Listen(KernelTraceEventParser kernel)
    {
        kernel.ImageDCStart += Add;
        kernel.ImageLoad += Add;
    }

    private void Add(ImageLoadTraceData d)
    {
        if (d.ProcessID != 0 && d.ProcessID != 4) return; // drivers are loaded into the System process
        string name = Path.GetFileName(d.FileName);
        if (name.Length > 0) lock (_all) { _all.Add((d.ImageBase, d.ImageBase + (ulong)d.ImageSize, name)); _sorted = false; }
    }

    /// <summary>"" when it lies in no driver.</summary>
    public string Of(ulong address)
    {
        lock (_all)
        {
            if (!_sorted) { _all.Sort((a, b) => a.Base.CompareTo(b.Base)); _sorted = true; }
            int lo = 0, hi = _all.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (address < _all[mid].Base) hi = mid - 1;
                else if (address >= _all[mid].End) lo = mid + 1;
                else return _all[mid].Name;
            }
            return "";
        }
    }
}

/// <summary>
/// Measures how long each kernel driver runs in DPC and ISR routines, through the Windows kernel ETW provider (the
/// method LatencyMon and xperf use). Long DPCs/ISRs (hundreds of µs or more) delay audio and frames and cause
/// crackling and micro-stutter. Requires administrator rights.
/// </summary>
public sealed class DpcMonitor
{
    /// <summary>A session of its own: the one named "NT Kernel Logger" exists once, and taking it ended the measurement of other tools.</summary>
    private static string SessionName => OwnTraces.NameOf("Volt_Drivers");
    private const string Unknown = "unknown";

    public static bool IsSupported => TraceEventSession.IsElevated() == true;

    /// <param name="said">Moments in which the user noticed something ; read at the end.</param>
    /// <param name="longUs">What counts as long; lower for a check on a healthy PC.</param>
    public static DpcReport Measure(TimeSpan duration, CancellationToken cancellation = default, IProgress<double>? progress = null, Func<IReadOnlyList<DateTime>>? said = null, double longUs = DriverDelays.LongUs)
    {
        var report = new DpcReport();
        if (TraceEventSession.IsElevated() != true) { report.Error = "admin"; return report; }

        var map = new DriverMap();
        var calls = new Dictionary<ulong, DriverLatency>();
        var stretches = new BlockedStretches(longUs);
        // One pair of both clocks is enough to find the moments of the user on the axis of the trace.
        (DateTime Utc, double Ms) clock = default;

        using var session = OwnTraces.Guarded(new TraceEventSession(SessionName) { StopOnDispose = true });
        session.EnableKernelProvider(DriverCalls.Keywords | KernelTraceEventParser.Keywords.ImageLoad);
        var kernel = session.Source.Kernel;
        map.Listen(kernel);
        // Added up at once: five minutes on a busy PC are millions of calls.
        void Call(TraceEvent e, ulong routine, double ms, bool isr)
        {
            if (clock.Utc == default) clock = (e.TimeStamp.ToUniversalTime(), e.TimeStampRelativeMSec);
            double us = ms * 1000, end = e.TimeStampRelativeMSec * 1000;
            if (!calls.TryGetValue(routine, out var d)) calls[routine] = d = new();
            if (isr) { d.IsrCount++; d.IsrTotalUs += us; d.IsrMaxUs = Math.Max(d.IsrMaxUs, us); }
            else { d.DpcCount++; d.DpcTotalUs += us; d.DpcMaxUs = Math.Max(d.DpcMaxUs, us); }
            lock (stretches) stretches.Add(e.ProcessorNumber, end - us, end, routine);
        }
        DriverCalls.Listen(kernel, Call);

        string Main(BlockedStretch s) => s.Parts.GroupBy(x => map.Of(x.Key), StringComparer.OrdinalIgnoreCase).MaxBy(g => g.Sum(x => x.Value))!.Key is { Length: > 0 } name ? name : Unknown;

        var processing = Task.Run(() => session.Source.Process());
        InsideWatch? inside = null;
        int looked = 0, carried = 0;
        var started = DateTime.UtcNow;
        try
        {
            while (DateTime.UtcNow - started < duration && !cancellation.IsCancellationRequested)
            {
                Thread.Sleep(250);
                progress?.Report(Math.Min(1, (DateTime.UtcNow - started) / duration));
                if (inside is not null) continue;
                List<BlockedStretch> fresh;
                lock (stretches) { fresh = stretches.Found.GetRange(looked, stretches.Found.Count - looked); looked = stretches.Found.Count; }
                carried += fresh.Count(s => DriverDelays.IsCarrier(Main(s)));
                // Only now: looking a thousand times a second keeps the processor from sleeping, which on a laptop changes what is measured.
                if (carried < 2) continue;
                // A long time may consist of several calls, so shorter ones are looked into as well.
                try { inside = new InsideWatch(longUs / 5); }
                catch (Exception) { carried = int.MinValue; /* the answer then says that it is not known */ }
            }
            report.Seconds = (DateTime.UtcNow - started).TotalSeconds;
        }
        finally
        {
            session.Stop();
            processing.Wait(TimeSpan.FromSeconds(10));
            if (inside is not null) report.Inside = inside.Finish();
        }

        lock (stretches) stretches.Finish();
        var byDriver = new Dictionary<string, DriverLatency>(StringComparer.OrdinalIgnoreCase);
        DriverLatency Driver(string name) => byDriver.TryGetValue(name, out var d) ? d : byDriver[name] = new() { Driver = name };
        foreach (var (routine, c) in calls)
        {
            var d = Driver(map.Of(routine) is { Length: > 0 } name ? name : Unknown);
            d.DpcCount += c.DpcCount; d.DpcTotalUs += c.DpcTotalUs; d.DpcMaxUs = Math.Max(d.DpcMaxUs, c.DpcMaxUs);
            d.IsrCount += c.IsrCount; d.IsrTotalUs += c.IsrTotalUs; d.IsrMaxUs = Math.Max(d.IsrMaxUs, c.IsrMaxUs);
            d.OwnUs += stretches.OwnUs.GetValueOrDefault(routine);
        }
        foreach (var s in stretches.Found)
        {
            var d = Driver(Main(s));
            d.Long++;
            if (s.LengthUs >= longUs * DriverDelays.VeryLongUs / DriverDelays.LongUs) d.VeryLong++;
            d.StretchMaxUs = Math.Max(d.StretchMaxUs, s.LengthUs);
            report.Delays.Add(new(s.StartUs / 1000, s.LengthUs, d.Driver));
        }
        if (clock.Utc != default && said is not null) report.SaidMs = said().Select(x => clock.Ms + (x - clock.Utc).TotalMilliseconds).ToList();
        report.Drivers = byDriver.Values.OrderByDescending(d => d.MaxUs).ToList();
        return report;
    }
}

/// <summary>
/// Looks a thousand times a second at what every processor does and keeps the looks that fell into a long driver call. Their stacks
/// show which driver was at work inside a routine of Windows. Needs administrator rights.
/// </summary>
internal sealed class InsideWatch : IDisposable
{
    private static string SessionName => OwnTraces.NameOf("Volt_Inside");
    /// <summary>A driver call is over long before that many looks have been taken.</summary>
    private const int Kept = 512;
    private readonly TraceEventSession _session = OwnTraces.Guarded(new(SessionName) { StopOnDispose = true });
    private readonly DriverMap _map = new();
    private readonly Dictionary<int, Queue<(double Ms, ulong[] Stack)>> _looks = [];
    private readonly List<(ulong Routine, ulong[] Stack)> _found = [];
    private readonly Task _processing;
    /// <summary>All looks with a stack, to tell "nobody was there" from "Windows gave nothing".</summary>
    public long Looks { get; private set; }

    public InsideWatch(double longUs)
    {
        try
        {
            _session.EnableKernelProvider(DriverCalls.Keywords | KernelTraceEventParser.Keywords.ImageLoad
                | KernelTraceEventParser.Keywords.Profile, KernelTraceEventParser.Keywords.Profile);
            var kernel = _session.Source.Kernel;
            _map.Listen(kernel);
            kernel.StackWalkStack += s =>
            {
                Looks++;
                if (!_looks.TryGetValue(s.ProcessorNumber, out var queue)) _looks[s.ProcessorNumber] = queue = new();
                var stack = new ulong[Math.Min(s.FrameCount, 48)];
                for (int i = 0; i < stack.Length; i++) stack[i] = s.InstructionPointer(i);
                queue.Enqueue((s.EventTimeStampRelativeMSec, stack));
                if (queue.Count > Kept) queue.Dequeue();
            };
            void Call(TraceEvent e, ulong routine, double ms)
            {
                if (ms * 1000 < longUs || !_looks.TryGetValue(e.ProcessorNumber, out var queue)) return;
                foreach (var (at, stack) in queue) if (at >= e.TimeStampRelativeMSec - ms && at <= e.TimeStampRelativeMSec && _found.Count < 100_000) _found.Add((routine, stack));
            }
            DriverCalls.Listen(kernel, (e, routine, ms, _) => Call(e, routine, ms));
            _processing = Task.Run(() => _session.Source.Process());
        }
        catch { _session.Dispose(); throw; }
    }

    /// <summary>For every routine's driver, who was at work inside its long calls and how often.</summary>
    public Dictionary<string, Dictionary<string, int>> Finish()
    {
        var all = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        try { _session.Stop(); } catch (Exception) { /* somebody has ended it; what there is counts */ }
        if (!_processing.Wait(TimeSpan.FromSeconds(10))) return all;
        foreach (var (routine, stack) in _found)
        {
            string driver = _map.Of(routine);
            if (driver.Length == 0) continue;
            string worker = DriverDelays.Worker(stack.Select(_map.Of).ToList(), driver);
            if (!all.TryGetValue(driver, out var by)) all[driver] = by = new(StringComparer.OrdinalIgnoreCase);
            by[worker] = by.GetValueOrDefault(worker) + 1;
        }
        Dispose();
        return all;
    }

    public void Dispose() => _session.Dispose();
}
