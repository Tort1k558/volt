using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Volt.Windows.Interop;

namespace Volt.Windows.Crashes;

/// <summary>Windows had hardly any memory left to promise (event 2004).</summary>
/// <param name="LimitBytes">Physical memory and page file together: more cannot be promised to programs.</param>
public sealed record MemoryShortage(DateTime TimeUtc, long LimitBytes, long RamBytes, IReadOnlyList<(string Name, long Bytes)> Largest);

/// <param name="Advice">
/// "grown": the limit is much higher now than it was; "small": the page file is too small for this PC; "programs": the limit
/// is generous, so the programs need more than the PC has.
/// </param>
public sealed record ShortageReport(int Count, int RecentCount, DateTime LastUtc, long LimitBytes, long RamBytes, long LimitNowBytes, IReadOnlyList<(string Name, int Times, long MostBytes)> Programs, string Advice);

/// <summary>
/// Games and programs that close "for no reason" often got no memory any more, although the modules are fine. Windows notes
/// that, with the largest programs of the moment, but tells nobody.
/// </summary>
public static class MemoryShortages
{
    public const int RecentDays = 30;

    public static List<MemoryShortage> Read(int days = 365)
    {
        var list = new List<MemoryShortage>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName,
                $"*[System[Provider[@Name='Microsoft-Windows-Resource-Exhaustion-Detector'] and EventID=2004 and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]"));
            while (reader.ReadEvent() is { } e)
                using (e)
                    if (e.TimeCreated is { } time && Parse(time.ToUniversalTime(), e.ToXml()) is { } s) list.Add(s);
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException) { /* the log may be unreadable under some policies */ }
        return list;
    }

    internal static MemoryShortage? Parse(DateTime timeUtc, string xml)
    {
        var info = XDocument.Parse(xml).Descendants().FirstOrDefault(x => x.Name.LocalName == "MemoryExhaustionInfo");
        if (info is null) return null;
        static long Number(XElement? parent, string name) =>
            long.TryParse(parent?.Elements().FirstOrDefault(x => x.Name.LocalName == name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
        var system = info.Elements().FirstOrDefault(x => x.Name.LocalName == "SystemInfo");
        var programs = info.Elements().Where(x => x.Name.LocalName == "ProcessInfo").Elements()
            .Select(p => (Name: p.Elements().FirstOrDefault(x => x.Name.LocalName == "Name")?.Value ?? "", Bytes: Number(p, "CommitCharge"))).Where(p => p.Name.Length > 0 && p.Bytes > 0).ToList();
        long limit = Number(system, "SystemCommitLimit");
        return limit > 0 ? new(timeUtc, limit, Number(system, "PhysicalMemorySize"), programs) : null;
    }

    /// <param name="limitNow">Present limit; 0 when unknown.</param>
    public static ShortageReport? Report(IReadOnlyList<MemoryShortage> all, DateTime nowUtc, long limitNow)
    {
        if (all.Count == 0) return null;
        var sorted = all.OrderByDescending(s => s.TimeUtc).ToList();
        // The usual limit, not that of the last event: Windows enlarges the page file by itself when it may.
        var limits = all.Select(s => s.LimitBytes).Order().ToList();
        long limit = limits[limits.Count / 2], ram = sorted[0].RamBytes;
        var programs = all.Where(s => s.Largest.Count > 0).GroupBy(s => s.Largest[0].Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.First().Largest[0].Name, Times: g.Count(), MostBytes: g.Max(s => s.Largest[0].Bytes))).OrderByDescending(p => p.Times).ThenByDescending(p => p.MostBytes).Take(5).ToList();
        string advice = limitNow > limit * 1.25 ? "grown" : ram > 0 && limit < ram * 1.5 ? "small" : "programs";
        return new(all.Count, all.Count(s => s.TimeUtc > nowUtc.AddDays(-RecentDays)), sorted[0].TimeUtc, limit, ram, limitNow, programs, advice);
    }

    /// <summary>
    /// The most memory programs are known to have asked for, in MB: in recordings, since the start of Windows, and at the
    /// moments when there was none left. How much of the page file is filled says nothing about that: promised memory needs
    /// room there even if it is never written. NaN when nothing is known.
    /// </summary>
    public static double MostPromisedMB(double recordedMB, long sinceStartBytes, ShortageReport? shortage)
    {
        double most = Math.Max(double.IsFinite(recordedMB) ? recordedMB : 0, Math.Max(sinceStartBytes, shortage?.LimitBytes ?? 0) / (double)(1 << 20));
        return most > 0 ? most : double.NaN;
    }

    /// <summary>The most memory promised to programs since Windows started, in bytes; 0 when unknown.</summary>
    public static long MostSinceStart()
    {
        var info = new Native.PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<Native.PERFORMANCE_INFORMATION>() };
        return Native.GetPerformanceInfo(ref info, info.cb) ? (long)(info.CommitPeak * info.PageSize) : 0;
    }

    /// <summary>Memory that Windows can promise to programs at this moment, in bytes; 0 when unknown.</summary>
    public static long LimitNow()
    {
        var info = new Native.PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<Native.PERFORMANCE_INFORMATION>() };
        return Native.GetPerformanceInfo(ref info, info.cb) ? (long)(info.CommitLimit * info.PageSize) : 0;
    }
}
