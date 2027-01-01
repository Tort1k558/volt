using Volt.Core.Model;

namespace Volt.Core.Analysis;

/// <summary>What the game and the other programs did during <see cref="SpanMs"/> before <see cref="OffsetMs"/>. CPU values are percent of the whole processor.</summary>
/// <param name="GameThread">Busiest thread of the game, percent of one logical processor.</param>
/// <param name="GameFaults">Pages of the game that had to be read from a drive.</param>
/// <param name="TopName">The busiest other program.</param>
public readonly record struct ActivitySample(double OffsetMs, double SpanMs, double GameCpu, double GameThread, long GameFaults, long GameReadBytes,
    double OtherCpu, string TopName, double TopCpu);

/// <summary>One presented frame. Offset is the start of the frame; missing values are NaN.</summary>
public readonly record struct FrameTiming(double OffsetMs, double FrameMs, double CpuMs, double GpuMs);

public enum StutterCause
{
    /// <summary>The graphics card worked for most of the long frame.</summary>
    Gpu,
    /// <summary>The graphics card worked for most of the frame while video memory was full.</summary>
    VideoMemory,
    /// <summary>The graphics card worked for most of the frame at a much lower clock than usual.</summary>
    GpuClock,
    /// <summary>The game read much more from a drive than usual.</summary>
    Loading,
    /// <summary>The game's memory was read back from a drive while little RAM was free.</summary>
    Paging,
    /// <summary>Other programs used much more processor time than usual.</summary>
    Background,
    CpuClock,
    /// <summary>The whole processor was busy.</summary>
    CpuFull,
    /// <summary>The game's own code took long; nothing outside it stands out.</summary>
    Game,
    /// <summary>The game waited although neither processor nor graphics work explains it.</summary>
    Wait,
    Unknown,
    /// <summary>A driver held the processor; only the black box can see that.</summary>
    Driver,
}

/// <param name="Value">The measured value behind the cause (unit depends on the cause); NaN when there is none.</param>
/// <param name="Usual">The usual value of the same quantity in this recording.</param>
/// <param name="Exact">What the black box has proved for this very stutter; null when it was not examined.</param>
public sealed record StutterFinding(double OffsetMs, double FrameMs, StutterCause Cause, double Value, double Usual, string Program, FreezeFinding? Exact = null);

/// <param name="Count">Stutters with this cause.</param>
/// <param name="NormalShare">How often the same condition held outside stutters (0..1); NaN for causes measured per frame.</param>
public sealed record StutterCauseShare(StutterCause Cause, int Count, double NormalShare);

/// <param name="PeriodSeconds">Interval when stutters repeat like clockwork, otherwise NaN.</param>
/// <param name="VideoMemoryAlwaysFull">Video memory was full most of the time, so it cannot be tied to single stutters.</param>
public sealed record StutterReport(IReadOnlyList<StutterFinding> Stutters, IReadOnlyList<StutterCauseShare> Causes, double PeriodSeconds,
    bool VideoMemoryAlwaysFull, bool HasActivity, bool HasCpuTimes)
{
    public static readonly StutterReport Empty = new([], [], double.NaN, false, false, false);
}

/// <summary>
/// Looks for the cause of every stutter. The per-frame times of PresentMon tell which side made the frame long. What
/// happened around it (drive, other programs, clocks, memory) counts as a cause only when it is at least twice as common
/// during stutters as during the rest of the recording — a condition that holds all the time explains nothing.
/// </summary>
public static class StutterAnalyzer
{
    public const double DominantShare = 0.7;
    public const double MinLift = 2;
    /// <summary>
    /// Games prepare up to three frames ahead while the graphics card is still busy with an earlier one. A heavy frame
    /// therefore holds up not itself but a later one, whose own graphics time is next to nothing (tools/dev/spike-test.ps1:
    /// 150 ms of work, and three frames later a wait of 133 ms with 0.09 ms of work).
    /// </summary>
    public const int FramesAhead = 4;
    private const double SensorGapMs = 2500;

    private sealed record Condition(StutterCause Cause, Func<double, double, (bool Hit, double Value, double Usual, string Program)?> Test);

    public static StutterReport Analyze(IReadOnlyList<FrameTiming> frames, IReadOnlyList<ActivitySample> activity, SessionData? sensors)
    {
        var indexes = Group(frames);
        var groups = indexes.Select(i => frames[i]).ToList();
        bool hasCpu = frames.Any(f => double.IsFinite(f.CpuMs));
        if (groups.Count == 0) return StutterReport.Empty with { HasActivity = activity.Count > 0, HasCpuTimes = hasCpu };

        var conditions = Conditions(activity, sensors);
        // Moments for comparison: every activity sample (or every sensor poll) that touches no stutter.
        var moments = activity.Count > 0 ? activity.Select(a => (From: a.OffsetMs - a.SpanMs, To: a.OffsetMs)).ToList()
            : (sensors?.FrameOffsetsMs ?? []).Select(t => (From: (double)t, To: (double)t)).ToList();
        double first = frames[0].OffsetMs, last = frames[^1].OffsetMs;
        var normal = moments.Where(m => m.From >= first && m.To <= last && !groups.Any(g => g.OffsetMs < m.To && g.OffsetMs + g.FrameMs > m.From)).ToList();

        var normalShare = new Dictionary<StutterCause, double>();
        var usable = new HashSet<StutterCause>();
        foreach (var c in conditions)
        {
            var calm = normal.Select(m => c.Test(m.From, m.To)).Where(r => r is not null).ToList();
            var during = groups.Select(g => c.Test(g.OffsetMs, g.OffsetMs + g.FrameMs)).Where(r => r is not null).ToList();
            if (during.Count == 0) continue;
            double share = calm.Count == 0 ? double.NaN : calm.Count(r => r!.Value.Hit) / (double)calm.Count;
            normalShare[c.Cause] = share;
            double stutterShare = during.Count(r => r!.Value.Hit) / (double)during.Count;
            // Without calm moments there is nothing to compare with, so nothing can be claimed.
            if (calm.Count >= 10 && stutterShare > 0 && stutterShare >= share * MinLift) usable.Add(c.Cause);
        }

        double usualFrame = Middle(FrameStats.Ascending(frames, x => x.FrameMs, double.IsFinite)), usualGpu = Middle(FrameStats.Ascending(frames, x => x.GpuMs, double.IsFinite));
        double usualThread = Median(activity.Select(a => a.GameThread)), usualGame = Median(activity.Select(a => a.GameCpu));
        var findings = indexes.Select(i =>
        {
            var during = MostOverlapping(activity, frames[i].OffsetMs, frames[i].OffsetMs + frames[i].FrameMs);
            return Explain(frames[i], HeldUpByGpu(frames, i, usualFrame, usualGpu), Worked(activity, frames[i], usualThread), conditions, usable,
                everywhere: during is { } a && a.GameCpu >= Math.Max(40, usualGame * 2), load: during is { } b ? b.GameCpu + b.OtherCpu : double.NaN);
        }).ToList();
        var causes = findings.GroupBy(f => f.Cause).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => new StutterCauseShare(g.Key, g.Count(), normalShare.GetValueOrDefault(g.Key, double.NaN))).ToList();
        bool alwaysFull = normalShare.TryGetValue(StutterCause.VideoMemory, out double vram) && vram >= 0.8;
        return new StutterReport(findings, causes, Period(findings.Select(f => f.OffsetMs).ToList()), alwaysFull, activity.Count > 0, hasCpu);
    }

    /// <summary>
    /// Puts proved causes in place of the ones concluded from averages. A program that holds the game up with a tenth of the
    /// processor does not stand out in any average, and the delay then looks as if it came from the game itself.
    /// </summary>
    public static StutterReport Refine(StutterReport report, IReadOnlyList<(double OffsetMs, FreezeFinding Finding)> proved)
    {
        if (report.Stutters.Count == 0 || proved.Count == 0) return report;
        var stutters = report.Stutters.Select(s =>
        {
            var hit = proved.Where(p => p.OffsetMs >= s.OffsetMs - 100 && p.OffsetMs <= s.OffsetMs + s.FrameMs + 100).OrderBy(p => Math.Abs(p.OffsetMs - s.OffsetMs)).Select(p => p.Finding).FirstOrDefault();
            StutterCause? cause = hit?.Key switch
            {
                "other" or "diskOther" or "diskBusy" or "queue" => StutterCause.Background, "disk" => StutterCause.Loading, "paging" => StutterCause.Paging, "self" => StutterCause.Game, "driver" => StutterCause.Driver,
                // Followed to a timer or a device: then no program and no drive was behind it, whatever happened to go on at the same time.
                "device" when s.Cause is StutterCause.Background or StutterCause.Loading or StutterCause.Paging or StutterCause.Game or StutterCause.CpuFull => StutterCause.Wait,
                _ => null,
            };
            return cause is { } c ? s with { Cause = c, Program = hit!.Culprit, Exact = hit } : s;
        }).ToList();
        var normal = report.Causes.ToDictionary(c => c.Cause, c => c.NormalShare);
        return report with
        {
            Stutters = stutters,
            Causes = stutters.GroupBy(s => s.Cause).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => new StutterCauseShare(g.Key, g.Count(), normal.GetValueOrDefault(g.Key, double.NaN))).ToList(),
        };
    }

    /// <summary>Whether the long frame waited for unusually heavy graphics work of the frames before it.</summary>
    private static bool HeldUpByGpu(IReadOnlyList<FrameTiming> frames, int index, double usualFrame, double usualGpu)
    {
        var frame = frames[index];
        if (!(frame.CpuMs < frame.FrameMs * DominantShare)) return false; // it was the game itself, or nobody knows
        double extra = 0;
        for (int i = Math.Max(0, index - FramesAhead); i <= index; i++) if (double.IsFinite(frames[i].GpuMs)) extra += Math.Max(0, frames[i].GpuMs - usualGpu);
        return extra >= (frame.FrameMs - usualFrame) * DominantShare;
    }

    /// <summary>
    /// How long the busiest thread of the game worked during the long frame, in ms; NaN when that was not recorded. PresentMon
    /// counts every pause between two frames as work of the game, also one in which it only waits for another program.
    /// </summary>
    private static double Worked(IReadOnlyList<ActivitySample> activity, FrameTiming frame, double usualThread)
    {
        double from = frame.OffsetMs, to = from + frame.FrameMs, busy = 0, covered = 0;
        int low = 0, high = activity.Count;
        while (low < high) { int mid = (low + high) / 2; if (activity[mid].OffsetMs <= from) low = mid + 1; else high = mid; }
        double overlap = 0;
        for (int i = low; i < activity.Count && activity[i].OffsetMs - activity[i].SpanMs < to; i++)
        {
            var a = activity[i];
            overlap += Math.Min(to, a.OffsetMs) - Math.Max(from, a.OffsetMs - a.SpanMs);
            busy += a.GameThread / 100 * a.SpanMs;
            covered += a.SpanMs;
        }
        // The samples also hold ordinary frames before and after; those are taken off.
        return overlap >= frame.FrameMs * 0.8 && double.IsFinite(busy) ? Math.Max(0, busy - usualThread / 100 * (covered - frame.FrameMs)) : double.NaN;
    }

    /// <param name="everywhere">
    /// The game computed on many processors at once, as when it prepares shaders. None of its threads stands out then, and it was called waiting.
    /// </param>
    /// <param name="load">How busy the whole processor was, in percent; NaN when that was not recorded.</param>
    private static StutterFinding Explain(FrameTiming frame, bool heldUpByGpu, double worked, List<Condition> conditions, HashSet<StutterCause> usable, bool everywhere, double load)
    {
        StutterFinding? Try(params StutterCause[] order)
        {
            foreach (var cause in order)
                if (usable.Contains(cause) && conditions.First(c => c.Cause == cause).Test(frame.OffsetMs, frame.OffsetMs + frame.FrameMs) is { Hit: true } r)
                    return new(frame.OffsetMs, frame.FrameMs, cause, r.Value, r.Usual, r.Program);
            return null;
        }
        // An unmeasured GPU time is not evidence for the processor side either.
        if (heldUpByGpu || frame.GpuMs >= frame.FrameMs * DominantShare)
            return Try(StutterCause.VideoMemory, StutterCause.GpuClock) ?? new(frame.OffsetMs, frame.FrameMs, StutterCause.Gpu, heldUpByGpu ? Math.Max(frame.GpuMs, frame.FrameMs - frame.CpuMs) : frame.GpuMs, double.NaN, "");
        if (Try(StutterCause.Paging, StutterCause.Loading, StutterCause.Background, StutterCause.CpuClock, StutterCause.CpuFull) is { } found
            // The game worked through the whole frame, and other processors were free: whoever used those took nothing away from it.
            && !(found.Cause == StutterCause.Background && worked >= frame.FrameMs * 0.8 && load < 90)) return found;
        if (!double.IsFinite(frame.CpuMs)) return new(frame.OffsetMs, frame.FrameMs, StutterCause.Unknown, double.NaN, double.NaN, "");
        if (worked < frame.FrameMs * 0.5 && !everywhere) return new(frame.OffsetMs, frame.FrameMs, StutterCause.Wait, frame.FrameMs - worked, double.NaN, "");
        return frame.CpuMs >= frame.FrameMs * DominantShare
            ? new(frame.OffsetMs, frame.FrameMs, StutterCause.Game, frame.CpuMs, double.NaN, "")
            : new(frame.OffsetMs, frame.FrameMs, StutterCause.Wait, Math.Max(0, frame.FrameMs - frame.CpuMs), double.NaN, "");
    }

    private static List<Condition> Conditions(IReadOnlyList<ActivitySample> activity, SessionData? sensors)
    {
        var list = new List<Condition>();
        if (activity.Count > 0)
        {
            static double Rate(ActivitySample a) => a.GameReadBytes / Math.Max(1, a.SpanMs) * 1000;
            static double Faults(ActivitySample a) => a.GameFaults / Math.Max(1, a.SpanMs) * 1000;
            double usualRead = Median(activity.Select(Rate)), usualFaults = Median(activity.Select(Faults)), usualOther = Median(activity.Select(a => a.OtherCpu));
            var available = sensors?.FindByRole(MetricRole.RamAvailable);
            var total = sensors?.FindByRole(MetricRole.RamTotal);

            void Activity(StutterCause cause, Func<ActivitySample, (bool, double, double, string)?> test) =>
                list.Add(new(cause, (from, to) => MostOverlapping(activity, from, to) is { } a ? test(a) : null));

            Activity(StutterCause.Paging, a =>
            {
                double free = Near(available, a.OffsetMs), all = Near(total, a.OffsetMs);
                if (!(all > 0) || !double.IsFinite(free)) return null;
                return (free / all < 0.1 && Faults(a) >= Math.Max(150, usualFaults * 4), Faults(a), usualFaults, "");
            });
            Activity(StutterCause.Loading, a => Rate(a) >= Math.Max(20e6, usualRead * 4) || a.GameReadBytes == 0 && Faults(a) >= Math.Max(1000, usualFaults * 4)
                ? (true, Math.Max(Rate(a), Faults(a) * 4096), Math.Max(usualRead, usualFaults * 4096), "") : (false, Rate(a), usualRead, ""));
            Activity(StutterCause.Background, a => (a.OtherCpu >= Math.Max(25, usualOther * 2), a.OtherCpu, usualOther, a.TopName));
            Activity(StutterCause.CpuFull, a => (a.GameCpu + a.OtherCpu >= 95, a.GameCpu + a.OtherCpu, double.NaN, ""));
        }
        else if (sensors?.FindByRole(MetricRole.CpuLoadTotal) is { } load)
            list.Add(new(StutterCause.CpuFull, (from, to) => Near(load, to) is var v && double.IsFinite(v) ? (v >= 95, v, double.NaN, "") : null));

        if (sensors is null) return list;
        void Clock(StutterCause cause, MetricRole role, MetricRole loadRole)
        {
            if (sensors.FindByRole(role) is not { } clock || sensors.FindByRole(loadRole) is not { } busy) return;
            // The clock under load; idle clocks would make every busy moment look fast and every quiet one slow.
            double usual = Median(Enumerable.Range(0, clock.Count).Where(i => clock.S[i] == SampleStatus.Ok && Near(busy, clock.T[i]) >= 50).Select(i => clock.V[i]));
            if (!(usual > 0)) return;
            list.Add(new(cause, (from, to) => Near(clock, to) is var v && double.IsFinite(v) && Near(busy, to) >= 50 ? (v < usual * 0.75, v, usual, "") : null));
        }
        Clock(StutterCause.CpuClock, MetricRole.CpuFrequency, MetricRole.CpuLoadTotal);
        Clock(StutterCause.GpuClock, MetricRole.GpuFrequency, MetricRole.GpuLoad);
        if (sensors.FindByRole(MetricRole.GpuMemoryUsed) is { } used && sensors.FindByRole(MetricRole.GpuMemoryTotal) is { } capacity)
        {
            double usual = Median(Enumerable.Range(0, used.Count).Where(i => used.S[i] == SampleStatus.Ok).Select(i => used.V[i] / Near(capacity, used.T[i]) * 100));
            list.Add(new(StutterCause.VideoMemory, (from, to) => Near(used, to) / Near(capacity, to) * 100 is var v && double.IsFinite(v) ? (v >= 95, v, usual, "") : null));
        }
        return list;
    }

    /// <summary>The worst frame of every group of stutters less than a second apart — the same groups as the "frame-stutter" events.</summary>
    private static List<int> Group(IReadOnlyList<FrameTiming> frames)
    {
        var result = new List<int>();
        if (frames.Count < 30) return result;
        double previous = double.NegativeInfinity;
        var times = new double[frames.Count];
        for (int i = 0; i < times.Length; i++) times[i] = frames[i].FrameMs;
        foreach (int i in FrameStats.StutterIndexes(times))
        {
            if ((long)frames[i].OffsetMs - (long)previous > 1000 || result.Count == 0) result.Add(i);
            else if (frames[i].FrameMs > frames[result[^1]].FrameMs) result[^1] = i;
            previous = frames[i].OffsetMs;
        }
        return result;
    }

    private static ActivitySample? MostOverlapping(IReadOnlyList<ActivitySample> activity, double from, double to)
    {
        int low = 0, high = activity.Count;
        while (low < high) { int mid = (low + high) / 2; if (activity[mid].OffsetMs <= from) low = mid + 1; else high = mid; }
        ActivitySample? best = null;
        double most = 0;
        for (int i = low; i < activity.Count && activity[i].OffsetMs - activity[i].SpanMs < to; i++)
        {
            double overlap = Math.Min(to, activity[i].OffsetMs) - Math.Max(from, activity[i].OffsetMs - activity[i].SpanMs);
            if (overlap > most) { most = overlap; best = activity[i]; }
        }
        return best;
    }

    /// <summary>
    /// Regular stutters come from something on a timer. At least 6 stutters and 60 % of the gaps within 8 % of the
    /// typical gap; random stutters reach that very rarely.
    /// </summary>
    private static double Period(List<double> offsets)
    {
        if (offsets.Count < 6) return double.NaN;
        var gaps = offsets.Zip(offsets.Skip(1), (a, b) => b - a).ToList();
        double typical = Median(gaps);
        return typical >= 2000 && gaps.Count(g => Math.Abs(g - typical) <= typical * 0.08) >= gaps.Count * 0.6 ? typical / 1000 : double.NaN;
    }

    private static double Near(Series? series, double t)
    {
        if (series is null || series.Count == 0) return double.NaN;
        int i = Array.BinarySearch(series.T, (long)t);
        if (i < 0) i = ~i;
        double best = double.NaN, distance = SensorGapMs;
        for (int k = Math.Max(0, i - 1); k <= i && k < series.Count; k++)
            if (series.S[k] == SampleStatus.Ok && Math.Abs(series.T[k] - t) <= distance) { distance = Math.Abs(series.T[k] - t); best = series.V[k]; }
        return best;
    }

    private static double Median(IEnumerable<double> values) => Middle(values.Where(double.IsFinite).Order().ToArray());
    private static double Middle(double[] sorted) => sorted.Length == 0 ? 0 : sorted[sorted.Length / 2];
}
