using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;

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
    public double MaxUs => Math.Max(DpcMaxUs, IsrMaxUs);
    /// <summary>Calls of at least 500 and 1000 µs.</summary>
    public long Long { get; set; }
    public long VeryLong { get; set; }
    /// <summary>Share of one CPU spent in this driver's DPCs and ISRs.</summary>
    public double CpuShare(double seconds) => seconds <= 0 ? 0 : (DpcTotalUs + IsrTotalUs) / 1e6 / seconds;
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
}

/// <summary>
/// Measures how long each kernel driver runs in DPC and ISR routines, through the Windows kernel ETW provider (the
/// method LatencyMon and xperf use). Long DPCs/ISRs (hundreds of µs or more) delay audio and frames and cause
/// crackling and micro-stutter. Requires administrator rights.
/// </summary>
public sealed class DpcMonitor
{
    private sealed record Module(ulong Base, ulong End, string Name);

    public static bool IsSupported => TraceEventSession.IsElevated() == true;

    public static DpcReport Measure(TimeSpan duration, CancellationToken cancellation = default, IProgress<double>? progress = null)
    {
        var report = new DpcReport();
        if (TraceEventSession.IsElevated() != true) { report.Error = "admin"; return report; }

        var modules = new List<Module>();
        var byDriver = new Dictionary<string, DriverLatency>(StringComparer.OrdinalIgnoreCase);
        var pending = new List<(ulong Routine, double Us, bool Isr)>();

        // The NT Kernel Logger session can only exist once system-wide; a leftover one from a crash is replaced.
        using var session = new TraceEventSession(KernelTraceEventParser.KernelSessionName) { StopOnDispose = true };
        session.EnableKernelProvider(KernelTraceEventParser.Keywords.DeferedProcedureCalls | KernelTraceEventParser.Keywords.Interrupt
                                     | KernelTraceEventParser.Keywords.ImageLoad);
        var kernel = session.Source.Kernel;
        void AddImage(ImageLoadTraceData d)
        {
            if (d.ProcessID != 0 && d.ProcessID != 4) return; // drivers are loaded into the System process
            string name = Path.GetFileName(d.FileName);
            if (name.Length == 0) return;
            lock (modules) modules.Add(new Module(d.ImageBase, d.ImageBase + (ulong)d.ImageSize, name));
        }
        kernel.ImageDCStart += AddImage;
        kernel.ImageLoad += AddImage;
        kernel.PerfInfoDPC += d => { lock (pending) pending.Add((d.Routine, d.ElapsedTimeMSec * 1000, false)); };
        kernel.PerfInfoThreadedDPC += d => { lock (pending) pending.Add((d.Routine, d.ElapsedTimeMSec * 1000, false)); };
        kernel.PerfInfoTimerDPC += d => { lock (pending) pending.Add((d.Routine, d.ElapsedTimeMSec * 1000, false)); };
        kernel.PerfInfoISR += d => { lock (pending) pending.Add((d.Routine, d.ElapsedTimeMSec * 1000, true)); };

        var processing = Task.Run(() => session.Source.Process());
        var started = DateTime.UtcNow;
        while (DateTime.UtcNow - started < duration && !cancellation.IsCancellationRequested)
        {
            Thread.Sleep(250);
            progress?.Report(Math.Min(1, (DateTime.UtcNow - started) / duration));
        }
        report.Seconds = (DateTime.UtcNow - started).TotalSeconds;
        session.Stop();
        processing.Wait(TimeSpan.FromSeconds(10));

        var sorted = modules.OrderBy(m => m.Base).ToList();
        string Resolve(ulong address)
        {
            int lo = 0, hi = sorted.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (address < sorted[mid].Base) hi = mid - 1;
                else if (address >= sorted[mid].End) lo = mid + 1;
                else return sorted[mid].Name;
            }
            return "unknown";
        }
        foreach (var (routine, us, isr) in pending)
        {
            string name = Resolve(routine);
            if (!byDriver.TryGetValue(name, out var d)) byDriver[name] = d = new DriverLatency { Driver = name };
            if (us >= Volt.Core.Analysis.DriverDelays.LongUs) d.Long++;
            if (us >= Volt.Core.Analysis.DriverDelays.VeryLongUs) d.VeryLong++;
            if (isr) { d.IsrCount++; d.IsrTotalUs += us; d.IsrMaxUs = Math.Max(d.IsrMaxUs, us); }
            else { d.DpcCount++; d.DpcTotalUs += us; d.DpcMaxUs = Math.Max(d.DpcMaxUs, us); }
        }
        report.Drivers = byDriver.Values.OrderByDescending(d => d.MaxUs).ToList();
        return report;
    }
}
