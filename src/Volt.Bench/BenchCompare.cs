using System.Globalization;
using Volt.Core.Model;

namespace Volt.Bench;

/// <summary>What was going on around a run; without it nobody knows later why it was slower.</summary>
public sealed class BenchCircumstances
{
    /// <summary>Load of the processor by others in the seconds before the first test, in percent.</summary>
    public double? BackgroundCpu { get; set; }
    /// <summary>The program that caused most of it. Stays on this PC: exports leave it out.</summary>
    public string BackgroundProgram { get; set; } = "";
    /// <summary>Highest temperature of the processor during the run, and the one it is made for.</summary>
    public double? CpuMax { get; set; }
    public double? CpuLimit { get; set; }
}

public enum BenchChange { Same, Slower, Faster }

/// <param name="Change">0.05 = five percent faster than usual.</param>
/// <param name="Noise">Differences up to this one happen by chance.</param>
public sealed record BenchDelta(BenchCategory Category, double Change, double Noise)
{
    public BenchChange Verdict => Change <= -Noise ? BenchChange.Slower : Change >= Noise ? BenchChange.Faster : BenchChange.Same;
}

/// <param name="Key">Text key behind "bench.why.".</param>
public sealed record BenchReason(string Key, params string[] Args);

/// <param name="Key">first, same, slower, faster or mixed.</param>
/// <param name="Runs">Number of earlier runs it was compared with.</param>
public sealed record BenchVerdict(string Key, int Runs, IReadOnlyList<BenchDelta> Deltas, IReadOnlyList<BenchReason> Reasons);

/// <summary>
/// "Has my PC become slower?" A run is compared with the usual result of the last ones on the same hardware, and a difference only counts
/// when it is larger than what the runs differ from each other anyway. No other PC takes part.
/// </summary>
public static class BenchCompare
{
    /// <summary>The last ones: what was years ago is no "usual" any more.</summary>
    internal const int Last = 5;
    /// <summary>
    /// Repeated runs of a calm PC land within two percent, on a shared server one category was 3.2 % off without a cause
    /// (docs/BENCHMARKS.md). With one or two runs nobody knows how calm the PC is.
    /// </summary>
    internal const double Least = 0.05, LeastWithFew = 0.08;
    internal const double Busy = 10, NearLimit = 2;

    /// <summary>A damaged old result is no result, and must not take the new one with it.</summary>
    private static bool Whole(BenchReport r) => r.Results is { } l && l.TrueForAll(x => x is { Id: not null, Samples: not null });

    private static bool OnBattery(BenchReport r) => r.Snapshot?.Conditions.OnAcPower == false;
    private static bool Disturbed(BenchReport r) => r.Circumstances?.BackgroundCpu >= Busy;

    private static bool Comparable(BenchReport a, BenchReport b)
    {
        static bool Same(string? x, string? y) => x is not { Length: > 0 } || y is not { Length: > 0 } || x == y;
        return a.MethodVersion == b.MethodVersion && a.LogicalProcessors == b.LogicalProcessors && a.VectorBits == b.VectorBits && Same(a.Snapshot?.Cpu.Name, b.Snapshot?.Cpu.Name);
    }

    private static bool SameCard(BenchReport a, BenchReport b) => a.Snapshot?.LargestGpu()?.Name is not { } x || b.Snapshot?.LargestGpu()?.Name is not { } y || x == y;

    /// <summary>The earlier runs it is fair to compare with, newest first.</summary>
    internal static List<BenchReport> Fair(BenchReport now, IEnumerable<BenchReport> all)
    {
        var earlier = all.Where(r => Whole(r) && r.StartedUtc < now.StartedUtc && Comparable(r, now)).OrderByDescending(r => r.StartedUtc).ToList();
        // A run on battery or beside a busy program would make every other one look fast.
        var calm = earlier.Where(r => !OnBattery(r) && !Disturbed(r)).ToList();
        return (calm.Count > 0 ? calm : earlier).Take(Last).ToList();
    }

    private static double Speed(BenchResult r) => r.HigherIsBetter ? r.Median : 1 / r.Median;
    private static double Middle(IEnumerable<double> values) => BenchRunner.Median(values.Order().ToArray());

    private static BenchDelta? Delta(BenchCategory category, BenchReport now, List<BenchReport> earlier)
    {
        if (category == BenchCategory.Gpu) earlier = earlier.Where(r => SameCard(r, now)).ToList();
        var tests = new List<(BenchResult Now, List<double> Before)>();
        foreach (var t in now.Results.Where(t => t.Ok && t.Median > 0 && t.Category == category))
            if (earlier.Select(r => r.Results.Find(x => x.Id == t.Id && x is { Ok: true, Median: > 0 })).OfType<BenchResult>().Select(Speed).ToList() is { Count: > 0 } before) tests.Add((t, before));
        if (tests.Count == 0) return null;
        double change = Math.Exp(tests.Average(t => Math.Log(Speed(t.Now) / Middle(t.Before)))) - 1;
        // How far the earlier runs were from the usual themselves.
        double scatter = 0;
        foreach (var r in earlier)
        {
            var own = tests.Select(t => (t.Before, Then: r.Results.Find(x => x.Id == t.Now.Id && x is { Ok: true, Median: > 0 }))).Where(x => x.Then is not null).ToList();
            if (own.Count > 0) scatter = Math.Max(scatter, Math.Abs(Math.Exp(own.Average(x => Math.Log(Speed(x.Then!) / Middle(x.Before)))) - 1));
        }
        double within = tests.Average(t => t.Now.Spread / 2);
        return new(category, change, Math.Max(earlier.Count < 3 ? LeastWithFew : Least, Math.Max(scatter, within)));
    }

    public static BenchVerdict Of(BenchReport now, IEnumerable<BenchReport> all)
    {
        var earlier = Fair(now, all);
        var deltas = Enum.GetValues<BenchCategory>().Select(c => Delta(c, now, earlier)).OfType<BenchDelta>().ToList();
        if (deltas.Count == 0) return new("first", 0, [], Now(now));
        bool slower = deltas.Exists(d => d.Verdict == BenchChange.Slower), faster = deltas.Exists(d => d.Verdict == BenchChange.Faster);
        string key = slower && faster ? "mixed" : slower ? "slower" : faster ? "faster" : "same";
        var reasons = new List<BenchReason>();
        if (slower) reasons.AddRange(Now(now));
        if (slower || faster) reasons.AddRange(Differences(earlier[0], now, deltas));
        if (slower && reasons.Count == 0) reasons.Add(new("unknown"));
        return new(key, earlier.Count, deltas, reasons);
    }

    /// <summary>
    /// The parts that look slower than usual. Something that ran for half a minute is enough for that: of 27 runs on servers where nothing had
    /// changed five were called slower (docs/BENCHMARKS.md). So they are measured again before Volt says it.
    /// </summary>
    public static IReadOnlyList<BenchCategory> Doubtful(BenchReport now, IEnumerable<BenchReport> all) =>
        now.Cancelled ? [] : [.. Of(now, all).Deltas.Where(d => d.Verdict == BenchChange.Slower).Select(d => d.Category)];

    /// <summary>Of every test measured twice the faster result stays: a disturbance only makes slower, and what is really slower is so twice.</summary>
    public static void TakeBetter(BenchReport report, BenchReport again)
    {
        foreach (var second in again.Results.Where(r => r.Ok && r.Median > 0))
        {
            int at = report.Results.FindIndex(r => r.Id == second.Id);
            if (at >= 0 && (!report.Results[at].Ok || Speed(second) > Speed(report.Results[at]))) report.Results[at] = second;
        }
        report.DurationSeconds += again.DurationSeconds;
        report.Scores = BenchScore.Compute(report.Results);
        report.Repeated = true;
    }

    private static string N(double v) => v.ToString("0", CultureInfo.InvariantCulture);

    /// <summary>What slows this very run down, whatever was before.</summary>
    private static List<BenchReason> Now(BenchReport r)
    {
        var list = new List<BenchReason>();
        if (OnBattery(r)) list.Add(new("battery"));
        if (r.Circumstances is not { } c) return list;
        if (c.CpuMax >= c.CpuLimit - NearLimit) list.Add(new("heat", N(c.CpuMax!.Value), N(c.CpuLimit!.Value)));
        if (c.BackgroundCpu >= Busy) list.Add(c.BackgroundProgram.Length > 0 ? new("background", N(c.BackgroundCpu.Value), c.BackgroundProgram) : new("backgroundUnknown", N(c.BackgroundCpu.Value)));
        return list;
    }

    /// <summary>What is not as it was the last time, as far as it can matter for the parts that have changed.</summary>
    private static List<BenchReason> Differences(BenchReport before, BenchReport now, List<BenchDelta> deltas)
    {
        var list = new List<BenchReason>();
        bool Changed(params BenchCategory[] parts) => deltas.Exists(d => d.Verdict != BenchChange.Same && parts.Contains(d.Category));
        bool cpu = Changed(BenchCategory.Cpu, BenchCategory.CpuExtended, BenchCategory.Cache), memory = Changed(BenchCategory.Memory, BenchCategory.Cache, BenchCategory.CpuExtended), gpu = Changed(BenchCategory.Gpu);
        if (before.Snapshot is { } a && now.Snapshot is { } b)
        {
            void Add(bool matters, string key, string x, string y) { if (matters && x.Length > 0 && y.Length > 0 && x != y) list.Add(new(key, x, y)); }
            Add(true, "plan", a.Conditions.PowerPlan, b.Conditions.PowerPlan);
            Add(memory, "memorySpeed", MemorySpeed(a), MemorySpeed(b));
            Add(memory, "memorySize", MemorySize(a), MemorySize(b));
            Add(cpu || memory, "bios", a.Board.BiosVersion, b.Board.BiosVersion);
            if (a.LargestGpu() is { } g && b.LargestGpu() is { } h && g.Name == h.Name) Add(gpu, "driver", g.DriverVersion, h.DriverVersion);
            Add(true, "windows", a.Os.Build, b.Os.Build);
        }
        if (cpu && before.Runtime != now.Runtime) list.Add(new("runtime", before.Runtime, now.Runtime));
        return list;
    }

    private static string MemorySpeed(ConfigSnapshot s) => s.RamModules.Select(m => m.ConfiguredSpeed).DefaultIfEmpty(0).Min() is > 0 and var speed ? N(speed) : "";
    private static string MemorySize(ConfigSnapshot s) => s.RamModules.Count > 0 ? string.Join(" + ", s.RamModules.Select(m => m.CapacityBytes >> 30)) : "";
}
