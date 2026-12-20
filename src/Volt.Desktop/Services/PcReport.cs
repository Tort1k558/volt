using System.Globalization;
using System.Net;
using System.Text;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Crashes;
using Volt.Windows.Inventory;

namespace Volt.Desktop.Services;

/// <summary>
/// One self-contained HTML file about the PC for forums and support: configuration, health check, disks, blue screens,
/// the latest benchmark, recent recordings and changes made through Volt. No serial numbers, names or paths.
/// </summary>
public static class PcReport
{
    public static async Task<string> BuildAsync(MainViewModel main)
    {
        var services = main.Services;
        var culture = Loc.Instance.Localizer.Culture;
        var sections = new List<InfoSection>();

        // Configuration: the same sections as the System page.
        sections.AddRange((await Task.Run(main.SystemPage.BuildSections)).Where(s => s.Rows.Count > 0));

        // Health check.
        var health = new InfoSection(Loc.T("nav.health"), "");
        var diskHealth = new List<(string, int)>();
        var live = services.Hub.IsOpen ? services.Hub.Live.Snapshot() : [];
        for (int i = 0; i < services.Hub.Metrics.Count && i < live.Length; i++)
            if (services.Hub.Metrics[i].Role == MetricRole.DiskHealth && live[i].Status == SampleStatus.Ok)
                diskHealth.Add((services.Hub.Devices.FirstOrDefault(d => d.Key == services.Hub.Metrics[i].DeviceKey)?.Name ?? "", (int)live[i].Value));
        var snapshot = services.Snapshot();
        var items = await Task.Run(() =>
        {
            List<DriverEntry>? drivers = null;
            try { drivers = DriverInventory.Read(); } catch (Exception) { }
            return HealthCheck.Run(snapshot, drivers, diskHealth);
        });
        foreach (var row in items.OrderByDescending(i => i.Level).Select(i => new HealthRow(i)))
            health.Add($"{row.Symbol} {row.Title}", string.Join(" ", new[] { row.Detail, row.Advice }.Where(s => s.Length > 0)) is { Length: > 0 } d ? d : row.LevelText);
        sections.Add(health);

        // Disks.
        var disks = new InfoSection(Loc.T("nav.disks"), "");
        foreach (var d in await Task.Run(DiskDetails.Read))
        {
            var card = new DiskCard(d, services.Elevated);
            var parts = new List<string> { card.Subtitle, card.Health };
            parts.AddRange(card.Rows.Select(r => $"{r.Name}: {r.Value}"));
            if (services.Elevated)
            {
                try
                {
                    var s = await Task.Run(() => DriveSelfTest.Read(d));
                    if (s.LastResultCode is not null)
                        parts.Add(Loc.F("selftest.last", Loc.T("selftest.result." + s.LastResult), s.LastKind is { } k ? Loc.T("selftest.kind." + k) : "—", s.LastPowerOnHours?.ToString("N0", culture) ?? "—"));
                }
                catch (Exception) { }
            }
            parts.AddRange(card.Problems.Select(p => "⚠ " + p));
            disks.Add(d.Model, string.Join(" · ", parts.Where(p => p.Length > 0)));
        }
        sections.Add(disks);

        // Blue screens.
        var crashes = new InfoSection(Loc.T("nav.crashes"), "");
        var list = await Task.Run(() => CrashAnalyzer.Read());
        if (list.Count == 0) crashes.Add(Loc.T("nav.crashes"), Loc.T("crash.none"));
        foreach (var c in list.Take(20))
            crashes.Add(c.TimeUtc.ToLocalTime().ToString("g", culture), $"{c.Code} {CrashAnalyzer.Name(c.BugCheck)} — {Loc.T("crash.driver")}: {c.ProbableDriver ?? (c.Source == "dump" ? Loc.T("crash.noDriver") : Loc.T("crash.noDump"))}");
        sections.Add(crashes);

        // Program crashes.
        var apps = new InfoSection(Loc.T("appcrash.title").TrimEnd(':'), "");
        var groups = await Task.Run(() => AppCrashes.Group(AppCrashes.Read(30)));
        if (groups.Count == 0) apps.Add(Loc.T("appcrash.title").TrimEnd(':'), Loc.T("appcrash.none"));
        foreach (var g in groups.Take(15))
            apps.Add(Loc.F("appcrash.row", g.App, g.Module, g.Count), Loc.F("appcrash.last", g.LastUtc.ToLocalTime().ToString("g", culture)) + " · " + Loc.T("appcrash.kind." + g.ModuleKind));
        sections.Add(apps);

        // Latest benchmark.
        var bench = services.Database.ListRuns(BenchmarkViewModel.RunKind).FirstOrDefault();
        if (bench is not null)
        {
            var b = new InfoSection(Loc.T("nav.benchmark"), "");
            b.Add(bench.StartedUtc.ToLocalTime().ToString("g", culture), bench.Summary);
            sections.Add(b);
        }

        // Recent recordings.
        var sessions = services.Database.ListSessions().Take(10).ToList();
        if (sessions.Count > 0)
        {
            var s = new InfoSection(Loc.T("nav.sessions"), "");
            foreach (var x in sessions)
                s.Add(x.StartedUtc.ToLocalTime().ToString("g", culture), $"{x.Name} · {Core.Localization.ValueFormatter.Duration(x.DurationMs)} · {Loc.F("report.eventsCount", x.EventCount)}");
            sections.Add(s);
        }

        // Changes made through Volt.
        var journal = main.Optimization.Journal.Entries;
        var changes = new InfoSection(Loc.T("report.voltChanges"), "");
        if (journal.Count == 0) changes.Add(Loc.T("nav.optimization"), Loc.T("report.noChanges"));
        foreach (var e in journal)
        {
            var row = main.Optimization.Rows.Concat(main.Optimization.ServiceRows).FirstOrDefault(r => r.Tweak.Id == e.Id);
            changes.Add(e.AppliedUtc.ToLocalTime().ToString("g", culture), row?.Title ?? (e.Id == "pagefile" ? Loc.T("opt.tab.pagefile") : e.Id));
        }
        sections.Add(changes);

        return Html(sections);
    }

    private static string Html(List<InfoSection> sections)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"").Append(E(Loc.Instance.Language)).Append("\"><head><meta charset=\"utf-8\"><title>Volt — ").Append(E(Loc.T("report.pc.title"))).Append("</title><style>")
          .Append(":root{color-scheme:light dark}body{font:14px/1.5 \"Segoe UI\",system-ui,sans-serif;max-width:1000px;margin:24px auto;padding:0 16px}")
          .Append("h2{border-bottom:1px solid #8888;padding-bottom:4px;margin-top:28px}table{border-collapse:collapse;width:100%}")
          .Append("th,td{text-align:left;vertical-align:top;padding:3px 8px;border-bottom:1px solid #8884}th{width:32%;font-weight:600;opacity:.85}nav a{margin-right:12px}")
          .Append("</style></head><body><h1>Volt — ").Append(E(Loc.T("report.pc.title"))).Append("</h1><p>")
          .Append(E(Loc.F("report.pc.created", DateTime.Now.ToString("f", Loc.Instance.Localizer.Culture), AppServices.AppVersion))).Append("</p><nav>");
        for (int i = 0; i < sections.Count; i++) sb.Append("<a href=\"#s").Append(i).Append("\">").Append(E(sections[i].Title)).Append("</a>");
        sb.Append("</nav>");
        for (int i = 0; i < sections.Count; i++)
        {
            sb.Append("<h2 id=\"s").Append(i).Append("\">").Append(E(sections[i].Title)).Append("</h2><table>");
            foreach (var r in sections[i].Rows) sb.Append("<tr><th>").Append(E(r.ReportLabel)).Append("</th><td>").Append(E(r.Value)).Append("</td></tr>");
            sb.Append("</table>");
        }
        sb.Append("<p>").Append(E(Loc.T("report.privacy"))).Append("</p></body></html>");
        return sb.ToString();
    }
}
