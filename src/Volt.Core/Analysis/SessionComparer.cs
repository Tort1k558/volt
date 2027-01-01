using Volt.Core.Model;

namespace Volt.Core.Analysis;

public sealed record CompareRow(MetricInfo Metric, string DeviceName, SeriesStats A, SeriesStats B)
{
    public bool Comparable => A.HasData && B.HasData;
    /// <summary>B minus A, in the metric's own unit.</summary>
    public double DeltaAvg => Comparable ? B.Avg - A.Avg : double.NaN;
    public double DeltaMax => Comparable ? B.Max - A.Max : double.NaN;
}

/// <param name="Key">Localisation key of the warning text.</param>
public sealed record CompareWarning(string Key, string A, string B);

public sealed class CompareResult
{
    public required IReadOnlyList<CompareRow> Rows { get; init; }
    public required IReadOnlyList<CompareWarning> Warnings { get; init; }
    public required TimeRange RangeA { get; init; }
    public required TimeRange RangeB { get; init; }
}

/// <summary>Compares the same metrics of the same devices over two independently chosen intervals.</summary>
public static class SessionComparer
{
    public const double DurationTolerance = 0.10;
    /// <summary>Below this share of expected polls the comparison warns about gaps.</summary>
    public const double CoverageFloor = 0.99;

    public static CompareResult Compare(SessionData a, TimeRange rangeA, SessionData b, TimeRange rangeB)
    {
        var rows = new List<CompareRow>();
        var inB = b.Series.ToDictionary(s => (s.Metric.DeviceKey, s.Metric.Key));
        foreach (var sa in a.Series)
        {
            if (!inB.TryGetValue((sa.Metric.DeviceKey, sa.Metric.Key), out var sb)) continue;
            if (sa.Metric.Unit != sb.Metric.Unit) continue;
            var statsA = Aggregator.Compute(sa, rangeA, a.Info.PeriodMs);
            var statsB = Aggregator.Compute(sb, rangeB, b.Info.PeriodMs);
            if (!statsA.HasData && !statsB.HasData) continue;
            rows.Add(new CompareRow(sa.Metric, a.DeviceName(sa.Metric.DeviceKey), statsA, statsB));
        }

        return new CompareResult { Rows = rows, Warnings = BuildWarnings(a, rangeA, b, rangeB), RangeA = rangeA, RangeB = rangeB };
    }

    private static List<CompareWarning> BuildWarnings(SessionData a, TimeRange rangeA, SessionData b, TimeRange rangeB)
    {
        var warnings = new List<CompareWarning>();
        static string Seconds(long ms) => (ms / 1000.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        static string Percent(double share) => Volt.Core.Localization.ArgText.Number(share * 100);

        long la = rangeA.LengthMs, lb = rangeB.LengthMs;
        if (Math.Abs(la - lb) > DurationTolerance * Math.Max(la, lb))
            warnings.Add(new CompareWarning("compare.warn.duration", Seconds(la), Seconds(lb)));

        if (a.Info.PeriodMs != b.Info.PeriodMs)
            warnings.Add(new CompareWarning("compare.warn.period", Volt.Core.Localization.ArgText.Number(a.Info.PeriodMs / 1000.0, 2), Volt.Core.Localization.ArgText.Number(b.Info.PeriodMs / 1000.0, 2)));

        double covA = Aggregator.FrameCoverage(a.FrameOffsetsMs, rangeA, a.Info.PeriodMs);
        double covB = Aggregator.FrameCoverage(b.FrameOffsetsMs, rangeB, b.Info.PeriodMs);
        if (covA < CoverageFloor || covB < CoverageFloor)
            warnings.Add(new CompareWarning("compare.warn.gaps", Percent(covA), Percent(covB)));

        if (a.Info.Status != SessionStatus.Completed || b.Info.Status != SessionStatus.Completed)
            warnings.Add(new CompareWarning("compare.warn.status", a.Info.Status.ToString(), b.Info.Status.ToString()));

        var sa = a.Info.Snapshot;
        var sb = b.Info.Snapshot;
        if (sa is null || sb is null)
        {
            warnings.Add(new CompareWarning("compare.warn.nosnapshot", sa is null ? "-" : "+", sb is null ? "-" : "+"));
            return warnings;
        }

        foreach (var ga in sa.Gpus)
        {
            var gb = sb.Gpus.FirstOrDefault(g => g.Name == ga.Name);
            if (gb is not null && gb.DriverVersion != ga.DriverVersion)
                warnings.Add(new CompareWarning("compare.warn.driver", $"{ga.Name}: {ga.DriverVersion}", gb.DriverVersion));
        }

        if (sa.Drivers.Count > 0 && sb.Drivers.Count > 0)
        {
            var before = sa.Drivers.Select(Split).GroupBy(d => d.Device).ToDictionary(g => g.Key, g => g.First().Version);
            var after = sb.Drivers.Select(Split).GroupBy(d => d.Device).ToDictionary(g => g.Key, g => g.First().Version);
            foreach (var (device, version) in after)
            {
                if (before.TryGetValue(device, out string? old) && old != version)
                    warnings.Add(new CompareWarning("compare.warn.driverChanged", $"{device}: {old}", version));
                else if (!before.ContainsKey(device))
                    warnings.Add(new CompareWarning("compare.warn.driverAdded", device, version));
            }
            foreach (var device in before.Keys.Where(k => !after.ContainsKey(k)))
                warnings.Add(new CompareWarning("compare.warn.driverRemoved", device, before[device]));
        }

        static (string Device, string Version) Split(string entry)
        {
            var parts = entry.Split('|');
            return (parts[0], parts.Length > 2 ? parts[2] : "");
        }

        string HardwareLine(ConfigSnapshot s) => string.Join(" / ", new[] { s.Cpu.Name }.Concat(s.Gpus.Select(g => g.Name)));
        if (HardwareLine(sa) != HardwareLine(sb))
            warnings.Add(new CompareWarning("compare.warn.hardware", HardwareLine(sa), HardwareLine(sb)));
        if (sa.Os.Build != sb.Os.Build)
            warnings.Add(new CompareWarning("compare.warn.os", sa.Os.Build, sb.Os.Build));
        if (sa.Board.BiosVersion != sb.Board.BiosVersion)
            warnings.Add(new CompareWarning("compare.warn.bios", sa.Board.BiosVersion, sb.Board.BiosVersion));
        if (sa.Conditions.PowerPlan != sb.Conditions.PowerPlan)
            warnings.Add(new CompareWarning("compare.warn.powerplan", sa.Conditions.PowerPlan, sb.Conditions.PowerPlan));
        if (sa.Conditions.OnAcPower != sb.Conditions.OnAcPower)
            warnings.Add(new CompareWarning("compare.warn.acpower", Power(sa.Conditions.OnAcPower), Power(sb.Conditions.OnAcPower)));
        if (sa.Conditions.KernelDriverAvailable != sb.Conditions.KernelDriverAvailable)
            warnings.Add(new CompareWarning("compare.warn.access", sa.Conditions.KernelDriverAvailable ? "+" : "-", sb.Conditions.KernelDriverAvailable ? "+" : "-"));
        string Display(RunConditions c) => $"{c.DisplayWidth}x{c.DisplayHeight}@{c.DisplayRefreshHz}";
        if (Display(sa.Conditions) != Display(sb.Conditions))
            warnings.Add(new CompareWarning("compare.warn.display", Display(sa.Conditions), Display(sb.Conditions)));
        return warnings;

        static string Power(bool? ac) => ac switch { true => "AC", false => "battery", null => "?" };
    }
}
