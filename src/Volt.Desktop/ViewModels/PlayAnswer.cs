using Volt.Core.Analysis;
using Volt.Core.Localization;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

/// <summary>The answer of a recording, in the form the card of an answer shows it.</summary>
public sealed class PlayResult(Answer answer) : ObservableObject
{
    private bool _more;
    public Answer Answer => answer;
    public bool MoreOpen { get => _more; set => Set(ref _more, value); }
    // It is neither measured nor closed, unlike the answers on Home.
    public double Percent => 0;
    public string Left => "";
    public RelayCommand? CloseCommand => null;
}

/// <summary>
/// "Was it smooth, if not why, and what do I do?" for one recording: one sentence with the cause and how sure it is, one step, the few
/// figures that matter. Everything that proves it stands on the tab beside it.
/// </summary>
internal static class PlayAnswer
{
    /// <summary>At most one stutter in so many minutes still counts as almost smooth; a convention, no measurement.</summary>
    public const double AlmostMinutes = 5;
    /// <summary>Less than this says nothing about a game.</summary>
    public const double ShortSeconds = 60;
    public const double SlowFps = 28;
    /// <summary>More than one short hitch in so many seconds is felt; a convention as well.</summary>
    public const double HitchSeconds = 10;

    private static System.Globalization.CultureInfo Culture => Loc.Instance.Localizer.Culture;
    private static string N(double v) => double.IsFinite(v) ? v.ToString("0", Culture) : "—";

    /// <param name="elevated">Volt has administrator rights now.</param>
    /// <param name="running">The recording goes on; what is said holds so far.</param>
    /// <param name="go">Opens what a button leads to: details, events, charts, drivers, programs, graphics, defender, update, admin.</param>
    public static Answer Of(SessionsViewModel.Opened o, StutterPanel? why, bool elevated, bool running, Action<string> go)
    {
        TroubleAction Button(string key, string text, bool main) => new(Loc.T(text), new(() => go(key)), main);
        string soFar = running ? Loc.T("play.running") : "";
        int events = o.Data?.Events.Count(e => e.Kind != EventKind.Marker) ?? 0;

        if (!o.Stats.HasData || why is null)
        {
            bool? had = o.Data?.Info.Snapshot?.Conditions.Elevated;
            return new(Loc.T("play.noFrames"), Loc.T(had == false ? elevated ? "play.noFrames.adminNow" : "play.noFrames.admin" : had == true ? "play.noFrames.noGame" : "play.noFrames.unknown"))
            {
                Caution = soFar,
                Figures = [new(events.ToString(Culture), Loc.T("play.fig.events"), events > 0)],
                Actions = [.. had == false && !elevated ? new[] { Button("admin", "overview.restartAdmin", true) } : [], Button("events", "play.open.events", false), Button("charts", "report.charts", false)],
            };
        }

        var s = o.Stats;
        string length = ValueFormatter.Duration((long)(s.DurationSeconds * 1000));
        int total = why.Total;
        // Without stutters there are no causes, but the tab still tells what limited the frame rate.
        var details = Button("details", total > 0 ? "play.open.details" : "play.tab", false);
        bool slow = s.AverageFps < SlowFps;
        // Few stutters make no game smooth that runs at 20 FPS.
        string manner = Loc.T(!slow && total * AlmostMinutes <= s.DurationSeconds / 60 ? "play.almost" : "play.rough");
        bool generated = o.Bunch > 1;
        var more = new List<string>();
        var cautions = new List<string> { soFar };
        string title, step;
        bool lacking = total > 0 && why.Old;
        (string Key, string Text)? main = null;

        if (o.WrongCard is { } card)
        {
            (title, step, main) = (total > 0 ? Loc.F("play.card", manner) : Loc.T("limits.card.title"), Loc.T("trouble.game.card.step"), ("graphics", "trouble.game.card.settings"));
            more.Add(Loc.F("trouble.game.card.more", card.Used, card.Idle));
            if (total > 0) more.Add(why.Title + ". " + why.Advice);
        }
        else if (why.CulpritOf is { } culprit)
        {
            // The black box takes apart a few stutters. What it has found for these need not hold for all the others.
            bool most = why.Examined * 2 >= total;
            title = Loc.F(most ? "play.culprit" : "play.culprit.likely", manner, FreezeReport.Friendly(culprit.Culprit), why.TracedCount, why.Examined, total);
            if (!most && why.Main is { } rest) more.Add(Loc.F("play.rest", Loc.T("stut.cause." + rest.Cause), rest.Count, total));
            (step, main) = ForCulprit(culprit);
            more.Add(why.Proof);
            more.Add(FreezeReport.AdviceFor(culprit));
        }
        else if (total == 0)
        {
            bool brief = s.DurationSeconds < ShortSeconds;
            // Whoever took the processor may be a part of Windows, and the antivirus is not to be closed.
            (string Step, (string, string)? Button)? taken = why.HasMeasuredLimit && why.Taker is { Length: > 0 } taker
                ? FreezeReport.PartOfWindows(taker) is { } part ? ForPart(part) : (Loc.F($"play.faster.{why.LimitKey}.named", FreezeReport.Friendly(taker)), Programs) : null;
            string limit = taken?.Step ?? (why.HasMeasuredLimit ? Loc.T("play.faster." + why.LimitKey) : "");
            // Generated frames come in bunches, and the slowest of them say nothing about the picture.
            var (jumps, hitches) = generated ? (0, 0) : FrameStats.Jumps(o.FrameMs);
            bool low = !generated && s.Low1Fps < s.AverageFps / 2 && s.P99Ms > 16, uneven = low && jumps * 100 >= o.FrameMs.Length, hitching = !uneven && hitches > s.DurationSeconds / HitchSeconds;
            title = brief ? Loc.F("play.short", length) : slow ? Loc.F("play.slow", N(s.AverageFps)) : uneven ? Loc.F("play.uneven", N(s.Low1Fps)) : hitching ? Loc.F("play.hitches", hitches.ToString("N0", Culture)) : Loc.F("play.smooth", length);
            step = brief ? Loc.T("play.short.step")
                : hitching && !slow ? Loc.T("play.hitches.step")
                : slow || uneven ? (limit.Length > 0 ? limit : Loc.T("play.faster.unknown")) : why.HasMeasuredLimit && why.LimitKey is ("elsewhere" or "cpuElsewhere" or "ram" or "vram") ? limit : Loc.T("play.smooth.step") + (limit.Length > 0 ? " " + limit : "");
            if (!brief && why.HasMeasuredLimit && why.LimitKey is "elsewhere" or "cpuElsewhere" && (slow || !hitching)) main = taken is { } t ? t.Button : Programs;
            if (!brief && !slow && !uneven && low) cautions.Add(Loc.F("play.parts", N(s.Low1Fps)));
        }
        else if (why.Main is { } cause)
        {
            string words = Loc.T("play.cause." + cause.Cause);
            title = Loc.F(why.Sure ? "play.cause" : "play.cause.likely", manner, words, cause.Count, total);
            (step, main) = ForCause(cause.Cause, why);
            more.Add(why.Proof);
            more.Add(why.Advice);
            if (why.Examined == 0) more.Add(Loc.T("play.notExamined"));
        }
        else
        {
            bool unseen = why.Unseen * 2 >= total;
            string key = total < 4 ? "play.few" : unseen ? "play.unseen" : "play.mixed";
            title = Loc.F(key, manner, total);
            step = Loc.T(key + ".step");
            if (key == "play.mixed") main = ("details", "play.open.details");
            lacking &= key != "play.unseen"; // its step says the same
        }

        if (total > 0 && slow)
        {
            cautions.Add(Loc.F("play.slow.too", N(s.AverageFps)));
            if (why.HasMeasuredLimit && why.Taker.Length == 0) more.Add(Loc.T("play.faster." + why.LimitKey));
        }
        if (lacking) cautions.Add(Loc.T("stut.oldRecording"));
        if (generated) { cautions.Add(Loc.F("play.generated", N(s.AverageFps / o.Bunch), N(s.AverageFps))); more.Add(Loc.F("frames.bunches", o.Bunch, N(s.AverageFps / o.Bunch), N(s.AverageFps))); }
        more.Add(why.Hints);
        more.Add(why.GpuUsersText);
        // The list and the comparison count frames, the answer moments: one hitch can be several long frames in a row.
        if (total > 0 && s.Stutters != total) more.Add(Loc.F("play.longFrames", s.Stutters, total));

        return new(title, step)
        {
            Caution = string.Join("\n", cautions.Where(c => c.Length > 0)),
            Figures = [new(N(s.AverageFps), Loc.T("trouble.fig.fps"), s.AverageFps < SlowFps), new(N(s.Low1Fps), Loc.T("frames.low1")), new(total.ToString("N0", Culture), Loc.T("trouble.fig.stutters"), total > 0), new(length, Loc.T("play.fig.length"))],
            More = [.. more.Where(m => m.Trim().Length > 0).Distinct()],
            Actions = main is { } m ? m.Key == "details" ? [details with { Main = true }] : [Button(m.Key, m.Text, true), details] : [details],
        };
    }

    private static readonly (string, string) Programs = ("programs", "trouble.heat.taskmgr"), Drivers = ("drivers", "nav.dpc");

    private static (string, (string, string)?) ForCulprit(FreezeFinding f) =>
        f.Key == "driver" ? (Loc.T("play.step.driver"), Drivers)
        : FreezeReport.PartOfWindows(f.Culprit) is { } part ? ForPart(part)
        : f.Key == "diskBusy" ? (Loc.T("play.step.diskBusy"), Programs) : (Loc.T("play.step.close"), Programs);

    /// <summary>Parts of Windows are not to be closed, and one of them protects.</summary>
    private static (string, (string, string)?) ForPart(string part) => (Loc.T("play.part." + part), part switch
    {
        "defender" => ("defender", "play.open.defender"), "system" => Drivers, "update" => ("update", "health.open.update"), _ => null,
    });

    private static (string, (string, string)?) ForCause(StutterCause cause, StutterPanel why)
    {
        switch (cause)
        {
            case StutterCause.Background when why.Disturber is { Length: > 0 } who:
                return FreezeReport.PartOfWindows(who) is { } part ? ForPart(part) : (Loc.F("play.step.Background.named", FreezeReport.Friendly(who)), Programs);
            case StutterCause.Background: return (Loc.T("play.step.Background"), ("details", "play.open.details"));
            case StutterCause.Paging when why.Hungry is { Length: > 0 } hungry && FreezeReport.PartOfWindows(hungry) is null: return (Loc.F("play.step.Paging.named", FreezeReport.Friendly(hungry)), Programs);
            case StutterCause.Paging or StutterCause.CpuFull: return (Loc.T("play.step." + cause), Programs);
            case StutterCause.GpuClock or StutterCause.CpuClock: return (Loc.T("play.step." + cause), ("charts", "report.charts"));
            case StutterCause.Driver: return (Loc.T("play.step.Driver.unnamed"), Drivers);
            // Averages cannot see a driver, and it would look the same.
            case StutterCause.Game when !why.DriversRuledOut: return (Loc.T("play.step.Game.unsure"), null);
            default: return (Loc.T("play.step." + cause), null);
        }
    }
}
