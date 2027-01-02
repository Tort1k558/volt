using System.IO;
using System.Net;
using System.Text;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Crashes;
using Volt.Windows.Inventory;

namespace Volt.Desktop.Services;

/// <summary>What the report says, before it becomes a page.</summary>
internal sealed class ReportContent
{
    /// <param name="Advice">What Volt would do about it.</param>
    public sealed record Finding(string Title, string Detail, string Advice = "");
    /// <param name="Notes">Judgements below the value: "✓ Healthy", "⚠ Runs at 2133 MT/s, made for 3600".</param>
    public sealed record Part(string Name, string Value, IReadOnlyList<string> Notes);

    public string Created { get; init; } = "";
    /// <summary>The worst first; empty = nothing found.</summary>
    public List<Finding> Wrong { get; } = [];
    /// <summary>What could not be looked at. Without it "nothing wrong" would promise too much.</summary>
    public List<string> Unchecked { get; } = [];
    public List<Part> Pc { get; } = [];
    public List<InfoRow> Lately { get; } = [];
    /// <summary>Crashes of Windows and of programs; only what has happened.</summary>
    public List<InfoSection> Happened { get; } = [];
    /// <summary>Folded away at the end.</summary>
    public List<InfoSection> Details { get; } = [];
}

/// <summary>
/// One self-contained HTML file about the PC for forums and support. It answers what helpers ask first, in this order: what is wrong,
/// what PC it is, how hot it gets, what has changed lately, what has crashed. The rest is folded away. No serial numbers, names or paths.
/// </summary>
public static class PcReport
{
    private const int LatelyDays = 30, LatelyRows = 8, UncheckedNames = 4;

    public static async Task<string> BuildAsync(MainViewModel main)
    {
        var services = main.Services;
        var culture = Loc.Instance.Localizer.Culture;
        var content = new ReportContent { Created = Loc.F("report.pc.created", DateTime.Now.ToString("f", culture), AppServices.AppVersion) };

        // Configuration: the same sections as the System page. Printers say nothing about faults, but often whose they are.
        var (configuration, parts) = await main.SystemPage.ForReportAsync();
        string printer = Loc.Instance.Localizer.Has("device.cat.Printer") ? Loc.T("device.cat.Printer") : "Printer";
        foreach (var s in configuration) s.Rows.RemoveAll(row => row.Name == printer || row.Private);
        string[] bluetooth = await Task.Run(PrivateData.BluetoothNames);

        // Health check.
        var snapshot = await Task.Run(services.SnapshotNow);
        // The heat of processor and graphics card is told below with its course over the last minutes, and not a second time as a finding.
        List<HealthItem> more = main.SensorsReady ? services.Findings.HotDrives() : [];
        HealthItem[] unread = services.KernelDriverAvailable ? [] : [new("temperature", AppServices.Arm ? "temp.arm" : "temp.unavailable", HealthLevel.NotChecked)];
        // As on Home: temperatures nobody could look at yet are not good ones.
        if (!main.SensorsReady) more.Add(new("temperature", "failed", HealthLevel.NotChecked, HealthCheck.Named("heat")));
        var items = await Task.Run(() => HealthCheck.Run(snapshot, extra: unread.Concat(more)));
        var rows = items.Select(i => new HealthRow(i)).ToList();

        // What is wrong.
        var list = await Task.Run(() => CrashAnalyzer.Read());
        foreach (var suspect in await Task.Run(() => main.Crashes.Investigate(list)))
            content.Wrong.Add(new($"{suspect.Label}: {suspect.Title}", string.Join(" ", suspect.Evidence.Select(e => e.Text))));
        var heat = await main.Trouble.MeasureHeatAsync();
        if (heat.Verdict is "hot" or "limit" or "restHot") content.Wrong.Add(new("⚠ " + Loc.F("trouble.heat." + heat.Verdict, $"{heat.CpuLimit:0}"), TroubleViewModel.Measured(heat)));
        foreach (var row in rows.Where(r => r.IsWarning)) content.Wrong.Add(new($"{row.Symbol} {row.Title}", row.Detail, row.Advice));
        content.Unchecked.AddRange(rows.Where(r => r.Item.Level == HealthLevel.NotChecked).Select(r => r.Title));

        // The PC.
        content.Pc.AddRange(Parts(configuration.FirstOrDefault(s => s.Key == "summary"), parts, snapshot));
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            content.Pc.Add(new($"{Loc.T("system.volume")} {drive.Name.TrimEnd('\\')}", $"{ValueFormatter.Bytes(drive.AvailableFreeSpace, culture)} {Loc.T("system.free")} / {ValueFormatter.Bytes(drive.TotalSize, culture)}", []));
        }
        catch (IOException) { /* the rest is there */ }
        content.Pc.Add(new(Loc.T("report.pc.heat"), double.IsNaN(heat.Cpu) && double.IsNaN(heat.Gpu) ? Loc.T(AppServices.AccessKey("trouble.heat.partly.cpu", AppServices.Arm)) : TroubleViewModel.Measured(heat), []));
        int stops = await Task.Run(() => StopHistory.Read().Stops.Count(s => s.Kind != "wake"));
        var from = list.Count + stops == 0 ? await Task.Run(CrashAnalyzer.LogBegins) : null;
        content.Pc.Add(new(Loc.T("nav.crashes"), CrashLine(list.Count, stops, from), []));

        content.Lately.AddRange(Recent(configuration.FirstOrDefault(s => s.Key == "history"), DateTime.Now));

        // Blue screens.
        var crashes = new InfoSection(Loc.T("nav.crashes"), "");
        foreach (var c in list.Take(20))
            crashes.Add(c.TimeUtc.ToLocalTime().ToString("g", culture), $"{c.Code} {CrashAnalyzer.Name(c.BugCheck)} — {Loc.T("crash.driver")}: {(c.ProbableDriver is { } driver ? CrashRow.Named(driver) : null) ?? (c.Source == "dump" ? Loc.T("crash.noDriver") : Loc.T("crash.noDump"))}");
        content.Happened.Add(crashes);

        // Program crashes.
        var (groups, appsSince) = await Task.Run(() => (AppCrashes.Group(AppCrashes.Read(30).Concat(AppCrashes.Starts(30))), AppCrashes.Since(30)));
        var apps = new InfoSection(CrashesViewModel.TitleOf(appsSince).TrimEnd(':'), "");
        foreach (var g in groups.Take(15))
            apps.Add(CrashesViewModel.RowOf(g, g.App), Loc.F("appcrash.last", g.LastUtc.ToLocalTime().ToString("g", culture)) + " · " + CrashesViewModel.MeaningOf(g));
        content.Happened.Add(apps);

        // Every check, also those that found nothing.
        var health = new InfoSection(Loc.T("nav.health"), "");
        foreach (var row in rows)
            health.Add($"{row.Symbol} {row.Title}", string.Join(" ", new[] { row.Detail, row.Advice }.Where(s => s.Length > 0)) is { Length: > 0 } d ? d : row.LevelText);
        content.Details.Add(health);

        // Where the values come from, and why some are missing. It stood on Home, where nobody knew what to do with it.
        var sources = new InfoSection(Loc.T("overview.sources"), "");
        foreach (var s in services.Hub.SourceStatuses)
            sources.Add($"{(s.Health == Volt.Core.Sampling.SourceHealth.Ok ? "✓" : "⚠")} {s.Name}", s.DetailKey is null ? "—" : Loc.Instance.Localizer.Format(s.DetailKey, s.Detail));
        content.Details.Add(sources);

        // Disks.
        var disks = new InfoSection(Loc.T("nav.disks"), "");
        foreach (var d in await Task.Run(DiskDetails.Read))
        {
            var card = new DiskCard(d, services.Elevated);
            var told = new List<string> { card.Subtitle, card.Health };
            told.AddRange(card.Rows.Select(r => $"{r.Name}: {r.Value}"));
            if (services.Elevated)
            {
                try
                {
                    var s = await Task.Run(() => DriveSelfTest.Read(d));
                    if (s.LastResultCode is not null)
                        told.Add(Loc.F("selftest.last", Loc.T("selftest.result." + s.LastResult), s.LastKind is { } k ? Loc.T("selftest.kind." + k) : "—", s.LastPowerOnHours?.ToString("N0", culture) ?? "—"));
                }
                catch (Exception) { }
            }
            told.AddRange(card.Problems.Select(p => "⚠ " + p));
            told.AddRange(card.Unread);
            disks.Add(d.Model, string.Join(" · ", told.Where(p => p.Length > 0)));
        }
        content.Details.Add(disks);

        // Latest benchmark.
        if (services.Database.ListRuns(BenchmarkViewModel.RunKind).FirstOrDefault() is { } bench)
        {
            var b = new InfoSection(Loc.T("nav.benchmark"), "");
            b.Add(bench.StartedUtc.ToLocalTime().ToString("g", culture), bench.Summary);
            content.Details.Add(b);
        }

        // Recent recordings.
        var recordings = new InfoSection(Loc.T("nav.sessions"), "");
        foreach (var x in services.Database.ListSessions().Take(10).ToList())
            recordings.Add(x.StartedUtc.ToLocalTime().ToString("g", culture), $"{Game(x.Id)} · {ValueFormatter.Duration(x.DurationMs)} · {Loc.F("report.eventsCount", x.EventCount)}");
        content.Details.Add(recordings);

        // Changes made through Volt.
        var journal = main.Optimization.Journal.Entries;
        var changes = new InfoSection(Loc.T("report.voltChanges"), "");
        if (journal.Count == 0) changes.Add(Loc.T("nav.optimization"), Loc.T("report.noChanges"));
        foreach (var e in journal)
        {
            var row = main.Optimization.Rows.FirstOrDefault(r => r.Tweak.Parts.Any(p => p.Id == e.Id));
            changes.Add(e.AppliedUtc.ToLocalTime().ToString("g", culture), (row?.Tweak.Parts.Count > 1 ? Loc.T("opt.half." + e.Id) : row?.Title) ?? (e.Id == "pagefile" ? Loc.T("opt.tab.pagefile") : e.Id));
        }
        content.Details.Add(changes);
        // The summary already stands at the top.
        content.Details.AddRange(configuration.Where(s => s.Key != "summary"));

        return Html(content, s => PrivateData.Clean(PrivateData.Clean(s, bluetooth)));

        // The name of a recording is what the user has typed; the program tells enough.
        string Game(long id) => services.Database.FramesApp(id) is { Length: > 0 } app ? app : "—";
    }

    /// <param name="from">Where the log of Windows begins; null when it cannot be read, and then nobody knows.</param>
    internal static string CrashLine(int blueScreens, int stops, DateTime? from) => blueScreens + stops > 0 ? Loc.F("report.pc.crashes", blueScreens, stops)
        : from is not { } since ? Loc.T("crash.a.unread")
        : since > DateTime.UtcNow.AddDays(-360) ? Loc.F("report.pc.noCrashes", since.ToLocalTime().ToString("d", Loc.Instance.Localizer.Culture)) : Loc.T("crash.none");

    /// <summary>One line for each part, with what a helper would ask for next: the BIOS of the board, the driver of the card.</summary>
    internal static IEnumerable<ReportContent.Part> Parts(InfoSection? summary, List<HealthItem> findings, ConfigSnapshot snapshot)
    {
        foreach (var row in summary?.Rows ?? [])
        {
            string value = row.Value;
            if (row.Target == "board" && snapshot.Board.BiosVersion.Length > 0)
                value += $" · BIOS {snapshot.Board.BiosVersion}" + (snapshot.Board.BiosDate.Length > 0 ? $" ({snapshot.Board.BiosDate})" : "");
            if (row.Target == "gpu" && snapshot.Gpus.FirstOrDefault(g => row.Part == "gpu:" + g.Name) is { DriverVersion.Length: > 0 } card)
                value += $" · {Loc.T("system.driver")} {card.DriverVersion}" + (DriverDates.OfWindows(card.DriverDate) || card.DriverDate.Length == 0 ? "" : $" ({card.DriverDate})");
            yield return new(row.Name, value, PartNotes.For(row.Part, findings).Select(n => $"{HealthRow.SymbolOf(n.Level)} {n.Text}").ToList());
        }
    }

    /// <summary>"What have you changed?" is the second question of every helper.</summary>
    internal static List<InfoRow> Recent(InfoSection? history, DateTime now)
    {
        var all = (history?.Rows ?? []).Where(r => !r.Private && r.At is { } at && at > now.AddDays(-LatelyDays)).OrderByDescending(r => r.At).ToList();
        return all.Count <= LatelyRows ? all : [.. all.Take(LatelyRows), new InfoRow("…", Loc.F("report.pc.more", all.Count - LatelyRows))];
    }

    internal static string Html(ReportContent content, Func<string, string> clean)
    {
        string E(string s) => WebUtility.HtmlEncode(clean(s));
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"").Append(E(Loc.Instance.Language)).Append("\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>Volt — ").Append(E(Loc.T("report.pc.title"))).Append("</title><style>")
          .Append(":root{color-scheme:light dark}body{font:15px/1.5 \"Segoe UI\",system-ui,sans-serif;max-width:900px;margin:24px auto;padding:0 16px;overflow-wrap:anywhere}h1{font-size:1.5em;margin:0}h1+p{margin:0 0 16px;opacity:.7}")
          .Append("h2,summary{font-size:1.2em;font-weight:600;margin:24px 0 4px}summary{cursor:pointer;font-size:1em;margin:0;padding:8px 0;border-bottom:1px solid #8884}table{border-collapse:collapse;width:100%}")
          .Append("th,td{text-align:left;vertical-align:top;padding:4px 8px 4px 0;border-bottom:1px solid #8884}th{width:28%;font-weight:600}td small{display:block;font-size:.93em;opacity:.85}")
          .Append(".wrong{border:1px solid #c60;border-radius:10px;padding:4px 16px 12px}.fine{border-color:#2a4}.wrong h2{margin-top:8px}.wrong p{margin:0}.wrong b{display:block;margin-top:10px}.advice{opacity:.8}.open{margin-top:12px!important;font-size:.93em;opacity:.75}")
          // On a phone two columns leave no room for either.
          .Append("@media(max-width:600px){body{margin:12px auto}th,td{display:block;width:auto;border:0;padding:0}th{padding-top:8px}td{padding-bottom:8px;border-bottom:1px solid #8884}}")
          .Append("</style></head><body><h1>Volt — ").Append(E(Loc.T("report.pc.title"))).Append("</h1><p>").Append(E(content.Created)).Append("</p>");

        sb.Append(content.Wrong.Count > 0 ? "<div class=\"wrong\"><h2>" : "<div class=\"wrong fine\"><h2>").Append(E(Loc.T("report.pc.main"))).Append("</h2>");
        if (content.Wrong.Count == 0) sb.Append("<p>").Append(E(Loc.T("report.pc.nothing"))).Append("</p>");
        foreach (var f in content.Wrong)
        {
            sb.Append("<b>").Append(E(f.Title)).Append("</b>");
            if (f.Detail.Length > 0) sb.Append("<p>").Append(E(f.Detail)).Append("</p>");
            if (f.Advice.Length > 0) sb.Append("<p class=\"advice\">→ ").Append(E(f.Advice)).Append("</p>");
        }
        if (content.Unchecked.Count > 0)
        {
            var names = content.Unchecked.Take(UncheckedNames).ToList();
            if (content.Unchecked.Count > UncheckedNames) names.Add(Loc.F("report.pc.more", content.Unchecked.Count - UncheckedNames));
            sb.Append("<p class=\"open\">").Append(E(Loc.F("report.pc.unchecked", string.Join("; ", names)))).Append("</p>");
        }
        sb.Append("</div><h2>").Append(E(Loc.T("report.pc.pc"))).Append("</h2><table>");
        foreach (var p in content.Pc)
        {
            sb.Append("<tr><th>").Append(E(p.Name)).Append("</th><td>").Append(E(p.Value));
            foreach (string note in p.Notes) sb.Append("<small>").Append(E(note)).Append("</small>");
            sb.Append("</td></tr>");
        }
        sb.Append("</table>");

        void Table(IEnumerable<InfoRow> rows)
        {
            sb.Append("<table>");
            foreach (var r in rows.Where(r => !r.Private)) sb.Append("<tr><th>").Append(E(r.ReportLabel)).Append("</th><td>").Append(E(r.Value)).Append("</td></tr>");
            sb.Append("</table>");
        }
        if (content.Lately.Count > 0)
        {
            sb.Append("<h2>").Append(E(Loc.T("report.pc.lately"))).Append("</h2>");
            Table(content.Lately);
        }
        foreach (var s in content.Happened.Where(s => s.Rows.Count > 0))
        {
            sb.Append("<h2>").Append(E(s.Title)).Append("</h2>");
            Table(s.Rows);
        }
        sb.Append("<h2>").Append(E(Loc.T("report.pc.details"))).Append("</h2>");
        foreach (var s in content.Details.Where(s => s.Rows.Any(r => !r.Private)))
        {
            sb.Append("<details><summary>").Append(E(s.Title)).Append("</summary>");
            Table(s.Rows);
            sb.Append("</details>");
        }
        return sb.Append("<p>").Append(E(Loc.T("report.privacy"))).Append("</p></body></html>").ToString();
    }
}
