using System.Globalization;
using System.Net;
using System.Text;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Core.Model;

namespace Volt.Storage.Export;

/// <summary>
/// Self-contained HTML report: inline CSS and inline SVG only, no scripts, no external resources, no links.
/// Every piece of text that comes from data is HTML-encoded.
/// </summary>
public static class HtmlReport
{
    private static readonly MetricRole[] ChartRoles =
    [
        MetricRole.CpuLoadTotal, MetricRole.CpuTemperature, MetricRole.CpuFrequency, MetricRole.CpuPower,
        MetricRole.GpuLoad, MetricRole.GpuTemperature, MetricRole.GpuHotspot, MetricRole.GpuPower, MetricRole.GpuMemoryUsed,
        MetricRole.CommitPercent, MetricRole.RamAvailable, MetricRole.DiskTemperature,
    ];

    private const string Css = """
        :root{color-scheme:light dark;--bg:#ffffff;--fg:#1b1b1f;--muted:#5d5f66;--line:#d6d7dc;--card:#f5f6f8;--accent:#0b62c4;--warn:#8a5300;--crit:#b3261e;--band:#8a5300}
        @media (prefers-color-scheme:dark){:root{--bg:#17181b;--fg:#ececf0;--muted:#a3a5ad;--line:#3a3c43;--card:#202226;--accent:#7ab7ff;--warn:#ffc266;--crit:#ff8a80;--band:#ffc266}}
        *{box-sizing:border-box}
        body{margin:0;padding:24px;background:var(--bg);color:var(--fg);font:14px/1.5 "Segoe UI",system-ui,sans-serif}
        main{max-width:960px;margin:0 auto}
        h1{font-size:24px;margin:0 0 4px}
        h2{font-size:18px;margin:32px 0 8px;padding-bottom:4px;border-bottom:1px solid var(--line)}
        h3{font-size:14px;margin:16px 0 4px}
        p{margin:4px 0}
        .muted{color:var(--muted)}
        table{border-collapse:collapse;width:100%;margin:8px 0}
        th,td{text-align:left;padding:4px 8px;border-bottom:1px solid var(--line);vertical-align:top}
        th{font-weight:600;color:var(--muted)}
        td.num,th.num{text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap}
        .card{background:var(--card);border:1px solid var(--line);border-radius:6px;padding:12px;margin:8px 0}
        .level{font-weight:600;white-space:nowrap}
        .level.warning{color:var(--warn)}
        .level.critical{color:var(--crit)}
        svg{display:block;width:100%;height:auto;margin:4px 0 12px}
        svg text{font:11px "Segoe UI",system-ui,sans-serif;fill:var(--muted)}
        .grid{stroke:var(--line);stroke-width:1}
        .series{fill:none;stroke:var(--accent);stroke-width:1.5;stroke-linejoin:round}
        .dot{fill:var(--accent)}
        .band{fill:url(#hatch);stroke:var(--band);stroke-width:1}
        .hatch{stroke:var(--band);stroke-width:1.5}
        .mark{stroke:var(--band);stroke-width:1;stroke-dasharray:3 3}
        """;

    public static string Build(SessionData data, Localizer loc, ExportOptions options)
    {
        var culture = loc.Culture;
        var range = TimeRange.Whole(data);
        int period = data.Info.PeriodMs;
        var sb = new StringBuilder(64 * 1024);

        sb.Append("<!DOCTYPE html>\n<html lang=\"").Append(E(loc.Language)).Append("\">\n<head>\n<meta charset=\"utf-8\">\n");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append("<title>").Append(E(loc["report.title"])).Append(" — ").Append(E(data.Info.Name)).Append("</title>\n");
        sb.Append("<style>\n").Append(Css).Append("\n</style>\n</head>\n<body>\n<main>\n");
        // One shared hatch pattern for event bands: events stay visible without relying on colour.
        sb.Append("<svg width=\"0\" height=\"0\" style=\"position:absolute\" aria-hidden=\"true\"><defs><pattern id=\"hatch\" width=\"6\" height=\"6\" patternUnits=\"userSpaceOnUse\" patternTransform=\"rotate(45)\"><line class=\"hatch\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"6\"/></pattern></defs></svg>\n");

        sb.Append("<h1>").Append(E(data.Info.Name)).Append("</h1>\n");
        sb.Append("<p class=\"muted\">").Append(E(loc["report.title"])).Append(" · ").Append(E(loc.Format("report.generated", options.AppVersion))).Append("</p>\n");

        // ---- session and conditions ----
        sb.Append("<h2>").Append(E(loc["report.session"])).Append("</h2>\n<table>\n");
        Row(sb, loc["report.started"], data.Info.StartedUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        Row(sb, loc["report.duration"], ValueFormatter.Duration(data.Info.DurationMs));
        Row(sb, loc["report.period"], loc.Format("report.seconds", (period / 1000.0).ToString("0.#", culture)));
        Row(sb, loc["report.status"], loc["session.status." + data.Info.Status]);
        if (options.IncludeNote && data.Info.Note.Length > 0) Row(sb, loc["report.note"], data.Info.Note);
        sb.Append("</table>\n");

        var snap = data.Info.Snapshot;
        if (snap is not null)
        {
            sb.Append("<h2>").Append(E(loc["report.conditions"])).Append("</h2>\n<table>\n");
            Row(sb, loc["report.os"], $"{snap.Os.Name} {snap.Os.DisplayVersion} ({snap.Os.Build})".Trim());
            Row(sb, loc["report.cpu"], $"{snap.Cpu.Name} — {snap.Cpu.Cores}/{snap.Cpu.Threads}");
            Row(sb, loc["report.board"], $"{snap.Board.Manufacturer} {snap.Board.Product}".Trim());
            Row(sb, loc["report.bios"], $"{snap.Board.BiosVersion} {snap.Board.BiosDate}".Trim());
            Row(sb, loc["report.ram"], ValueFormatter.Bytes(snap.RamTotalBytes, culture) + (snap.RamModules.Count > 0
                ? " — " + string.Join("; ", snap.RamModules.Select(m => $"{m.Slot}: {m.Manufacturer} {m.PartNumber} {ValueFormatter.Bytes(m.CapacityBytes, culture)}{(m.ConfiguredSpeed > 0 ? $" {m.ConfiguredSpeed}{ValueFormatter.Unit(" MT/s", culture)}" : "")}".Trim()))
                : ""));
            foreach (var gpu in snap.Gpus)
                Row(sb, loc["report.gpu"], $"{gpu.Name}, {ValueFormatter.Bytes(gpu.DedicatedMemoryBytes, culture)}, {loc.Format("report.gpu.driver", gpu.DriverVersion, gpu.DriverDate)}");
            foreach (var disk in snap.Disks)
                Row(sb, loc["report.disk"], $"{disk.Model}, {ValueFormatter.Bytes(disk.SizeBytes, culture)} {disk.Interface} {disk.MediaType}".Trim());
            var c = snap.Conditions;
            Row(sb, loc["report.powerplan"], c.PowerPlan);
            Row(sb, loc["report.acpower"], loc[c.OnAcPower switch { true => "report.acpower.ac", false => "report.acpower.battery", null => "report.acpower.unknown" }]);
            if (c.DisplayWidth > 0) Row(sb, loc["report.display"], $"{c.DisplayWidth}×{c.DisplayHeight}, {c.DisplayRefreshHz}{ValueFormatter.Unit(" Hz", loc.Culture)}");
            Row(sb, loc["report.access"], loc[c.KernelDriverAvailable ? "report.access.full" : "report.access.limited"]);
            sb.Append("</table>\n");
        }

        // ---- limits and coverage ----
        sb.Append("<h2>").Append(E(loc["report.limits"])).Append("</h2>\n<p>").Append(E(loc["report.limits.text"])).Append("</p>\n");
        sb.Append("<h2>").Append(E(loc["report.coverage"])).Append("</h2>\n");
        long expected = period > 0 ? range.LengthMs / period + 1 : data.FrameOffsetsMs.Length;
        double share = Aggregator.FrameCoverage(data.FrameOffsetsMs, range, period);
        sb.Append("<p>").Append(E(loc.Format("report.coverage.frames", data.FrameOffsetsMs.Length, expected, (share * 100).ToString("0.0", culture)))).Append("</p>\n");

        // ---- checks ----
        sb.Append("<h2>").Append(E(loc["report.checks"])).Append("</h2>\n<table>\n");
        foreach (var check in data.Checks)
        {
            string state = loc["check." + check.State];
            if (check.State == CheckState.NotChecked && check.Missing.Count > 0)
                state += ". " + loc.Format("check.missing", string.Join(", ", check.Missing.Select(m => loc.Has("role." + m) ? loc["role." + m] : m)));
            Row(sb, loc[$"rule.{check.RuleId}.name"] + $" ({check.RuleId} v{check.RuleVersion})", state);
        }
        sb.Append("</table>\n");

        // ---- events ----
        var events = data.Events.Where(e => e.Kind != EventKind.Marker || options.IncludeNote).OrderBy(e => e.StartMs).ToList();
        sb.Append("<h2>").Append(E(loc["report.events"])).Append("</h2>\n");
        if (!events.Any(e => e.Kind != EventKind.Marker))
            sb.Append("<p>").Append(E(loc["report.noevents"])).Append("</p>\n");
        foreach (var ev in events)
        {
            string level = ev.Severity.ToString().ToLowerInvariant();
            string time = ev.EndMs > ev.StartMs
                ? $"{ValueFormatter.Duration(ev.StartMs)} – {ValueFormatter.Duration(ev.EndMs)}"
                : ValueFormatter.Duration(ev.StartMs);
            sb.Append("<div class=\"card\">\n<h3>").Append(E(EventText.Title(ev, loc))).Append("</h3>\n");
            sb.Append("<p><span class=\"level ").Append(level).Append("\">").Append(E(EventText.SeverityName(ev.Severity, loc))).Append("</span> · ")
              .Append(E(loc["report.event.time"])).Append(": ").Append(E(time)).Append("</p>\n");
            sb.Append("<p>").Append(E(EventText.Message(ev, loc, data.DeviceName(ev.DeviceKey)))).Append("</p>\n");
            string next = EventText.NextStep(ev, loc);
            if (next.Length > 0) sb.Append("<p><b>").Append(E(loc["report.event.next"])).Append(":</b> ").Append(E(next)).Append("</p>\n");
            string limits = EventText.Limits(ev, loc);
            if (limits.Length > 0) sb.Append("<p class=\"muted\"><b>").Append(E(loc["report.event.limits"])).Append(":</b> ").Append(E(limits)).Append("</p>\n");
            sb.Append("</div>\n");
        }

        // ---- frames ----
        if (options.FrameTimesMs is { Count: > 0 } frameTimes)
        {
            var st = Volt.Core.Analysis.FrameStats.Compute(frameTimes);
            if (st.HasData)
            {
                sb.Append("<h2>").Append(E(loc["frames.tab"])).Append("</h2>\n<table>\n");
                if (options.FramesApp.Length > 0) Row(sb, loc["frames.app"], options.FramesApp);
                Row(sb, loc["frames.avg"], st.AverageFps.ToString("0.0", culture));
                Row(sb, loc["frames.low1"], st.Low1Fps.ToString("0.0", culture));
                Row(sb, loc["frames.low01"], st.Low01Fps.ToString("0.0", culture));
                Row(sb, loc["frames.median"], st.MedianMs.ToString("0.00", culture) + ValueFormatter.Unit(" ms", culture));
                Row(sb, loc["frames.p99"], st.P99Ms.ToString("0.00", culture) + ValueFormatter.Unit(" ms", culture));
                Row(sb, loc["frames.max"], st.MaxMs.ToString("0.0", culture) + ValueFormatter.Unit(" ms", culture));
                Row(sb, loc["frames.stutters"], st.Stutters.ToString(culture));
                Row(sb, loc["frames.count"].Replace("{0}", st.Frames.ToString("N0", culture)).Replace("{1}", ValueFormatter.Duration((long)(st.DurationSeconds * 1000))), "");
                sb.Append("</table>\n<p class=\"muted\">").Append(E(loc["frames.formula"])).Append("</p>\n");
            }
        }

        // ---- charts ----
        var charted = new List<Series>();
        foreach (var role in ChartRoles)
            charted.AddRange(data.Series.Where(s => s.Metric.Role == role && s.S.Any(x => x == SampleStatus.Ok)));
        if (charted.Count > 0)
        {
            sb.Append("<h2>").Append(E(loc["report.charts"])).Append("</h2>\n<p class=\"muted\">").Append(E(loc["report.chart.gapnote"])).Append("</p>\n");
            foreach (var series in charted)
            {
                sb.Append("<h3>").Append(E($"{data.DeviceName(series.Metric.DeviceKey)} — {series.Metric.Name}"))
                  .Append(series.Metric.Unit.Length > 0 ? ", " + E(ValueFormatter.Unit(series.Metric.Unit, culture)) : "").Append("</h3>\n");
                AppendChart(sb, series, range, period, events, loc, culture);
            }
        }

        // ---- aggregates ----
        sb.Append("<h2>").Append(E(loc["report.aggregates"])).Append("</h2>\n<table>\n<tr>");
        foreach (string col in new[] { "device", "metric", "unit" }) sb.Append("<th>").Append(E(loc["report.col." + col])).Append("</th>");
        foreach (string col in new[] { "min", "avg", "max", "coverage" }) sb.Append("<th class=\"num\">").Append(E(loc["report.col." + col])).Append("</th>");
        sb.Append("<th>").Append(E(loc["report.col.source"])).Append("</th></tr>\n");
        var unavailable = new List<Series>();
        foreach (var series in data.Series)
        {
            var stats = Aggregator.Compute(series, range, period);
            if (!stats.HasData)
            {
                unavailable.Add(series);
                continue;
            }
            var m = series.Metric;
            sb.Append("<tr><td>").Append(E(data.DeviceName(m.DeviceKey))).Append("</td><td>").Append(E(m.Name)).Append("</td><td>").Append(E(ValueFormatter.Unit(m.Unit, culture))).Append("</td>");
            sb.Append("<td class=\"num\">").Append(E(ValueFormatter.Number(stats.Min, m.Kind, culture))).Append("</td>");
            sb.Append("<td class=\"num\">").Append(E(ValueFormatter.Number(stats.Avg, m.Kind, culture))).Append("</td>");
            sb.Append("<td class=\"num\">").Append(E(ValueFormatter.Number(stats.Max, m.Kind, culture))).Append("</td>");
            sb.Append("<td class=\"num\">").Append(E((stats.Coverage * 100).ToString("0", culture))).Append(" %</td>");
            sb.Append("<td>").Append(E(m.Source)).Append("</td></tr>\n");
        }
        sb.Append("</table>\n");

        if (unavailable.Count > 0)
        {
            sb.Append("<h3>").Append(E(loc["report.unavailable"])).Append("</h3>\n<table>\n");
            foreach (var group in unavailable.GroupBy(s => (s.Metric.DeviceKey, Status: s.S.Length > 0 ? s.S[^1] : SampleStatus.NotSupported)))
                Row(sb, $"{data.DeviceName(group.Key.DeviceKey)} — {EventText.StatusName(group.Key.Status, loc)}", string.Join(", ", group.Select(s => s.Metric.Name)));
            sb.Append("</table>\n");
        }

        sb.Append("<p class=\"muted\">").Append(E(loc["report.privacy"])).Append("</p>\n</main>\n</body>\n</html>\n");
        return sb.ToString();
    }

    private static void AppendChart(StringBuilder sb, Series series, TimeRange range, int periodMs, List<SessionEvent> events, Localizer loc, CultureInfo culture)
    {
        const int width = 920, height = 170, left = 56, right = 10, top = 10, bottom = 22;
        const int plotW = width - left - right, plotH = height - top - bottom;
        var inv = CultureInfo.InvariantCulture;
        var (xs, ys) = Decimator.MinMax(series.T, series.V, range.FromMs, range.ToMs, plotW / 2, series.MaxGapMs(periodMs));
        var valid = ys.Where(y => !double.IsNaN(y)).ToArray();
        if (valid.Length == 0) return;

        double min = valid.Min(), max = valid.Max();
        if (series.Metric.Unit == Units.Percent) { min = Math.Min(min, 0); max = Math.Max(max, 100); }
        if (max - min < 1e-9) { min -= 1; max += 1; }
        double pad = (max - min) * 0.06;
        if (series.Metric.Unit != Units.Percent) { min -= pad; max += pad; }
        double length = Math.Max(1, range.LengthMs);
        string X(double t) => (left + (t - range.FromMs) / length * plotW).ToString("0.#", inv);
        string Y(double v) => (top + (1 - (v - min) / (max - min)) * plotH).ToString("0.#", inv);

        string label = $"{series.Metric.Name}, {ValueFormatter.Unit(series.Metric.Unit, loc.Culture)}";
        sb.Append("<svg viewBox=\"0 0 ").Append(width).Append(' ').Append(height).Append("\" role=\"img\" aria-label=\"").Append(E(label)).Append("\">\n");
        for (int i = 0; i <= 2; i++)
        {
            double v = min + (max - min) * i / 2.0;
            sb.Append("<line class=\"grid\" x1=\"").Append(left).Append("\" x2=\"").Append(width - right).Append("\" y1=\"").Append(Y(v)).Append("\" y2=\"").Append(Y(v)).Append("\"/>");
            sb.Append("<text x=\"").Append(left - 6).Append("\" y=\"").Append(Y(v)).Append("\" text-anchor=\"end\" dominant-baseline=\"middle\">")
              .Append(E(ValueFormatter.Number(v, series.Metric.Kind, culture))).Append("</text>\n");
        }
        for (int i = 0; i <= 4; i++)
        {
            double t = range.FromMs + length * i / 4.0;
            sb.Append("<text x=\"").Append(X(t)).Append("\" y=\"").Append(height - 6).Append("\" text-anchor=\"").Append(i == 0 ? "start" : i == 4 ? "end" : "middle").Append("\">")
              .Append(E(ValueFormatter.Duration((long)t))).Append("</text>");
        }
        sb.Append('\n');

        foreach (var ev in events)
        {
            string title = E($"{EventText.Title(ev, loc)} ({ValueFormatter.Duration(ev.StartMs)})");
            if (ev.EndMs > ev.StartMs)
            {
                double x1 = left + (ev.StartMs - range.FromMs) / length * plotW;
                double w = Math.Max(2, (ev.EndMs - ev.StartMs) / length * plotW);
                sb.Append("<rect class=\"band\" x=\"").Append(x1.ToString("0.#", inv)).Append("\" y=\"").Append(top).Append("\" width=\"").Append(w.ToString("0.#", inv))
                  .Append("\" height=\"").Append(plotH).Append("\"><title>").Append(title).Append("</title></rect>\n");
            }
            else
            {
                sb.Append("<line class=\"mark\" x1=\"").Append(X(ev.StartMs)).Append("\" x2=\"").Append(X(ev.StartMs)).Append("\" y1=\"").Append(top).Append("\" y2=\"").Append(top + plotH)
                  .Append("\"><title>").Append(title).Append("</title></line>\n");
            }
        }

        // The path restarts after every NaN point, so missing data is a visible break, not a straight line.
        var path = new StringBuilder();
        int run = 0;
        double lastX = 0, lastY = 0;
        void EndRun()
        {
            if (run == 1) sb.Append("<circle class=\"dot\" r=\"1.6\" cx=\"").Append(X(lastX)).Append("\" cy=\"").Append(Y(lastY)).Append("\"/>\n");
            run = 0;
        }
        for (int i = 0; i < xs.Length; i++)
        {
            if (double.IsNaN(ys[i]))
            {
                EndRun();
                continue;
            }
            path.Append(run == 0 ? 'M' : 'L').Append(X(xs[i])).Append(' ').Append(Y(ys[i]));
            run++;
            lastX = xs[i];
            lastY = ys[i];
        }
        EndRun();
        sb.Append("<path class=\"series\" d=\"").Append(path).Append("\"/>\n</svg>\n");
    }

    private static void Row(StringBuilder sb, string name, string value) =>
        sb.Append("<tr><th scope=\"row\">").Append(E(name)).Append("</th><td>").Append(E(value)).Append("</td></tr>\n");

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? "");
}
