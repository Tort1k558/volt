using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"2.8 %" stood in a Russian sentence. Numbers, dates and units follow the language in which they are shown, and not the one in which they were found.</summary>
public partial class LanguageOfNumbersTests
{
    private static readonly CultureInfo En = new Localizer("en").Culture, Ru = new Localizer("ru").Culture;
    private static readonly DateTime Noon = new(2026, 12, 30, 12, 5, 0, DateTimeKind.Utc);

    [Fact]
    public void A_value_is_put_into_words_when_it_is_shown()
    {
        Assert.Equal(("2.8", "2,8"), (ArgText.Show(ArgText.Number(2.84), En), ArgText.Show(ArgText.Number(2.84), Ru)));
        Assert.Equal(("0,39", "3,0"), (ArgText.Show(ArgText.Number(0.39, 2), Ru), ArgText.Show(ArgText.Number(3, 2), Ru)));
        Assert.Equal(("121 GB", "121 ГБ"), (ArgText.Show(ArgText.Size(121L << 30), En), ArgText.Show(ArgText.Size(121L << 30), Ru)));
        Assert.Equal("1,5 ГБ + 512 МБ", ArgText.Show(ArgText.Size(3L << 29) + " + " + ArgText.Size(512L << 20), Ru)); // inside other words as well
        var local = Noon.ToLocalTime();
        Assert.Equal((local.ToString("d", Ru), local.ToString("d", En)), (ArgText.Show(ArgText.Day(Noon), Ru), ArgText.Show(ArgText.Day(Noon), En)));
        Assert.Equal(local.ToString("g", Ru), ArgText.Show(ArgText.Moment(Noon), Ru));
        Assert.Equal(local.ToString("t", Ru), ArgText.Show(ArgText.Clock(Noon), Ru));
        foreach (string plain in new[] { "", "PCIe 4.0 x16", "KB5072002", "day|x" }) Assert.Equal(plain, ArgText.Show(plain, Ru));
        Assert.Equal(("30.12.2026", "31.0.15.1", ""), (ArgText.Date("2026-12-30", Ru), ArgText.Date("31.0.15.1", Ru), ArgText.Date("", Ru)));
        Assert.Equal(new DateTime(2026, 12, 30, 9, 5, 0).ToString("g", Ru), ArgText.Date("2026-12-30 09:05", Ru));
    }

    [GeneratedRegex(@"(?<![\d.\w])\d+\.\d+(?![\d.])")] private static partial Regex EnglishNumber();
    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}|\d (?:[KMGT]B)\b")] private static partial Regex StoredForm();

    /// <summary>Every maker of findings that has a number, a date or a size to tell, with such values.</summary>
    private static List<HealthItem> Findings()
    {
        var l = new List<HealthItem>();
        HealthCheck.Space(l, "C:", 5_500_000_000, 500_000_000_000);
        HealthCheck.Logged(l, [new("WDC", 3, Noon)]);
        HealthCheck.Retried(l, [new("WDC", 9, Noon)]);
        HealthCheck.Storage(l, [new DiskDetail { Model = "WDC", Health = "healthy", ReliabilityAvailable = true, ToldAt = Noon }]);
        HealthCheck.Hoard(l, new(6_500_000_000, true, "EtwD", []));
        HealthCheck.Woken(l, new("timer", "Backup", 4, Noon));
        HealthCheck.Pace(l, 1.25, 3.8);
        HealthCheck.Restless(l, [new("Mouse", 7, Noon)], Noon, null);
        HealthCheck.Battery(l, [new ExtendedInventory.BatteryInfo("Battery", 50000, 48000, null, null)], null, new([new(Noon, 8, 22.4), new(Noon, 8, 22.4)], null));
        HealthCheck.GpuDriverAge(new ConfigSnapshot { Gpus = [new GpuInfo { Name = "Card", DriverVersion = "32.0.15.7", DriverDate = "2024-01-05" }] }, l);
        l.AddRange(HealthViewModel.Example(elevated: false));
        return l;
    }

    [Fact]
    public void No_finding_shows_an_English_number_in_Russian()
    {
        var all = Findings();
        Assert.True(all.Count > 20);
        foreach (var i in all)
            foreach (string shown in ArgText.Show(i.Args, Ru).Concat(i.Reasons.SelectMany(r => r.Args.OfType<string>()).Select(a => ArgText.Show(a, Ru))))
            {
                if (shown.StartsWith("PCIe", StringComparison.Ordinal)) continue; // the name of a standard
                Assert.False(EnglishNumber().IsMatch(shown) || StoredForm().IsMatch(shown) || shown.Any(char.IsControl), $"{i.Key}: {shown}");
            }
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Volt.slnx");
    }

    /// <summary>A decimal number or a date in a fixed form.</summary>
    [GeneratedRegex("""ToString\("(?:0\.[0#]+|[FN][1-9]|[^"]*(?:yyyy|MMM|dd|HH)[^"]*|[dgtDGT])",\s*(?:System\.Globalization\.)?CultureInfo\.InvariantCulture""")] private static partial Regex Fixed();
    [GeneratedRegex("""\{[^{}"]*:(?:0\.[0#]+|[FN][1-9]|[dgtDGT]|[^}"]*yyyy[^}"]*)\}""")] private static partial Regex Woven();

    /// <summary>The check that keeps it so: whoever writes a new one is told here to use <see cref="ArgText"/>, or to say below why it is right.</summary>
    [Fact]
    public void Numbers_in_a_fixed_form_stand_only_where_a_program_reads_them()
    {
        HashSet<string> machines =
        [
            "ArgText.cs", // the one place that turns stored dates into words
            "RunLog.cs", "SuddenStops.cs", "SecurityTweaks.cs", "SystemEventCollector.cs", // questions to the log and values of Windows
            "CommunityPanel.cs", "HtmlReport.cs", "RecoveryViewModel.cs", // data that is sent, a time in a file, the name of a folder
            "DiskSpeedViewModel.cs", // the result as CrystalDiskMark writes it, for forums
            "DriveLinks.cs", // SATA 1.5 Gbit/s is a name
            "ExtendedInventory.cs", "InventoryService.cs", // stored dates; the page shows them with ArgText.Date
            "FileRecovery.cs", // names of files that were found
            "LostDays.cs", // the key under which a day is kept
        ];
        var wrong = new List<string>();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Root(), "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\", StringComparison.Ordinal)))
        {
            string name = Path.GetFileName(file);
            int n = 0;
            foreach (string line in File.ReadLines(file))
            {
                n++;
                if (!machines.Contains(name) && Fixed().IsMatch(line)) wrong.Add($"{name}:{n}: {line.Trim()}");
                // Findings are kept and shown later, perhaps in another language: there even the language of this moment is wrong.
                if (name is "HealthCheck.cs" or "HealthOrder.cs" or "HealthFindings.cs" && (Woven().IsMatch(line) || line.Contains("CurrentCulture", StringComparison.Ordinal))) wrong.Add($"{name}:{n}: {line.Trim()}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void Units_in_the_texts_belong_to_the_language()
    {
        var latin = new Regex(@"(?:\d|\}) ?(?:KB|MB|GB|TB|MHz|GHz|ms|W)(?![\w/])");
        var cyrillic = new Regex(@"\p{IsCyrillic}");
        foreach (string part in new[] { "ui", "core" })
        {
            string Text(string l) => Path.Combine(Root(), "src", "Volt.Core", "Localization", $"{part}.{l}.json");
            using var ru = JsonDocument.Parse(File.ReadAllText(Text("ru")));
            var wrong = ru.RootElement.EnumerateObject().Where(p => latin.IsMatch(p.Value.GetString()!)).Select(p => $"{p.Name}: {p.Value}").ToList();
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
            using var en = JsonDocument.Parse(File.ReadAllText(Text("en")));
            Assert.DoesNotContain(en.RootElement.EnumerateObject(), p => !p.Name.StartsWith("find.", StringComparison.Ordinal) && !p.Name.Contains("lang", StringComparison.OrdinalIgnoreCase) && cyrillic.IsMatch(p.Value.GetString()!));
        }
    }

    [Fact]
    public void Facts_of_a_recording_follow_the_language_too()
    {
        var e = new SessionEvent { RuleId = "frame-stutter", Kind = EventKind.Rule };
        (e.Facts["frames"], e.Facts["worstMs"], e.Facts["medianMs"]) = ("12", "80", "16.7");
        Assert.Contains("16,7", EventText.Message(e, new Localizer("ru"), "x"));
        Assert.Contains("16.7", EventText.Message(e, new Localizer("en"), "x"));
    }
}
