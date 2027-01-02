using System.Text.RegularExpressions;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Crashes;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"What was it, how sure is that, what next, and may I go on using the PC?" for every kind of crash, on made-up PCs.</summary>
[Collection(LanguageCollection.Name)]
public class CrashAnswerTests
{
    private static Answer Of(CrashCase c, bool elevated = false, Action<string>? go = null, Action<CrashStep>? mark = null) => CrashAnswer.Of(c, elevated, go ?? (_ => { }), mark ?? (_ => { }));
    private static CrashCase Case(string name) => CrashExamples.All().First(x => x.Name == name).Case;

    private static void InBoth(Action<string, Dictionary<string, Answer>> test)
    {
        string before = Loc.Instance.Language;
        try { foreach (string l in Localizer.Languages) { Loc.Instance.SetLanguage(l); test(l, CrashExamples.All().ToDictionary(x => x.Name, x => Of(x.Case))); } }
        finally { Loc.Instance.SetLanguage(before); }
    }

    [Fact]
    public void Every_answer_says_what_it_was_what_to_do_and_whether_to_go_on() => InBoth((l, all) =>
    {
        Assert.True(all.Count > 65);
        foreach (var (name, a) in all)
        {
            Assert.True(a.Title.Length is > 0 and <= 150, $"{l} {name}: {a.Title}");
            Assert.True(a.Step.Length is > 0 and <= 230, $"{l} {name}: {a.Step}");
            Assert.True(a.GoOn.Length > 0 == (name != "unread"), name);
            Assert.True(a.Actions.Count(x => x.Main) <= 1, name);
            foreach (string text in new[] { a.Title, a.Step, a.Caution, a.GoOn, a.MoreText }.Concat(a.Figures.Select(f => f.Name)).Concat(a.Actions.Select(x => x.Title)))
                Assert.False(Regex.IsMatch(text, @"\b(crash|inv|stop|whea|appcrash|short)\.[a-z]|\{\d|  |«»|\.\.$"), $"{l} {name}: {text}");
        }
    });

    /// <summary>"Main suspect" is an accusation. One crash whose code names nobody, or a log that knows nothing, makes none.</summary>
    [Fact]
    public void How_sure_the_cause_is_stands_in_the_sentence() => InBoth((l, all) =>
    {
        string main = l == "ru" ? "Главный подозреваемый" : "Main suspect", first = l == "ru" ? "проверить сначала" : "first to check", open = l == "ru" ? "Причина неизвестна" : "The cause is not known";
        foreach (string name in new[] { "blue-memory", "blue-driver-named", "blue-gpu", "blue-cpu", "blue-pcie", "blue-storage", "blue-power", "blue-usb", "battery", "hang", "hang-stop" }) Assert.Contains(main, all[name].Title);
        foreach (string name in new[] { "blue-weak", "blue-hardware-unknown" }) { Assert.Contains(first, all[name].Title); Assert.DoesNotContain(main, all[name].Title); }
        foreach (string name in new[] { "blue-process", "blue-unknown", "off-many", "freeze", "hung", "once-power", "once-restart", "once-button" }) Assert.Contains(open, all[name].Title);
        Assert.Contains("rtwlane.sys", all["blue-driver-named"].Title);
        foreach (string name in all.Keys.Where(n => n.StartsWith("none") || n.StartsWith("planned"))) Assert.True(all[name].GoOnFine, name);
        Assert.DoesNotContain("30", all["none-shortlog"].Title); // the log is six days old
        Assert.DoesNotContain(all["none"].Title, all["unread"].Title);
    });

    /// <summary>A power failure of today was explained with blue screens of the last summer.</summary>
    [Fact]
    public void The_suspect_belongs_to_the_last_crash()
    {
        var a = Of(Case("off-old-blue"));
        Assert.DoesNotContain(Loc.T("inv.main"), a.Title);
        Assert.StartsWith(Loc.T("stop.power"), a.Title);
        Assert.DoesNotContain(Loc.T("inv.suspect.memory"), a.Title, StringComparison.CurrentCultureIgnoreCase);
        // Two older crashes of the graphics card do not explain the driver of today.
        Assert.Contains("rtwlane.sys", Of(Case("blue-everything")).Title);
        // But a different driver every time is the sign of bad memory, whichever was the last.
        CrashInfo D(int days, string driver) => new() { TimeUtc = DateTime.UtcNow.AddDays(-days), BugCheck = 0xD1, Parameters = [1, 2, 3, 4], ProbableDriver = driver, Source = "dump" };
        Assert.Contains(Loc.T("inv.suspect.memory"), Of(new() { Crashes = [D(1, "one.sys"), D(2, "two.sys"), D(3, "three.sys"), D(4, "four.sys")], Facts = new() { Dumps = 4 } }).Title, StringComparison.CurrentCultureIgnoreCase);
        // A program that crashed this morning does not push aside the blue screen of yesterday, but one of three weeks ago it does.
        var now = DateTime.UtcNow;
        AppCrashGroup game = new("ExampleGame.exe", "x.dll", 1, now.AddHours(-1), "app");
        CrashInfo Blue(int days) => new() { TimeUtc = now.AddDays(-days), BugCheck = 0x116, Parameters = [1, 2, 3, 4] };
        Assert.DoesNotContain("ExampleGame", Of(new() { Crashes = [Blue(1)], Apps = [game] }).Title);
        Assert.Contains("ExampleGame", Of(new() { Crashes = [Blue(21)], Apps = [game] }).Title);
    }

    [Fact]
    public void The_key_of_BitLocker_is_in_sight_before_the_BIOS() => InBoth((l, _) =>
    {
        try
        {
            DriveEncryption.Assumed = true;
            int seen = 0;
            foreach (var (name, c) in CrashExamples.All())
            {
                var a = Of(c);
                string key = Loc.T("bios.bitlocker");
                if (a.Step.Contains("BIOS")) { Assert.Equal(key, a.Caution); seen++; }
                if (a.MoreText.Contains("BIOS")) Assert.Contains(key, a.Caution + a.MoreText);
            }
            // And when the steps before have been done, for every step that leads there.
            foreach (var (name, c) in CrashExamples.All().Where(x => x.Name is "blue-memory" or "blue-pcie" or "blue-cpu" or "blue-boot" or "off-many" or "freeze"))
            {
                var suspect = CrashAnswer.Focus(c, CrashAnswer.LastEnd(c, All(c)), All(c))!;
                for (int n = 0; n < suspect.Steps.Count; n++)
                {
                    var a = Of(c with { Marks = suspect.Steps.Take(n).ToDictionary(s => s.Id, _ => c.Now.AddDays(-60)) });
                    if (BiosNote.Steps.Contains(suspect.Steps[n].Id)) { Assert.Equal(Loc.T("bios.bitlocker"), a.Caution); seen++; }
                }
            }
            Assert.True(seen >= 6, $"{seen}");
            DriveEncryption.Assumed = false;
            Assert.All(CrashExamples.All(), x => Assert.DoesNotContain(Loc.T("bios.bitlocker"), Of(x.Case).Text));
        }
        finally { DriveEncryption.Assumed = null; }
    });
    private static List<CrashSuspect> All(CrashCase c) => CrashesViewModel.Everything(c.Crashes, c.Facts, c.Stops, c.Moments, c.CutTests, c.Now);

    [Fact]
    public void The_next_step_follows_from_what_was_done()
    {
        var card = Case("blue-gpu");
        CrashStep? marked = null;
        var a = Of(card, mark: s => marked = s);
        Assert.StartsWith(Loc.T("inv.step.gpu.reset"), a.Step);
        a.Actions.First(x => x.Title == Loc.T("crash.a.done")).Run.Execute(null);
        Assert.Equal("gpu.reset", marked!.Id); // the id under which older versions have stored it
        Assert.DoesNotContain(Loc.T("inv.step.gpu.driver"), Of(Case("done-waiting")).Step); // one change at a time
        Assert.StartsWith(Loc.T("inv.step.gpu.driver"), Of(Case("done-failed")).Step);
        Assert.Contains("19", Of(Case("done-helped")).Title);
        Assert.Equal(Loc.T("crash.a.allDone"), Of(Case("done-all")).Step);
    }

    [Fact]
    public void Rights_are_asked_for_when_they_can_end_the_guessing()
    {
        foreach (string name in new[] { "blue-weak-admin", "blue-unknown-admin" })
        {
            Assert.Equal(Loc.T("crash.a.admin"), Of(Case(name)).Step);
            Assert.NotEqual(Loc.T("crash.a.admin"), Of(Case(name), elevated: true).Step);
        }
        Assert.NotEqual(Loc.T("crash.a.admin"), Of(Case("blue-gpu") with { NeedsAdmin = true }).Step); // the card is known without it
    }

    [Fact]
    public void Nobody_is_sent_to_a_driver_that_nobody_has_named()
    {
        Assert.Equal(Loc.T("crash.a.update.any"), Of(Case("blue-weak")).Step);
        Assert.Equal(Loc.F("crash.a.update", "rtwlane.sys"), Of(Case("blue-driver-named")).Step);
    }

    [Fact]
    public void Who_may_lose_files_is_told_to_copy_them_first()
    {
        foreach (var (name, key) in new[] { ("blue-storage", "copied"), ("blue-boot", "disk"), ("app-read", "disk"), ("blue-memory", "memory"), ("app-unrelated", "memory"), ("heat", "heat"), ("battery", "battery"), ("blue-series", "series"), ("blue-gpu", "careful"), ("app-app", "yes"), ("blue-manual", "yes") })
            Assert.Equal(Loc.T("crash.go." + key), Of(Case(name)).GoOn);
    }

    [Fact]
    public void Every_kind_of_program_crash_has_its_cause_and_step()
    {
        foreach (string l in Localizer.Languages)
        {
            var t = Localizer.Load(l);
            foreach (string key in t.Keys.Where(k => k.StartsWith("appcrash.kind.", StringComparison.Ordinal)).Select(k => k["appcrash.kind.".Length..])) Assert.True(t.ContainsKey("crash.app." + key) && t.ContainsKey($"crash.app.{key}.step"), $"{l} {key}");
        }
    }
}
