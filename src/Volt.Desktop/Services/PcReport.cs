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
/// One self-contained HTML file about the PC for forums and support. What is wrong comes first, in a few lines; the full
/// configuration is folded away at the end. No serial numbers, names or paths.
/// </summary>
public static class PcReport
{
    public static async Task<string> BuildAsync(MainViewModel main)
    {
        var services = main.Services;
        var culture = Loc.Instance.Localizer.Culture;
        var sections = new List<InfoSection>();

        // Configuration: the same sections as the System page. Printers say nothing about faults, but often whose they are.
        var configuration = (await Task.Run(main.SystemPage.BuildSections)).ToList();
        string printer = Loc.Instance.Localizer.Has("device.cat.Printer") ? Loc.T("device.cat.Printer") : "Printer";
        foreach (var s in configuration) s.Rows.RemoveAll(row => row.Name == printer);
        string[] bluetooth = await Task.Run(PrivateData.BluetoothNames);

        // Health check.
        var health = new InfoSection(Loc.T("nav.health"), "");
        var snapshot = await Task.Run(services.SnapshotNow);
        var items = await Task.Run(() =>
        {
            List<DriverEntry>? drivers = null;
            try { drivers = DriverInventory.Read(); } catch (Exception) { }
            return HealthCheck.Run(snapshot, drivers);
        });
        var rows = items.OrderBy(i => i.Level switch { HealthLevel.Problem => 0, HealthLevel.Warning => 1, HealthLevel.Info => 2, HealthLevel.Ok => 3, _ => 4 }).Select(i => new HealthRow(i)).ToList();
        foreach (var row in rows)
            health.Add($"{row.Symbol} {row.Title}", string.Join(" ", new[] { row.Detail, row.Advice }.Where(s => s.Length > 0)) is { Length: > 0 } d ? d : row.LevelText);

        // The first thing a helper wants to know.
        var list = await Task.Run(() => CrashAnalyzer.Read());
        var first = new InfoSection(Loc.T("report.pc.main"), "");
        first.Add(Loc.T("report.pc.pc"), string.Join(" · ", new[] { snapshot.Cpu.Name }.Concat(snapshot.Gpus.Select(g => g.Name)).Append(Core.Localization.ValueFormatter.Bytes(snapshot.RamTotalBytes, culture)).Append(snapshot.Board.Product).Where(s => s.Trim().Length > 0)));
        foreach (var suspect in await Task.Run(() => main.Crashes.Investigate(list)))
            first.Add($"{suspect.Label}: {suspect.Title}", string.Join(" ", suspect.Evidence.Select(e => e.Text)));
        foreach (var row in rows.Where(r => r.Item.Level is HealthLevel.Problem or HealthLevel.Warning)) first.Add($"{row.Symbol} {row.Title}", row.Detail is { Length: > 0 } d ? d : row.LevelText);
        int stops = await Task.Run(() => StopHistory.Read().Stops.Count(s => s.Kind != "wake"));
        if (list.Count + stops > 0) first.Add(Loc.T("nav.crashes"), Loc.F("report.pc.crashes", list.Count, stops));
        if (first.Rows.Count == 1) first.Add(Loc.T("nav.health"), Loc.T("report.pc.nothing"));
        sections.Add(first);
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
        if (list.Count == 0) crashes.Add(Loc.T("nav.crashes"), await Task.Run(CrashAnalyzer.LogBegins) is { } from && from > DateTime.UtcNow.AddDays(-360) ? Loc.F("report.pc.noCrashes", from.ToLocalTime().ToString("d", culture)) : Loc.T("crash.none"));
        foreach (var c in list.Take(20))
            crashes.Add(c.TimeUtc.ToLocalTime().ToString("g", culture), $"{c.Code} {CrashAnalyzer.Name(c.BugCheck)} — {Loc.T("crash.driver")}: {(c.ProbableDriver is { } driver ? CrashRow.Named(driver) : null) ?? (c.Source == "dump" ? Loc.T("crash.noDriver") : Loc.T("crash.noDump"))}");
        sections.Add(crashes);

        // Program crashes.
        var (groups, appsSince) = await Task.Run(() => (AppCrashes.Group(AppCrashes.Read(30)), AppCrashes.Since(30)));
        string appsTitle = CrashesViewModel.TitleOf(appsSince).TrimEnd(':');
        var apps = new InfoSection(appsTitle, "");
        if (groups.Count == 0) apps.Add(appsTitle, Loc.T("appcrash.none"));
        foreach (var g in groups.Take(15))
            apps.Add(Loc.F("appcrash.row", g.App, g.Module, g.Count), Loc.F("appcrash.last", g.LastUtc.ToLocalTime().ToString("g", culture)) + " · " + CrashesViewModel.MeaningOf(g));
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
                s.Add(x.StartedUtc.ToLocalTime().ToString("g", culture), $"{Game(x.Id)} · {Core.Localization.ValueFormatter.Duration(x.DurationMs)} · {Loc.F("report.eventsCount", x.EventCount)}");
            sections.Add(s);
        }

        // Changes made through Volt.
        var journal = main.Optimization.Journal.Entries;
        var changes = new InfoSection(Loc.T("report.voltChanges"), "");
        if (journal.Count == 0) changes.Add(Loc.T("nav.optimization"), Loc.T("report.noChanges"));
        foreach (var e in journal)
        {
            var row = main.Optimization.Rows.FirstOrDefault(r => r.Tweak.Id == e.Id);
            changes.Add(e.AppliedUtc.ToLocalTime().ToString("g", culture), row?.Title ?? (e.Id == "pagefile" ? Loc.T("opt.tab.pagefile") : e.Id));
        }
        sections.Add(changes);

        return Html(sections, configuration.Where(s => s.Rows.Count > 0).ToList(), bluetooth);

        // The name of a recording is what the user has typed; the program tells enough.
        string Game(long id) => services.Database.FramesApp(id) is { Length: > 0 } app ? app : "—";
    }

    internal static string Html(List<InfoSection> sections, List<InfoSection> configuration, string[] bluetooth)
    {
        string E(string s) => WebUtility.HtmlEncode(PrivateData.Clean(PrivateData.Clean(s, bluetooth)));
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"").Append(E(Loc.Instance.Language)).Append("\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>Volt — ").Append(E(Loc.T("report.pc.title"))).Append("</title><style>")
          .Append(":root{color-scheme:light dark}body{font:14px/1.5 \"Segoe UI\",system-ui,sans-serif;max-width:1000px;margin:24px auto;padding:0 16px}")
          .Append("h2,summary{font-size:1.3em;font-weight:600;border-bottom:1px solid #8888;padding-bottom:4px;margin:28px 0 0}summary{cursor:pointer;margin-top:12px;font-size:1.1em}table{border-collapse:collapse;width:100%}")
          .Append("th,td{text-align:left;vertical-align:top;padding:3px 8px;border-bottom:1px solid #8884;overflow-wrap:anywhere}th{width:32%;font-weight:600;opacity:.85}.first{border:1px solid #8886;border-radius:10px;padding:4px 16px 12px;font-size:15px}.first h2{margin-top:8px}")
          .Append("</style></head><body><h1>Volt — ").Append(E(Loc.T("report.pc.title"))).Append("</h1><p>")
          .Append(E(Loc.F("report.pc.created", DateTime.Now.ToString("f", Loc.Instance.Localizer.Culture), AppServices.AppVersion))).Append("</p>");
        void Table(InfoSection s)
        {
            sb.Append("<table>");
            foreach (var r in s.Rows.Where(r => !r.Private)) sb.Append("<tr><th>").Append(E(r.ReportLabel)).Append("</th><td>").Append(E(r.Value)).Append("</td></tr>");
            sb.Append("</table>");
        }
        for (int i = 0; i < sections.Count; i++)
        {
            sb.Append(i == 0 ? "<div class=\"first\"><h2>" : "<h2>").Append(E(sections[i].Title)).Append("</h2>");
            Table(sections[i]);
            if (i == 0) sb.Append("</div>");
        }
        sb.Append("<h2>").Append(E(Loc.T("report.pc.details"))).Append("</h2>");
        foreach (var s in configuration)
        {
            sb.Append("<details><summary>").Append(E(s.Title)).Append("</summary>");
            Table(s);
            sb.Append("</details>");
        }
        sb.Append("<p>").Append(E(Loc.T("report.privacy"))).Append("</p></body></html>");
        return sb.ToString();
    }
}
