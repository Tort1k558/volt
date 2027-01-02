using System.IO;
using System.Text.RegularExpressions;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>Every answer to "What happened?" has one form: the cause, one step, and nothing uncertain that looks certain.</summary>
[Collection(LanguageCollection.Name)]
public class AnswerTests
{
    private static IEnumerable<(string Name, Answer Answer)> All()
    {
        var trouble = new TroubleViewModel(null!);
        foreach (var (name, show) in AnswerExamples.All()) { show(trouble); yield return (name, trouble.Answer); }
        trouble.CloseCommand.Execute(null); // the clock of the last measurement ends
    }

    private static void InBoth(Action<string> test)
    {
        string before = Loc.Instance.Language;
        try { foreach (string l in Localizer.Languages) { Loc.Instance.SetLanguage(l); test(l); } }
        finally { Loc.Instance.SetLanguage(before); }
    }

    [Fact]
    public void Every_answer_has_a_cause_and_one_step() => InBoth(l =>
    {
        int n = 0;
        foreach (var (name, a) in All())
        {
            n++;
            Assert.False(a.Title.Length == 0 || a.Step.Length == 0, $"{l} {name}");
            foreach (string text in new[] { a.Title, a.Step, a.Caution, a.MoreText, a.FiguresFrom }.Concat(a.Figures.SelectMany(f => new[] { f.Value, f.Name })).Concat(a.Actions.Concat(a.MoreActions).Select(x => x.Title)))
                Assert.False(Regex.IsMatch(text, @"\b(trouble|health|nav)\.\w|\{\d|  |\(\)|«»|"""""), $"{l} {name}: {text}");
            Assert.True(a.Step.Length <= 190 && a.Title.Length <= 130, $"{l} {name}: {a.Title.Length}, {a.Step.Length}"); // two lines, three in a small window
            Assert.True(a.Actions.Count(x => x.Main) == (a.Measuring || name == "game-none" ? 0 : 1), $"{l} {name}: one button leads on");
            Assert.True(a.Figures.Count <= 6, $"{l} {name}");
        }
        Assert.True(n >= 120, $"{n}");
    });

    /// <summary>Every verdict of the judges is among the examples, or nobody would see its words.</summary>
    [Fact]
    public void No_answer_is_forgotten()
    {
        var names = AnswerExamples.All().Select(x => x.Name).ToList();
        foreach (string step in Localizer.Load("en").Keys.Where(k => k.StartsWith("trouble.", StringComparison.Ordinal) && k.EndsWith(".step", StringComparison.Ordinal)))
        {
            string key = step["trouble.".Length..^".step".Length].Replace("nosound.", "sound.").Replace("heat.by.", "heat.").Replace("sleep.wake.", "sleep.wake-").Replace('.', '-');
            if (key is "failed" or "sleep-looking" or "mic-listening") continue; // the same form as the others of their kind
            Assert.Contains(names, n => n == key || n.StartsWith(key + "-", StringComparison.Ordinal));
        }
    }

    /// <summary>Shortened, a guess must not look like a fact: its words of doubt stay in the cause or the step.</summary>
    [Fact]
    public void What_is_uncertain_still_sounds_uncertain() => InBoth(l =>
    {
        var doubt = new Regex(l == "ru" ? "возможно|скорее всего|чаще всего|часто|может|могут|если|неясно|проверьте|обычно|бывает|\\bли\\b" : "perhaps|most likely|mostly|often|may|can|if|whether|open yet|check|usual", RegexOptions.IgnoreCase);
        string[] uncertain = ["net-fine", "net-unknown", "net-somewhere", "net-provider", "net-maybeBusy", "net-maybeBusy-by", "net-busy", "net-slowCable", "net-proxyHere", "net-proxyAway", "net-portal", "net-dnsDead", "net-ipv6", "net-far",
            "slow-fine", "slow-thread", "slow-disk-by", "slow-dyingAlike", "slow-hoard", "heat-plan", "heat-warm", "heat-limit", "heat-card", "heat-fine", "sleep-died", "sleep-blind", "sleep-fine", "sleep-kept", "sleep-wake-device", "sound-arrives", "mic-zero", "mic-quiet", "mic-hears"];
        var all = All().ToDictionary(x => x.Name, x => x.Answer);
        foreach (string name in uncertain) Assert.True(doubt.IsMatch(all[name].Title + " " + all[name].Step), $"{l} {name}: {all[name].Title} | {all[name].Step}");
    });

    [Fact]
    public void What_protects_is_in_sight() => InBoth(l =>
    {
        string save = l == "ru" ? "аботу" : "your work";
        try
        {
            Volt.Windows.Inventory.DriveEncryption.Assumed = true;
            foreach (var (name, a) in All())
            {
                string seen = a.Step + " " + a.Caution;
                if (name is "sleep-unable" or "sleep-died") Assert.Contains(Loc.T("bios.bitlocker"), a.Caution);
                if (Regex.IsMatch(name, "^(slow-cpu-|slow-disk-(by|traced)-windows|heat-program-(windows|service|system))")) { Assert.Equal(Loc.T("trouble.windows.keep"), a.Caution); Assert.DoesNotContain(a.Actions, x => x.Title == Loc.T("trouble.heat.taskmgr") && !name.Contains("-by-")); }
                if (name is "slow-memory" or "slow-many" or "slow-cpu" or "slow-thread" or "slow-hoard" or "heat-program" or "heat-core" or "heat-many" or "heat-fan") Assert.Contains(save, seen);
                if (name.StartsWith("slow-dying", StringComparison.Ordinal)) Assert.Contains(l == "ru" ? "копируйте" : "Copy", a.Step);
                // Whoever reads "BIOS" behind "More" reads the word about the key there as well.
                if (name == "heat-limit") Assert.Contains(Loc.T("bios.bitlocker"), a.MoreText);
            }
        }
        finally { Volt.Windows.Inventory.DriveEncryption.Assumed = null; }
    });

    [Fact]
    public void A_screen_reader_hears_the_cause_and_then_the_step()
    {
        foreach (var (name, a) in All())
        {
            Assert.StartsWith(a.Title.TrimEnd('.', '…'), a.Spoken);
            Assert.True(a.Spoken.IndexOf(a.Step, StringComparison.Ordinal) > 0, name);
            Assert.DoesNotContain("Volt.Desktop", string.Join(" ", a.Figures.Select(f => f.ToString())));
        }
        // And in the same order when it goes through the card.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        string view = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Volt.Desktop", "Views", "OverviewView.xaml"));
        int[] order = [.. new[] { "AnswerTitle\"", "AnswerStep\"", "AnswerCaution\"", "Answer.Main.Title}\" Command", "Answer.Figures}\"", "Answer.MoreText}\" Text" }.Select(x => view.IndexOf(x, StringComparison.Ordinal))];
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);
    }

    /// <summary>The highest of half an hour beside the load of this moment would pass for a temperature of this moment.</summary>
    [Fact]
    public void Temperatures_say_from_when_they_are()
    {
        foreach (var (name, a) in All().Where(x => x.Name.StartsWith("heat-", StringComparison.Ordinal) && x.Answer.Figures.Any(f => f.Value.Contains("°C"))))
            Assert.True(a.FiguresFrom.Contains("30"), name);
    }

    [Fact]
    public void A_measurement_tells_how_long_it_takes()
    {
        var trouble = new TroubleViewModel(null!);
        trouble.ShowMeasuring();
        Assert.True(trouble.Answer.Measuring);
        Assert.Equal(Loc.F("trouble.left", 13), trouble.Left);
        trouble.CloseCommand.Execute(null);
        Assert.False(trouble.HasAnswer);
    }
}
