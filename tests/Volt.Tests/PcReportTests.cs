using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>Whoever helps on a forum has a minute: what is wrong, which PC, how hot, what has changed. In this order.</summary>
public class PcReportTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 18, 0, 0);

    private static ConfigSnapshot Snapshot() => new()
    {
        Board = new() { Manufacturer = "ASUS", Product = "TUF B550-PLUS", BiosVersion = "2803", BiosDate = "2024-04-27" },
        Gpus = [new() { Name = "NVIDIA GeForce RTX 3070", DriverVersion = "32.0.15.6094", DriverDate = "2024-08-14", DedicatedMemoryBytes = 8L << 30 }],
        RamModules = [new() { Slot = "DIMM 0", Bank = "P0 CHANNEL A", PartNumber = "F4-3600C16-8GVKC", CapacityBytes = 8L << 30, ConfiguredSpeed = 2133 }, new() { Slot = "DIMM 0", Bank = "P0 CHANNEL B", PartNumber = "F4-3600C16-8GVKC", CapacityBytes = 8L << 30, ConfiguredSpeed = 2133 }],
    };

    private static ReportContent Sick()
    {
        var snapshot = Snapshot();
        var summary = new InfoSection("Summary", "", "summary");
        summary.Link("os", "Windows", "Windows 11 Pro 25H2 (26200.7462)", "os");
        summary.Link("cpu", "Processor", "AMD Ryzen 7 5800X 8-Core Processor — 8 cores, 16 threads");
        summary.Link("board", "Motherboard", "ASUS TUF B550-PLUS");
        summary.Link("ram", "Memory", "16 GB (8 GB + 8 GB, 2133 MT/s)", "ram");
        summary.Link("gpu", "Graphics", "NVIDIA GeForce RTX 3070, 8 GB", "gpu:NVIDIA GeForce RTX 3070");
        summary.Link("storage", "Disk", "WDC WD20EZBX, 2 TB SATA HDD", "disk:0");
        var findings = new List<HealthItem> { new("storage", "disk.failing", HealthLevel.Problem, "WDC WD20EZBX") { Subject = "disk:0" }, new("graphics", "pcie.ok", HealthLevel.Ok, "NVIDIA GeForce RTX 3070", "PCIe 4.0 x16") };
        HealthCheck.Memory(snapshot, findings);
        var history = new InfoSection("History", "", "history");
        for (int i = 0; i < 12; i++) history.Rows.Add(new InfoRow($"{Now.AddDays(-i):yyyy-MM-dd} · Driver {i}", $"1.{i} → 1.{i + 1}") { At = Now.AddDays(-i) });
        history.Rows.Add(new InfoRow("Driver: Headphones of Anna", "removed: 1.0") { At = Now, Private = true });
        history.Rows.Add(new InfoRow("BIOS long ago", "1 → 2") { At = Now.AddDays(-90) });

        var c = new ReportContent { Created = "Created today" };
        foreach (var row in findings.Where(f => f.Level is HealthLevel.Problem or HealthLevel.Warning).Select(f => new HealthRow(f))) c.Wrong.Add(new($"{row.Symbol} {row.Title}", row.Detail, row.Advice));
        c.Unchecked.AddRange(["First", "Second", "Third", "Fourth", "Fifth", "Sixth"]);
        c.Pc.AddRange(PcReport.Parts(summary, findings, snapshot));
        c.Pc.Add(new(Loc.T("report.pc.heat"), "89 °C", []));
        c.Lately.AddRange(PcReport.Recent(history, Now));
        var programs = new InfoSection("Program crashes", "");
        programs.Add("game.exe", "yesterday, on ANNA-PC");
        c.Happened.AddRange([new InfoSection("Blue screens", ""), programs]);
        c.Details.Add(history);
        return c;
    }

    private static string Page(ReportContent c) => PcReport.Html(c, s => PrivateData.Clean(s, "anna", "ANNA-PC"));

    [Fact]
    public void The_answers_stand_in_the_order_in_which_helpers_ask()
    {
        string html = Page(Sick());
        // A picture of it is made on a server when somebody asks for one.
        if (Environment.GetEnvironmentVariable("VOLT_REPORT_SAMPLE") is { Length: > 0 } sample) File.WriteAllText(sample, html);
        int[] at = [.. new[] { "WDC WD20EZBX", "report.pc.pc", "2803", "32.0.15.6094", "report.pc.heat", "report.pc.lately", "game.exe", "<details>" }
            .Select(t => html.IndexOf(t.StartsWith("report.", StringComparison.Ordinal) ? $">{System.Net.WebUtility.HtmlEncode(Loc.T(t))}<" : t, StringComparison.Ordinal))];
        Assert.DoesNotContain(-1, at);
        Assert.Equal(at.Order(), at);
        Assert.DoesNotContain("Blue screens", html); // nothing happened there, so it takes no room
        Assert.Contains(System.Net.WebUtility.HtmlEncode(Loc.T("health.disk.failing.advice")), html); // and what to do about it
    }

    /// <summary>Everything before the folded part has to fit on a few screens of a phone.</summary>
    [Fact]
    public void What_is_read_first_is_short()
    {
        string html = Page(Sick());
        string first = html[html.IndexOf("<body>", StringComparison.Ordinal)..html.IndexOf("<details>", StringComparison.Ordinal)];
        Assert.InRange(System.Text.RegularExpressions.Regex.Replace(first, "<[^>]+>", " ").Length, 500, 3000);
        Assert.Contains("max-width:600px", html);
        Assert.Contains("initial-scale=1", html);
        Assert.DoesNotContain("Sixth", first);
        Assert.Contains(Loc.F("report.pc.more", 2), first);
    }

    [Fact]
    public void Nothing_wrong_is_said_together_with_what_was_not_looked_at()
    {
        var c = new ReportContent();
        c.Unchecked.Add("Temperatures");
        string html = Page(c);
        Assert.Contains("wrong fine", html);
        Assert.Contains(Loc.T("report.pc.nothing"), html);
        Assert.Contains(Loc.F("report.pc.unchecked", "Temperatures"), html);
    }

    [Fact]
    public void Parts_carry_what_is_asked_next()
    {
        var parts = Sick().Pc;
        Assert.Contains("BIOS 2803 (2024-04-27)", parts.Single(p => p.Name == "Motherboard").Value);
        Assert.Contains("32.0.15.6094 (2024-08-14)", parts.Single(p => p.Name == "Graphics").Value);
        Assert.Equal(["⚠ " + Loc.F("fit.ram.slow", "2133", "3600"), "✓ " + Loc.F("fit.ram.dual", "2")], parts.Single(p => p.Name == "Memory").Notes);
        Assert.StartsWith("⛔", Assert.Single(parts.Single(p => p.Name == "Disk").Notes));
        Assert.Empty(PcReport.Parts(null, [], new()));
    }

    [Fact]
    public void Only_the_last_changes_are_listed_and_the_rest_is_counted()
    {
        var rows = Sick().Lately;
        Assert.Equal(9, rows.Count);
        Assert.Equal(Loc.F("report.pc.more", 4), rows[^1].Value);
        Assert.DoesNotContain(rows, r => r.Name.Contains("long ago"));
        Assert.Empty(PcReport.Recent(null, Now));
    }

    /// <summary>
    /// Names of paired headphones are cut out, but once unpaired nobody knows the name any more, and the history of drivers still had it.
    /// </summary>
    [Fact]
    public void Former_devices_named_after_people_are_not_handed_on()
    {
        string html = Page(Sick());
        Assert.DoesNotContain("Headphones", html);
        Assert.DoesNotContain("Anna", html, StringComparison.OrdinalIgnoreCase);
        ConfigSnapshot before = new() { Drivers = ["Headphones of Anna|X|1", "Realtek Audio|Realtek|1"] }, now = new() { Drivers = ["Realtek Audio|Realtek|2"] };
        var changes = ConfigHistory.Compare(before, now);
        Assert.Equal(["Headphones of Anna"], changes.Where(c => SystemViewModel.IsGone(c, now)).Select(c => c.Item));
        Assert.False(SystemViewModel.IsGone(new("bios", "BIOS", "1", "2"), now));
    }
}
