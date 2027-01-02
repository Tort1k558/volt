using System.Text.RegularExpressions;
using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>"Was it smooth, if not why, and what do I do?" for every kind of result a recording can have.</summary>
[Collection(LanguageCollection.Name)]
public class PlayAnswerTests
{
    private static readonly string[] Targets = ["details", "events", "charts", "drivers", "programs", "graphics", "defender", "update", "admin"];

    private static Answer Of(SessionsViewModel.Opened o, bool elevated = true, bool running = false, Action<string>? go = null) =>
        PlayAnswer.Of(o, o.Limits is null ? null : new StutterPanel(o.Stutters, [], o.Limits, o.Freezes, o.GpuUsers, o.WrongCard), elevated, running, go ?? (_ => { }));

    private static Dictionary<string, Answer> All() => PlayExamples.All().ToDictionary(x => x.Name, x => Of(x.Opened, elevated: false));

    private static void InBoth(Action<string, Dictionary<string, Answer>> test)
    {
        string before = Loc.Instance.Language;
        try { foreach (string l in Localizer.Languages) { Loc.Instance.SetLanguage(l); test(l, All()); } }
        finally { Loc.Instance.SetLanguage(before); }
    }

    [Fact]
    public void Every_result_has_one_sentence_one_step_and_few_figures() => InBoth((l, all) =>
    {
        Assert.True(all.Count > 40);
        foreach (var (name, a) in all)
        {
            Assert.True(a.Title.Length is > 0 and <= 130, $"{l} {name}: {a.Title}");
            Assert.True(a.Step.Length is > 0 and <= 190, $"{l} {name}: {a.Step}");
            Assert.InRange(a.Figures.Count, 1, 4);
            Assert.True(a.Actions.Count(x => x.Main) <= 1 && a.Actions.Count > 0, name);
            foreach (string text in new[] { a.Title, a.Step, a.Caution, a.MoreText }.Concat(a.Figures.SelectMany(f => new[] { f.Value, f.Name })).Concat(a.Actions.Select(x => x.Title)))
                Assert.False(Regex.IsMatch(text, @"\b(play|stut|frames|limits|frz)\.\w|\{\d|  |«»|NaN"), $"{l} {name}: {text}");
        }
    });

    /// <summary>Whether it was smooth is said first, and "smooth" only when it was measured long enough and nothing was in the way.</summary>
    [Fact]
    public void Smooth_is_only_said_of_what_was_smooth() => InBoth((l, all) =>
    {
        string smooth = l == "ru" ? "Плавно" : "Smooth";
        foreach (var (name, a) in all) Assert.True(a.Title.StartsWith(smooth, StringComparison.Ordinal) == (name.StartsWith("smooth-", StringComparison.Ordinal) || name == "generated"), $"{name}: {a.Title}");
        Assert.StartsWith(Loc.T("play.almost"), all["few"].Title);
        Assert.StartsWith(Loc.T("play.almost"), all["cause-almost"].Title);
        Assert.StartsWith(Loc.T("play.rough"), all["few-often"].Title); // three in four minutes
        Assert.DoesNotContain(Loc.T("play.smooth.step"), all["smooth-elsewhere"].Step); // there is something to do
        Assert.DoesNotContain(all["smooth-gpu"].Actions, x => x.Title == Loc.T("play.open.details"));
        Assert.StartsWith(Loc.T("play.rough"), all["card"].Title);
        foreach (string name in all.Keys.Where(n => n.StartsWith("noframes", StringComparison.Ordinal))) Assert.Equal(Loc.T("play.noFrames"), all[name].Title);
    });

    /// <summary>What merely happened at the same time is likely; what was measured in the frame or followed inside Windows is known.</summary>
    [Fact]
    public void How_sure_the_cause_is_stands_in_the_sentence() => InBoth((l, all) =>
    {
        string likely = l == "ru" ? "скорее всего" : "most likely";
        foreach (var cause in Enum.GetValues<StutterCause>().Where(c => c != StutterCause.Unknown))
            Assert.True(all["cause-" + cause].Title.Contains(likely) == cause is not (StutterCause.Gpu or StutterCause.Wait or StutterCause.Driver), $"{cause}: {all["cause-" + cause].Title}");
        Assert.DoesNotContain(likely, all["cause-game-nodriver"].Title); // followed, and no driver was there
        // Eight of 57 examined: what was found for them is no proof for the rest.
        Assert.Contains(l == "ru" ? "Вероятный" : "Most likely", all["culprit-part"].Title);
        Assert.DoesNotContain(l == "ru" ? "Вероятный" : "Most likely", all["culprit-program"].Title);
        foreach (string name in all.Keys.Where(n => n.StartsWith("culprit-", StringComparison.Ordinal))) Assert.Matches(@"\d.+\d", all[name].Title); // so many of so many, never just a name
        Assert.NotEmpty(all["old"].Caution);
        Assert.Empty(all["unseen"].Caution);
        Assert.NotEmpty(all["generated"].Caution);
        Assert.Contains(Loc.T("play.notExamined"), all["cause-Gpu"].MoreText);
        Assert.Contains("27", all["cause-groups"].MoreText); // long frames, where the answer counts nine stutters
    });

    [Fact]
    public void A_running_recording_says_that_it_is_not_the_end()
    {
        var play = PlayExamples.All().First(x => x.Name == "smooth-gpu").Opened;
        Assert.Empty(Of(play).Caution);
        Assert.Equal(Loc.T("play.running"), Of(play, running: true).Caution);
    }

    /// <summary>Nobody is sent to the Task Manager to end a part of Windows, and rights are only asked for when they are missing.</summary>
    [Fact]
    public void Buttons_lead_where_the_step_points()
    {
        foreach (var (name, play) in PlayExamples.All())
        {
            string went = "";
            var a = Of(play, elevated: false, go: x => went = x);
            foreach (var button in a.Actions) { button.Run.Execute(null); Assert.Contains(went, Targets); }
            a.Main?.Run.Execute(null);
            string main = a.Main is null ? "" : went;
            if (name is "culprit-program" or "culprit-disk" or "cause-background-named" or "cause-paging-named") Assert.Equal("programs", main);
            if (name is "culprit-MsMpEng" or "cause-background-windows") Assert.Equal("defender", main);
            if (name is "culprit-System" or "culprit-driver" or "cause-Driver") Assert.Equal("drivers", main);
            if (name.StartsWith("culprit-", StringComparison.Ordinal) && name is not ("culprit-program" or "culprit-disk" or "culprit-part")) Assert.NotEqual("programs", main);
            if (name == "card") Assert.Equal("graphics", main);
            if (name == "noframes-admin") Assert.Equal("admin", main);
        }
        Assert.Null(Of(PlayExamples.All().First(x => x.Name == "noframes-admin").Opened, elevated: true).Main);
    }

    [Fact]
    public void Every_cause_and_every_part_of_windows_has_its_step()
    {
        foreach (string l in Localizer.Languages)
        {
            var t = Localizer.Load(l);
            foreach (var cause in Enum.GetValues<StutterCause>().Where(c => c != StutterCause.Unknown)) Assert.True(t.ContainsKey("play.cause." + cause) && (cause == StutterCause.Driver || t.ContainsKey("play.step." + cause)), $"{l} {cause}");
            foreach (string part in new[] { "defender", "system", "dwm", "search", "update", "wsl" }) Assert.True(t.ContainsKey("play.part." + part), part);
            foreach (string limit in new[] { "gpu", "cpu", "vram", "ram", "elsewhere", "cpuElsewhere", "other", "unknown" }) Assert.True(t.ContainsKey("play.faster." + limit), limit);
        }
    }
}
