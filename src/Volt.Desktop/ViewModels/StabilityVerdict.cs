using Volt.Bench;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Gpu;

namespace Volt.Desktop.ViewModels;

/// <summary>How a stability check ended, with everything the answer needs.</summary>
internal sealed record StabilityEnd(StabilityProfile Profile, TimeSpan Elapsed)
{
    public StressStopReason Cpu { get; init; } = StressStopReason.TimeLimit;
    public long CpuErrors { get; init; }
    public long MemoryErrors { get; init; }
    public IReadOnlyList<int> FailedCores { get; init; } = [];
    public (int Checked, int All) Cores { get; init; }
    public double Share { get; init; } = 1;
    public (long Covered, long Total) Memory { get; init; }
    public bool CpuTemperature { get; init; } = true;
    public GpuStressStop Gpu { get; init; } = GpuStressStop.TimeLimit;
    public long GpuErrors { get; init; }
    public long GpuUnproved { get; init; }
    public (long Checked, long All) Vram { get; init; }
    public bool GpuTemperature { get; init; } = true;
    public bool Battery { get; init; }
}

/// <summary>What is said after a check: the result, what it is about, and the next step.</summary>
internal sealed record StabilityVerdict(string Kind, string Title, string Text, string Advice)
{
    private static string Bytes(long b) => ValueFormatter.Bytes(b, Loc.Instance.Localizer.Culture);
    private static string Small(string key) => Loc.T(key).ToLower(Loc.Instance.Localizer.Culture);

    public static StabilityVerdict Of(StabilityEnd e)
    {
        var p = e.Profile;
        bool host = p.Cpu || p.Memory;
        var (kind, key) = p.Evaluate(e.Cpu, e.CpuErrors, e.Gpu, e.GpuErrors, e.GpuUnproved);
        if (key == "cpuErrors") key = StressViewModel.PartKey(e.CpuErrors, e.MemoryErrors);
        string title = Loc.T("stab.v." + key), advice = Loc.T("stab.v." + key + ".advice" + (key == "ok" ? "." + p.Id : ""));
        if (e.FailedCores.Count > 0) (title, advice) = (Loc.F(e.FailedCores.Count == 1 ? "stab.v.core" : "stab.v.cores", string.Join(", ", e.FailedCores)), Loc.T("stab.v.cores.advice"));
        if (kind == "ok")
        {
            if (p.OneCore && e.Cores.Checked < e.Cores.All) (kind, title, advice) = ("warn", Loc.F("stab.v.someCores", e.Cores.Checked, e.Cores.All), Loc.T("stab.v.someCores.advice"));
            else if (p.Memory && e.Memory.Covered == 0) (kind, title, advice) = ("warn", Loc.T("stab.v.noRam"), Loc.T("stab.v.memory.advice"));
            else if (p.Gpu && !p.Jumps && e.Vram.Checked == 0) (kind, title, advice) = ("warn", Loc.T("stab.v.noVram"), Loc.T("stab.v.noVram.advice"));
            // "Repeat it" and "a good sign" do not go together.
            else if (e.Battery) advice = Loc.T("stab.v.battery");
            else if (host && e.Share < 0.75) advice = Loc.F("stab.v.busy", Math.Round(e.Share * 100));
        }

        // What "no errors" is about: never left out, and never more than two short sentences.
        var about = new List<string>();
        if (p.Jumps) about.Add(Loc.F("stab.v.jumps", Volt.Core.Sampling.LoadRhythm.JumpsIn(e.Elapsed).ToString("N0", Loc.Instance.Localizer.Culture)));
        if (e.CpuErrors + e.GpuErrors == 0 && key != "unproved")
        {
            var parts = new List<string>();
            if (p.Memory && e.Memory is { Covered: > 0, Total: > 0 }) parts.Add(Loc.F("stab.v.of", Small("stab.comp.memory"), Bytes(e.Memory.Covered), Bytes(e.Memory.Total)));
            if (p.Gpu && !p.Jumps && e.Vram is { Checked: > 0, All: > 0 }) parts.Add(Loc.F("stab.v.of", Small("gpustress.vram"), Bytes(e.Vram.Checked), Bytes(e.Vram.All)));
            if (parts.Count > 0) about.Add(Loc.F("stab.v.checked", string.Join(", ", parts)));
        }
        string[] blind = [.. new[] { host && !e.CpuTemperature ? "stab.comp.cpu" : null, p.Gpu && !e.GpuTemperature ? "stab.comp.gpu" : null }.OfType<string>().Select(Small)];
        if (blind.Length > 0) about.Add(Loc.F("stab.v.blind", string.Join(", ", blind)));
        string text = Loc.F(key == "unproved" ? "stab.v.summary.unproved" : "stab.v.summary", p.Title, ValueFormatter.Duration((long)e.Elapsed.TotalMilliseconds), key == "unproved" ? e.GpuUnproved : e.CpuErrors + e.GpuErrors);
        return new(kind, title, about.Count == 0 ? text : text + "\n" + string.Join(" ", about), BiosNote.With(advice));
    }
}

/// <summary>Every kind of end, made up: the tests go through them, and "--snapshot-verdicts" draws each.</summary>
internal static class StabilityExamples
{
    public static IEnumerable<(string Name, StabilityEnd End)> All(IReadOnlyList<StabilityProfile> profiles)
    {
        StabilityEnd Of(string id, double minutes) => new(profiles.First(p => p.Id == id), TimeSpan.FromMinutes(minutes)) { Memory = (12L << 30, 32L << 30), Vram = (8L << 30, 12L << 30), Cores = (8, 8) };
        yield return ("ok", Of("full", 15));
        yield return ("ok-blind", Of("full", 15) with { CpuTemperature = false });
        yield return ("ok-blind-both", Of("full", 15) with { CpuTemperature = false, GpuTemperature = false });
        yield return ("ok-busy", Of("full", 15) with { Share = 0.4 });
        yield return ("ok-battery", Of("full", 15) with { Battery = true, Share = 0.4 });
        yield return ("ok-jumps", Of("jumps", 10) with { GpuTemperature = false });
        yield return ("ok-gpu", Of("gpu", 15));
        yield return ("some-cores", Of("cores", 3) with { Cores = (5, 8) });
        yield return ("no-memory", Of("full", 15) with { Memory = (0, 32L << 30) });
        yield return ("no-vram", Of("full", 15) with { Vram = default });
        yield return ("hung", Of("full", 17) with { Cpu = StressStopReason.Hung, Gpu = GpuStressStop.User });
        yield return ("hung-gpu", Of("full", 6) with { Cpu = StressStopReason.User, Gpu = GpuStressStop.Hung });
        yield return ("stopped", Of("full", 4) with { Cpu = StressStopReason.User, Gpu = GpuStressStop.User });
        yield return ("hot", Of("full", 4) with { Cpu = StressStopReason.Temperature, Gpu = GpuStressStop.User });
        yield return ("sensor", Of("full", 4) with { Cpu = StressStopReason.SensorLost, Gpu = GpuStressStop.User });
        yield return ("lost", Of("full", 4) with { Cpu = StressStopReason.User, Gpu = GpuStressStop.DeviceLost });
        yield return ("failed", Of("gpu", 1) with { Gpu = GpuStressStop.Failed });
        yield return ("gpu-errors", Of("full", 4) with { Cpu = StressStopReason.User, Gpu = GpuStressStop.Error, GpuErrors = 3 });
        yield return ("unproved", Of("full", 15) with { GpuUnproved = 512 });
        yield return ("wrong-math", Of("full", 1) with { Cpu = StressStopReason.User, Gpu = GpuStressStop.WrongMath, GpuErrors = 1048576 });
        yield return ("memory-errors", Of("full", 4) with { Cpu = StressStopReason.Error, CpuErrors = 2, MemoryErrors = 2, Gpu = GpuStressStop.User });
        yield return ("processor-errors", Of("full", 4) with { Cpu = StressStopReason.Error, CpuErrors = 2, Gpu = GpuStressStop.User });
        yield return ("core", Of("cores", 20) with { CpuErrors = 2, FailedCores = [3] });
    }
}
