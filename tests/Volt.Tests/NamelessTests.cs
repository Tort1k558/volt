using System.Text.RegularExpressions;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"The output is taken by one program: a program". Windows does not always tell a name, and then a sentence has to do without it.</summary>
[Collection(LanguageCollection.Name)]
public partial class NamelessTests
{
    /// <summary>What a name leaves behind when it is missing: empty quotes or brackets, two spaces, a colon or a comma with nothing around it.</summary>
    [GeneratedRegex("""
        "\s*"|«\s*»|\(\s*\)|  |^[\s:,.;»)]|[:,—(«]\s*$|\s[,.;:](?:\s|$)|:\s*[.,]|\{\d|[\u0001\u0002]|unknown program|неизвестная программа
        """)] private static partial Regex Hole();

    private static void Whole(string what, params IEnumerable<string> texts)
    {
        foreach (string text in texts) Assert.False(Hole().IsMatch(text), $"{what}: {text}");
    }

    private static void InBoth(Action check)
    {
        string before = Loc.Instance.Language;
        try { foreach (string l in Localizer.Languages) { Loc.Instance.SetLanguage(l); check(); } }
        finally { Loc.Instance.SetLanguage(before); }
    }

    [Fact]
    public void The_hole_is_seen_where_there_is_one()
    {
        foreach (string bad in new[] { "Sound is switched off: ", "Goes into \"\" and", "Звук идёт на «»", " keeps crashing", "was held up by , which", "Writing to  is off", "held up by unknown program" }) Assert.Matches(Hole(), bad);
        foreach (string good in new[] { "Sound is switched off", "It is \"here\", and (there)", "Диск «D:» занят: 98 %" }) Assert.DoesNotMatch(Hole(), good);
    }

    // ---- the rule itself ----
    [Fact]
    public void A_missing_name_selects_the_sentence_without_one()
    {
        var en = new Localizer("en");
        Assert.Equal("Sound is switched off: Speakers", en.Format("trouble.nosound.muted", "", "", "Speakers"));
        Assert.Equal("Sound is switched off", en.Format("trouble.nosound.muted", "", "", ""));           // the end is cut
        Assert.Equal("A drive is busy all the time", en.Format("trouble.slow.disk", " "));                // a sentence of its own
        Assert.Equal("The drive C: is busy all the time", en.Format("trouble.slow.disk", "C:"));
        Assert.Equal("Discord is muted in the mixer", en.Format("trouble.nosound.programMuted", "Discord", "", "")); // what is missing is not asked for
    }

    // ---- answers ----
    [Fact]
    public void An_output_held_by_nobody_known_has_a_title_of_its_own() => InBoth(() =>
    {
        var card = new TroubleViewModel(null!);
        card.ShowSound(new SoundVerdict("exclusive", Default: "Speakers"));
        string someone = card.Title;
        Assert.Contains("Speakers", someone);
        card.ShowSound(new SoundVerdict("exclusive", "player", Default: "Speakers"));
        Assert.Contains("player", card.Title);
        Assert.DoesNotContain("player", someone);
        Assert.NotEqual(someone, card.Title);
    });

    [Fact]
    public void Answers_about_sound_do_without_names() => InBoth(() =>
    {
        var card = new TroubleViewModel(null!);
        foreach (string key in new[] { "muted", "virtual", "arrives", "silent", "monitor", "exclusive", "elsewhere" })
        {
            card.ShowSound(new SoundVerdict(key, key == "elsewhere" ? "player" : "", key == "monitor" ? "Speakers" : ""));
            Whole("sound " + key, card.Title, card.Text);
        }
        card.ShowSound(new SoundVerdict("exclusive", "player"));
        Whole("sound, output unknown", card.Title, card.Text);
        foreach (string key in new[] { "off", "muted", "busy", "failed", "elsewhere", "split", "hears", "other", "zero", "quiet" })
        {
            card.ShowMicrophone(new MicVerdict(key, Program: key == "elsewhere" ? "player" : "", Volume: 0.5));
            Whole("microphone " + key, card.Title, card.Text);
        }
    });

    [Fact]
    public void Answers_about_a_drive_a_fan_or_a_card_do_without_names() => InBoth(() =>
    {
        foreach (string key in new[] { "trouble.slow.disk", "trouble.slow.dying", "trouble.slow.dyingAlike", "trouble.slow.memory.step", "trouble.heat.by.fan", "trouble.heat.by.card" }) Whole(key, Loc.F(key, ""));
    });

    [Fact]
    public void A_freeze_by_somebody_unknown_is_still_a_sentence() => InBoth(() =>
    {
        foreach (string key in new[] { "other", "diskOther", "diskBusy", "queue", "driver", "disk", "paging", "self" })
            foreach (string detail in new[] { "", @"C:\Games\data.pak" })
                foreach (string program in new[] { "game.exe", "" })
                {
                    var f = new FreezeFinding(key, program, "", detail, ["game.exe"], 400, 300, false, []);
                    Whole($"freeze {key}", FreezeReport.Verdict(f), FreezeReport.AdviceFor(f));
                }
        // "Close this program" helps nobody who is not told which.
        Assert.NotEqual(FreezeReport.AdviceFor(new("other", "game.exe", "sync.exe", "", [], 400, 300, false, [])), FreezeReport.AdviceFor(new("other", "game.exe", "", "", [], 400, 300, false, [])));
    });

    // ---- findings ----
    private static IEnumerable<string> Keys() => Localizer.Load("en").Keys.Where(k => k.StartsWith("health.", StringComparison.Ordinal) && k.EndsWith(".title", StringComparison.Ordinal)).Select(k => k[7..^6]);

    [Fact]
    public void Every_finding_that_begins_with_a_name_knows_what_is_nameless()
    {
        string[] none = ["disk.lowSpace", "disk.space"]; // letters of drives
        foreach (string l in Localizer.Languages)
        {
            var texts = Localizer.Load(l);
            var open = Keys().Where(k => texts[$"health.{k}.title"].StartsWith("{0}", StringComparison.Ordinal) && !none.Contains(k) && HealthRow.NamelessOf(k) is null).ToList();
            Assert.True(open.Count == 0, string.Join(", ", open));
        }
        foreach (string kind in Keys().Select(HealthRow.NamelessOf).OfType<string>().Distinct()) foreach (string l in Localizer.Languages) Assert.True(Localizer.Load(l).ContainsKey("noname." + kind), kind);
    }

    [Fact]
    public void Findings_do_without_names() => InBoth(() =>
    {
        int seen = 0;
        foreach (string key in Keys().Where(k => HealthRow.NamelessOf(k) is not null))
        {
            var row = new HealthRow(new("x", key, HealthLevel.Warning, "", "3", "4", "5", "6"));
            Whole(key, new[] { row.Title, row.Detail, row.Advice }.Where(t => t.Length > 0));
            Assert.True(char.IsUpper(row.Title[0]) || char.IsDigit(row.Title[0]), $"{key}: {row.Title}");
            seen++;
        }
        Assert.True(seen > 30);
    });

    [Fact]
    public void A_nameless_drive_is_told_by_its_letter() => InBoth(() =>
    {
        var items = new List<HealthItem>();
        HealthCheck.Storage(items, [new DiskDetail { Model = "", Health = "critical", DiskNumber = 1, Volumes = { "D:", "E:" } }, new DiskDetail { Model = "", Health = "unknown", DiskNumber = 2 }, new DiskDetail { Model = "WDC", Health = "unknown", DiskNumber = 3 }]);
        var failing = new HealthRow(items.Single(i => i.Key == "disk.failing"));
        Assert.Contains("(D: E:)", failing.Title);
        Assert.True(char.IsUpper(failing.Title[0]));
        string unknown = new HealthRow(items.Single(i => i.Key == "disk.unknown")).Title;
        Assert.Contains("(#2)", unknown);
        Assert.Contains("WDC", unknown);
        Whole("drives", failing.Title, unknown);
    });

    [Fact]
    public void A_shortage_and_a_slow_start_without_a_program_are_told() => InBoth(() =>
    {
        var start = new List<HealthItem>();
        HealthCheck.Boot(start, ([new BootRecord(DateTime.UtcNow, 130, 48, 82)], []));
        foreach (var i in start.Append(new("memory", "memory.short", HealthLevel.Warning, "3", "", "", "24", "16")).Append(new("memory", "memory.shortSmall", HealthLevel.Warning, "3", "", "", "24", "16")))
        {
            var row = new HealthRow(i);
            Whole(i.Key, row.Title, row.Detail);
            Assert.DoesNotContain("?", row.Detail);
            Assert.DoesNotContain("—.", row.Detail);
        }
    });
}
