using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Core.Testing;
using Volt.Storage;

namespace Volt.Desktop.ViewModels;

/// <summary>Every kind of result a recording can have, made up: the tests go through them, and "--snapshot-plays" draws the page with each.</summary>
internal static class PlayExamples
{
    public static IEnumerable<(string Name, SessionsViewModel.Opened Opened)> All()
    {
        // ---- smooth, or nearly
        yield return ("smooth-gpu", Play(32, 118, [], limit: Limiter.Gpu, upgrade: true));
        yield return ("smooth-cap", Play(25, 60, [], limit: Limiter.Other));
        yield return ("smooth-nolimits", Play(25, 90, [], limit: null));
        yield return ("smooth-elsewhere", Play(25, 64, [], limit: Limiter.GpuElsewhere, users: [new("python.exe", 71, 9100)]));
        yield return ("smooth-cpuElsewhere", Play(25, 64, [], limit: Limiter.CpuElsewhere));
        yield return ("slow", Play(18, 24, [], limit: Limiter.Cpu));
        yield return ("uneven", Play(18, 140, [], limit: Limiter.Gpu, uneven: true));
        yield return ("short", Play(0.7, 110, [], limit: null));
        yield return ("generated", Play(20, 160, [], limit: Limiter.Gpu, bunch: 2));
        yield return ("few", Play(40, 110, Same(StutterCause.Loading, 2)));
        yield return ("few-often", Play(4, 110, Same(StutterCause.Game, 3)));

        // ---- one program, driver or part of Windows, traced by the black box
        yield return ("culprit-program", Play(14, 97, Same(StutterCause.Game, 7), freezes: Traced("other", "example-backup.exe", 6, 1)));
        yield return ("culprit-part", Play(30, 97, [.. Same(StutterCause.Loading, 37), .. Same(StutterCause.Wait, 20)], freezes: Traced("other", "example-backup.exe", 6, 2)));
        yield return ("culprit-disk", Play(14, 97, Same(StutterCause.Loading, 9), freezes: Traced("diskBusy", "example-cloud.exe", 5, 2)));
        yield return ("culprit-driver", Play(14, 97, Same(StutterCause.Game, 9), freezes: Traced("driver", "example.sys", 4, 1)));
        foreach (string part in new[] { "MsMpEng.exe", "System", "dwm.exe", "SearchIndexer.exe", "TiWorker.exe", "vmmemWSL" })
            yield return ("culprit-" + part.Replace(".exe", ""), Play(14, 97, Same(StutterCause.Game, 9), freezes: Traced("other", part, 4, 1)));

        // ---- a cause from the measurements
        foreach (var cause in Enum.GetValues<StutterCause>().Where(c => c != StutterCause.Unknown))
            yield return ("cause-" + cause, Play(14, 97, [.. Same(cause, 9), .. Same(cause == StutterCause.Wait ? StutterCause.Gpu : StutterCause.Wait, 3)], limit: cause is StutterCause.Gpu ? Limiter.Gpu : Limiter.Other));
        yield return ("cause-background-named", Play(14, 97, Same(StutterCause.Background, 9, "example-sync.exe")));
        yield return ("cause-background-windows", Play(14, 97, Same(StutterCause.Background, 9, "MsMpEng.exe")));
        yield return ("cause-paging-named", Play(14, 97, Same(StutterCause.Paging, 9), freezes: Traced("paging", "browser.exe", 4, 0)));
        yield return ("cause-game-nodriver", Play(14, 97, Same(StutterCause.Game, 9), freezes: Traced("self", "", 6, 0, drivers: true)));
        yield return ("cause-almost", Play(60, 97, Same(StutterCause.Gpu, 6)));
        yield return ("cause-generated", Play(14, 160, Same(StutterCause.Gpu, 9), bunch: 2));
        yield return ("cause-groups", Play(14, 97, Same(StutterCause.Gpu, 9), framesEach: 3));
        yield return ("cause-period", Play(14, 97, Same(StutterCause.Wait, 12), period: 60));

        // ---- no answer, or half of one
        yield return ("mixed", Play(14, 97, [.. Same(StutterCause.Gpu, 4), .. Same(StutterCause.Loading, 4), .. Same(StutterCause.Background, 4, "a.exe")]));
        yield return ("unseen", Play(14, 97, Same(StutterCause.Unknown, 11), limit: null, old: true));
        yield return ("old", Play(14, 97, Same(StutterCause.Gpu, 9), old: true));
        yield return ("card", Play(14, 31, Same(StutterCause.Gpu, 9)) with { WrongCard = new("Example Graphics 770", "Example GeForce RTX 5070") });
        yield return ("runs", Play(14, 97, Same(StutterCause.Gpu, 9)) with { Runs = [new(new(1, 60_000, 180_000), FrameStats.Compute(Times(2, 97, [], 1, 1, false))), new(new(2, 240_000, 360_000), FrameStats.Compute(Times(2, 104, [], 1, 1, false)))] });
        yield return ("noframes-admin", Nothing(false));
        yield return ("noframes-nogame", Nothing(true));
        yield return ("noframes-unknown", Nothing(null));
    }

    /// <summary>A recording with so many stutters marked on its charts, and a test run in the middle.</summary>
    internal static SessionsViewModel.Opened Marked(int count)
    {
        var made = Play(10, 141, Same(StutterCause.Gpu, count));
        made.Data!.Events.AddRange(made.Stutters.Stutters.Select((s, i) => new SessionEvent { Kind = EventKind.Rule, RuleId = "frame-stutter", RuleVersion = 1, Severity = Severity.Warning, StartMs = (long)s.OffsetMs, EndMs = (long)s.OffsetMs + (i % 9 == 4 ? 700 : 0) }));
        made.Data.Events.Add(MeasuredRuns.Marker(1, Volt.Desktop.Infrastructure.Loc.F("testrun.name", 1), 120_000, 210_000));
        return made;
    }

    private static List<(StutterCause Cause, string Program)> Same(StutterCause cause, int count, string program = "") => [.. Enumerable.Repeat((cause, program), count)];

    private static List<VoltDatabase.FreezeRow> Traced(string key, string culprit, int count, int others, bool drivers = false) =>
        [.. Enumerable.Range(0, count + others).Select(i => new VoltDatabase.FreezeRow(i, DateTime.UtcNow, At(i, count + others + 3, 14),
            i < count ? new(key, "example-game.exe", culprit, "", ["example-game.exe"], 180, 150, true, [], drivers) : new("device", "example-game.exe", "", "", ["example-game.exe"], 180, 150, true, [], drivers)))];

    /// <summary>Spread over the recording, with a little disorder.</summary>
    private static double At(int i, int count, double minutes) => minutes * 60_000 * (i + 1 + 0.3 * Math.Sin(i * 7)) / (count + 1);

    private static List<double> Times(double minutes, double fps, List<(StutterCause, string)> stutters, int framesEach, int bunch, bool uneven)
    {
        var random = new Random(5);
        var all = new List<double>();
        double at = 0, usual = 1000 / fps, end = minutes * 60_000;
        int next = 0;
        while (at < end)
        {
            double ms = usual * (0.94 + 0.12 * random.NextDouble());
            if (bunch > 1) ms = all.Count % bunch == 0 ? usual * 1.7 : usual * 0.3;
            if (uneven && random.Next(40) == 0) ms = usual * 3;
            if (next < stutters.Count && at >= At(next, stutters.Count, minutes))
            {
                next++;
                for (int i = 1; i < framesEach; i++) { all.Add(120); at += 120; }
                ms = 130 + 20 * (next % 5);
            }
            all.Add(ms);
            at += ms;
        }
        return all;
    }

    private static SessionData Data(double minutes, bool? elevated)
    {
        var data = DemoData.Create(hot: false, durationSeconds: Math.Max(30, (int)(minutes * 60)), periodMs: 2000);
        data.Info.Name = "Example Racing 2027, DX12";
        data.Info.DurationMs = (long)(minutes * 60_000);
        data.Info.Status = SessionStatus.Completed;
        data.Info.Snapshot = elevated is { } had ? new ConfigSnapshot { Conditions = new() { Elevated = had } } : null;
        return data;
    }

    private static SessionsViewModel.Opened Nothing(bool? elevated) => new(Data(14, elevated), "", [], [], default, (double.NaN, double.NaN), 0, StutterReport.Empty, null, null, [], []);

    private static SessionsViewModel.Opened Play(double minutes, double fps, List<(StutterCause Cause, string Program)> stutters, Limiter? limit = Limiter.Other, List<VoltDatabase.FreezeRow>? freezes = null,
        List<GpuUser>? users = null, int bunch = 1, int framesEach = 1, bool uneven = false, bool old = false, bool upgrade = false, double period = double.NaN)
    {
        var ms = Times(minutes, fps, stutters, framesEach, bunch, uneven).ToArray();
        var at = new long[ms.Length];
        double t = 0;
        for (int i = 0; i < ms.Length; i++) { at[i] = (long)t; t += ms[i]; }
        var found = stutters.Select((s, i) => new StutterFinding(At(i, stutters.Count, minutes), 130 + 20 * ((i + 1) % 5), s.Cause, 88, 12, s.Program)).ToList();
        // Conditions around a stutter are compared with the rest of the recording, times of single frames are not.
        double Calm(StutterCause c) => c is StutterCause.Gpu or StutterCause.Game or StutterCause.Wait or StutterCause.Driver or StutterCause.Unknown ? double.NaN : 0.04;
        var causes = found.GroupBy(f => f.Cause).OrderByDescending(g => g.Count()).Select(g => new StutterCauseShare(g.Key, g.Count(), Calm(g.Key))).ToList();
        var shares = new Dictionary<Limiter, double>();
        if (limit is { } l) { shares[l] = 0.82; shares[l == Limiter.Other ? Limiter.Gpu : Limiter.Other] = 0.18; }
        return new(Data(minutes, true), "Example Racing 2027", at, ms, FrameStats.Compute(ms), FrameStats.OtherLows(ms, 1), bunch, new StutterReport(found, causes, period, false, !old, !old),
            new BottleneckResult(shares, limit is null ? 0 : minutes * 60, limit ?? Limiter.Other), upgrade ? new(UpgradeVerdict.Gpu, fps, fps, fps * 1.6, fps * 1.05, [fps * 1.2, fps * 1.4, fps * 1.6], [fps, fps, fps * 1.02]) : null, freezes ?? [], users ?? []);
    }
}
