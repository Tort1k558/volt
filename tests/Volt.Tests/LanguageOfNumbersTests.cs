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
        var latin = new Regex(@"(?:\d|\}|^) ?(?:[KMGT]B|[KMG]T/s|[KMG]?B/s|[MG]bit/s|[kMG]?Hz|RPM|mV|ms|µs|ns|W|V)(?![\w/])");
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

    // ---- units ----
    [Fact]
    public void Units_are_Russian_in_Russian_and_as_before_in_English()
    {
        foreach (var (text, said) in new[] { ("32 GB (16 GB + 16 GB, 2133 MT/s)", "32 ГБ (16 ГБ + 16 ГБ, 2133 МТ/с)"), ("3678 MHz", "3678 МГц"), ("18,7 W", "18,7 Вт"), ("2560 × 1440, 60 Hz, 32 bit", "2560 × 1440, 60 Гц, 32 бит"),
            ("0,95 V", "0,95 В"), ("A 7,0 ms   B 8,1 ms", "A 7,0 мс   B 8,1 мс"), ("Card — Core, MHz", "Card — Core, МГц"), ("71 °C", "71 °C"), ("97 FPS", "97 FPS"), ("1 TB NVMe SSD", "1 ТБ NVMe SSD"),
            ("Example HDD 2TB", "Example HDD 2TB"), ("PCIe 4.0 x16", "PCIe 4.0 x16"), ("1 Winter", "1 Winter"), ("5 V-Sync", "5 V-Sync"), ("", "") })
            Assert.Equal((said, text), (ValueFormatter.Said(text, Ru), ValueFormatter.Said(text, En)));
        Assert.Equal((" МТ/с", "ГБ", " MT/s", "%"), (ValueFormatter.Unit(" MT/s", Ru), ValueFormatter.Unit("GB", Ru), ValueFormatter.Unit(" MT/s", En), ValueFormatter.Unit("%", Ru)));
        Assert.Equal("МГц", ValueFormatter.Unit(ValueFormatter.Unit("MHz", Ru), Ru)); // twice does no harm
        var clock = new MetricInfo("c", "cpu", "Core", MetricKind.Frequency, Units.Megahertz, "test");
        Assert.Equal(("3678 МГц", "3678 MHz"), (ValueFormatter.WithUnit(3678, clock, Ru), ValueFormatter.WithUnit(3678, clock, En)));
    }

    /// <summary>A source that brings a new unit is noticed here.</summary>
    [Fact]
    public void Every_unit_that_is_measured_has_a_Russian_word()
    {
        var units = new HashSet<string>(typeof(Units).GetFields().Select(f => (string)f.GetValue(null)!));
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Root(), "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\", StringComparison.Ordinal)))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), """\(MetricKind\.\w+, "([^"]*)"\)|override string Unit => "([^"]+)" """.TrimEnd())) units.Add(m.Groups[1].Value + m.Groups[2].Value);
        Assert.True(units.Count > 12);
        string[] same = ["", "%", "°C", "FPS", "x", "T"];
        var left = units.Where(u => !same.Contains(u) && ValueFormatter.Unit(u, Ru) == u).ToList();
        Assert.True(left.Count == 0, string.Join(" | ", left));
    }

    /// <summary>"{speed} MT/s" in the code goes to the page as it is. Whoever writes one is sent to Loc.Said or Loc.Unit, or says below who reads it.</summary>
    [Fact]
    public void A_unit_in_the_code_is_put_into_words()
    {
        var unit = new Regex("""(?:\}\s?|[0-9]\s|"\s)(?:[KMGT]B|[KMG]T/s|[KMG]?B/s|[MG]bit/s|[MG]iB|[kMG]?Hz|RPM|mWh|mV|ms|µs|ns|W|V)(?=["\s,);·])""");
        HashSet<string> others =
        [
            "Formatting.cs", "Metrics.cs", // the table itself, and the units as they are measured
            "ConfigHistory.cs", "GameShifts.cs", "ExtendedInventory.cs", // compared or kept; the pages use Loc.Said
            "DemoData.cs", "HealthViewModel.cs", // names of made-up devices
            "MonitorCapabilities.cs", "PeripheralDetails.cs", "GamesViewModel.cs", // made in one place and put into words in another
            "CommunityPanel.cs", "ReferenceCatalog.cs", "VirtualDisk.cs", "Startup.cs", "FileRecovery.cs", "FileCheck.cs", // sent, looked up, or names
            "DiskSpeedViewModel.cs", // the result as CrystalDiskMark writes it, for forums
            "DriveLinks.cs", // SATA 6 Gbit/s is a name
            "App.xaml.cs", "MftScanner.cs", "GpuAutoTuner.cs", // logs and errors for developers
        ];
        var wrong = new List<string>();
        foreach (string file in new[] { "Volt.Desktop", "Volt.Storage", "Volt.Windows", "Volt.Core", "Volt.Gpu" }.SelectMany(p => Directory.EnumerateFiles(Path.Combine(Root(), "src", p), "*.cs", SearchOption.AllDirectories)).Where(f => !f.Contains(@"\obj\", StringComparison.Ordinal) && !others.Contains(Path.GetFileName(f))))
        {
            int n = 0;
            foreach (string line in File.ReadLines(file))
            {
                n++;
                string code = line.Trim();
                if (code.StartsWith("//", StringComparison.Ordinal) || code.Contains("Said(", StringComparison.Ordinal) || code.Contains("Unit(", StringComparison.Ordinal) || code.Contains("override string Unit", StringComparison.Ordinal) || code.Contains("MetricKind.", StringComparison.Ordinal)) continue;
                foreach (Match s in Regex.Matches(code, "\"(?:[^\"\\\\]|\\\\.)*\"")) if (unit.IsMatch(s.Value)) { wrong.Add($"{Path.GetFileName(file)}:{n}: {code}"); break; }
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    /// <summary>What is kept and compared does not know the language.</summary>
    [Fact]
    public void Stored_units_stay_as_they_are_measured()
    {
        Assert.Equal(("MHz", "MB", "W", "ms"), (Units.Megahertz, Units.Megabyte, Units.Watt, Units.Milliseconds));
        var choice = new SettingsViewModel.MetricChoice("key", "Card — Core, MHz", "MHz");
        Assert.EndsWith("MHz", choice.Stored);
        var e = new SessionEvent { RuleId = "commit-high", Kind = EventKind.Rule, Facts = { ["maxPercent"] = "95", ["maxCommit"] = "30000", ["limit"] = "32000", ["unit"] = "MB", ["thresholdPercent"] = "90" } };
        Assert.Contains("МБ", EventText.Message(e, new Localizer("ru"), "x"));
        Assert.Equal("MB", e.Facts["unit"]);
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
